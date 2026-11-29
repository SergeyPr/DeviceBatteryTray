using DeviceBatteryTray.Services;

namespace DeviceBatteryTray.Battery;

/// <summary>
/// Collects battery levels from all sources and keeps the last good value per device.
/// Not thread-safe: the caller runs one Poll at a time (on a background thread).
/// </summary>
internal sealed class BatteryPoller
{
    private sealed class State
    {
        public string Name = "";
        public DeviceKind Kind;
        public int? Percent;
        public BatterySource? Source;
        public DateTimeOffset? ReadAt;
        public bool Connected;
        public bool? WasConnected;
        public bool HasHid;
        public DateTimeOffset? LastHidAttempt;
        public DateTimeOffset? LastHidSuccess;
        public bool HasAppleBle;
        public DateTimeOffset? LastAdvertisementScan;
        public DateTimeOffset? LastAppleSuccess;
        public BudsDetail? Buds;
    }

    private readonly Dictionary<string, State> _states = new(StringComparer.Ordinal);
    private IReadOnlyList<HidBatteryEndpoint> _endpoints = [];
    private volatile bool _rediscover = true;

    /// <summary>Called when Windows reports a device change; HID collections are rescanned on the next poll.</summary>
    public void MarkDevicesChanged() => _rediscover = true;

    public IReadOnlyList<DeviceView> Poll(bool manual, TimeSpan interval)
    {
        DateTimeOffset now = DateTimeOffset.Now;
        DeviceTopology topology = DeviceTopology.Capture();

        bool hidDeviceWithoutEndpoint = _states.Any(s =>
            s.Value.HasHid && topology.Containers.TryGetValue(s.Key, out ContainerInfo? c) && c.Connected &&
            !_endpoints.Any(e => e.ContainerKey == s.Key));
        if (_rediscover || hidDeviceWithoutEndpoint)
        {
            _rediscover = false;
            _endpoints = HidBatterySource.Discover(topology);
        }

        var keys = new HashSet<string>(topology.WindowsBattery.Keys, StringComparer.Ordinal);
        keys.UnionWith(_endpoints.Select(e => e.ContainerKey));
        keys.UnionWith(topology.AppleModels.Keys.Where(topology.Containers.ContainsKey));
        // A sleeping device may drop its HID collections; keep showing it while Windows still knows it.
        keys.UnionWith(_states.Where(s => (s.Value.HasHid || s.Value.HasAppleBle) && topology.Containers.ContainsKey(s.Key))
            .Select(s => s.Key));

        IReadOnlyDictionary<ushort, AppleBudsReading> advertised = ScanAdvertisementsIfDue(topology, now, manual);

        foreach (string gone in _states.Keys.Where(k => !keys.Contains(k)).ToList())
        {
            _states.Remove(gone);
        }

        TimeSpan sinceInput = IdleTime.SinceLastInput();
        foreach (string key in keys)
        {
            if (!_states.TryGetValue(key, out State? state))
            {
                state = new State();
                _states[key] = state;
            }

            ContainerInfo? container = topology.Containers.GetValueOrDefault(key);
            state.Name = container?.Name ?? (state.Name.Length > 0 ? state.Name : key);
            state.Kind = container?.Kind ?? state.Kind;
            bool connected = container?.Connected ?? false;
            bool justReconnected = connected && state.WasConnected == false;
            state.WasConnected = connected;
            state.Connected = connected;

            List<HidBatteryEndpoint> endpoints = _endpoints.Where(e => e.ContainerKey == key).ToList();
            state.HasHid |= endpoints.Count > 0;

            // Windows' own value is cached by the Bluetooth stack: reading it costs the device nothing.
            // For devices with a HID battery usage, the HID value wins once it has been read.
            if (topology.WindowsBattery.TryGetValue(key, out int windowsPercent) && state.LastHidSuccess is null &&
                state.LastAppleSuccess is null)
            {
                state.Percent = windowsPercent;
                state.Source = BatterySource.Windows;
                state.ReadAt = now;
            }

            if (topology.AppleModels.TryGetValue(key, out ushort appleModel))
            {
                state.HasAppleBle = true;
                if (_scannedKeys.Contains(key))
                {
                    state.LastAdvertisementScan = now;
                    if (advertised.TryGetValue(appleModel, out AppleBudsReading? buds) && buds.Lowest is int lowest)
                    {
                        bool newCase = buds.Case is not null;
                        state.Buds = new BudsDetail(buds.Left, buds.Right,
                            newCase ? buds.Case : state.Buds?.Case,
                            buds.ChargingLeft, buds.ChargingRight,
                            newCase ? buds.ChargingCase : state.Buds?.ChargingCase ?? false,
                            newCase ? now : state.Buds?.CaseReadAt);
                        state.Percent = lowest;
                        state.Source = BatterySource.AppleBle;
                        state.ReadAt = now;
                        state.LastAppleSuccess = now;
                        Log.Write($"BLE advertisement {state.Name}: left {Show(buds.Left)}, right {Show(buds.Right)}, case {Show(buds.Case)}");
                    }
                    else
                    {
                        Log.Write($"BLE advertisement {state.Name}: not heard");
                    }
                }
            }

            if (endpoints.Count == 0)
            {
                continue;
            }

            var input = new HidPollInput(now, connected, justReconnected, state.LastHidSuccess, state.LastHidAttempt,
                interval, sinceInput, manual);
            if (!PollPolicy.ShouldReadHid(input))
            {
                continue;
            }

            state.LastHidAttempt = now;
            int? percent = null;
            foreach (HidBatteryEndpoint endpoint in endpoints)
            {
                percent = HidBatterySource.Read(endpoint);
                if (percent is not null)
                {
                    break;
                }
            }

            Log.Write($"HID read {state.Name}: {(percent is int p ? p + "%" : "no valid reply")}" +
                      (justReconnected ? " (after reconnect)" : manual ? " (manual)" : ""));
            if (percent is not null)
            {
                state.Percent = percent;
                state.Source = BatterySource.Hid;
                state.ReadAt = now;
                state.LastHidSuccess = now;
            }
        }

        List<DeviceView> views = _states
            .Select(s => new DeviceView(s.Key, s.Value.Name, s.Value.Percent, s.Value.Source, s.Value.ReadAt, s.Value.Connected,
                s.Value.Kind, s.Value.Buds))
            .OrderBy(v => v.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        string summary = string.Join("; ", views.Select(v =>
            $"{v.Name} [{v.Kind}] {(v.Percent is int p ? p + "%" : "?")} {v.Source?.ToString() ?? "-"}{(v.Connected ? "" : " disconnected")}"));
        if (summary != _lastSummary)
        {
            _lastSummary = summary;
            Log.Write("devices: " + (summary.Length > 0 ? summary : "none") + $" | HID endpoints: {_endpoints.Count}");
        }

        return views;
    }

    private string? _lastSummary;

    private readonly HashSet<string> _scannedKeys = new(StringComparer.Ordinal);

    /// <summary>One passive listening window for all connected Apple earbuds that are due (see PollPolicy).</summary>
    private IReadOnlyDictionary<ushort, AppleBudsReading> ScanAdvertisementsIfDue(DeviceTopology topology, DateTimeOffset now, bool manual)
    {
        _scannedKeys.Clear();
        foreach ((string key, ushort _) in topology.AppleModels)
        {
            State? state = _states.GetValueOrDefault(key);
            bool connected = topology.Containers.TryGetValue(key, out ContainerInfo? c) && c.Connected;
            bool justReconnected = connected && state?.WasConnected == false;
            if (PollPolicy.ShouldScanAdvertisements(now, connected, justReconnected, state?.LastAdvertisementScan, manual))
            {
                _scannedKeys.Add(key);
            }
        }

        if (_scannedKeys.Count == 0)
        {
            return new Dictionary<ushort, AppleBudsReading>();
        }

        ushort[] models = _scannedKeys.Select(k => topology.AppleModels[k]).Distinct().ToArray();
        return AppleBleSource.Scan(models);
    }

    private static string Show(int? percent) => percent is int p ? p + "%" : "?";
}
