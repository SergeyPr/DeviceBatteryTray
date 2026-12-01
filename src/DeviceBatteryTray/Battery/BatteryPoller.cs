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
        public bool HasSwitchPro;
        public bool Charging;
        public DateTimeOffset? LastSwitchProAttempt;
        public DateTimeOffset? LastSwitchProSuccess;
    }

    private readonly Dictionary<string, State> _states = new(StringComparer.Ordinal);
    private IReadOnlyList<HidBatteryEndpoint> _endpoints = [];
    private IReadOnlyDictionary<string, KeychronM6BatteryEndpoint> _keychron =
        new Dictionary<string, KeychronM6BatteryEndpoint>(StringComparer.Ordinal);
    private IReadOnlyList<SwitchProEndpoint> _switchPro = [];
    private volatile bool _rediscover = true;

    /// <summary>Called when Windows reports a device change; HID collections are rescanned on the next poll.</summary>
    public void MarkDevicesChanged() => _rediscover = true;

    /// <param name="switchProAllowed">The user's permission to send the Switch Pro device-info request.</param>
    /// <param name="keychronPermission">Null without consent, or cancelled if consent is withdrawn during this poll.</param>
    public IReadOnlyList<DeviceView> Poll(bool manual, TimeSpan interval, bool switchProAllowed,
        CancellationToken? keychronPermission)
    {
        DateTimeOffset now = DateTimeOffset.Now;
        DeviceTopology topology = DeviceTopology.Capture();

        bool deviceWithoutEndpoint = _states.Any(s =>
            topology.Containers.TryGetValue(s.Key, out ContainerInfo? c) && c.Connected &&
            ((s.Value.HasHid && !_endpoints.Any(e => e.ContainerKey == s.Key)) ||
             (s.Value.HasSwitchPro && !_switchPro.Any(e => e.ContainerKey == s.Key))));
        if (_rediscover || deviceWithoutEndpoint)
        {
            _rediscover = false;
            (_endpoints, _keychron) = HidBatterySource.Discover(topology);
            _switchPro = SwitchProSource.Discover(topology);
        }

        var keys = new HashSet<string>(topology.WindowsBattery.Keys, StringComparer.Ordinal);
        keys.UnionWith(_endpoints.Select(e => e.ContainerKey));
        keys.UnionWith(_keychron.Keys);
        keys.UnionWith(_switchPro.Select(e => e.ContainerKey));
        keys.UnionWith(topology.AppleModels.Keys.Where(topology.Containers.ContainsKey));
        // A sleeping device may drop its HID collections; keep showing it while Windows still knows it.
        keys.UnionWith(_states.Where(s => (s.Value.HasHid || s.Value.HasAppleBle || s.Value.HasSwitchPro) &&
                                          topology.Containers.ContainsKey(s.Key))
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

            if (_keychron.TryGetValue(key, out KeychronM6BatteryEndpoint? receiver))
            {
                var keychronInput = new HidPollInput(now, Connected: true, JustReconnected: false,
                    state.LastHidSuccess, state.LastHidAttempt,
                    interval, sinceInput, manual);
                ReadKeychronIfAllowed(state, receiver, keychronPermission, keychronInput);
                continue;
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

            // Windows' own value is cached by the Bluetooth stack: reading it costs the device nothing, so when
            // Windows has one it is used and no HID request is sent. Some devices declare a HID battery field but
            // never fill it (8BitDo Ultimate 2C Wireless over Bluetooth always reports 0 there).
            bool windowsHasLevel = topology.WindowsBattery.TryGetValue(key, out int windowsPercent);
            if (windowsHasLevel && state.LastAppleSuccess is null)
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

            List<SwitchProEndpoint> controllers = _switchPro.Where(e => e.ContainerKey == key).ToList();
            state.HasSwitchPro |= controllers.Count > 0;
            if (state.HasSwitchPro)
            {
                var switchProInput = new HidPollInput(now, connected, justReconnected, state.LastSwitchProSuccess,
                    state.LastSwitchProAttempt, interval, sinceInput, manual);
                ReadSwitchProIfAllowed(state, controllers, switchProAllowed, switchProInput);
            }

            if (endpoints.Count == 0 || windowsHasLevel)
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
            .Select(s =>
            {
                State state = s.Value;
                BatteryRequestPermission? permission = null;
                bool awaitingPermission = false;
                if (state.HasSwitchPro)
                {
                    permission = BatteryRequestPermission.SwitchPro;
                    awaitingPermission = !switchProAllowed;
                }
                else if (_keychron.ContainsKey(s.Key))
                {
                    permission = BatteryRequestPermission.KeychronM6;
                    awaitingPermission = keychronPermission is not { IsCancellationRequested: false };
                }

                return new DeviceView(s.Key, state.Name, state.Percent, state.Source, state.ReadAt, state.Connected,
                    state.Kind, state.Buds, state.Charging, permission, awaitingPermission);
            })
            .OrderBy(v => v.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        string summary = string.Join("; ", views.Select(v =>
            $"{v.Name} [{v.Kind}] {(v.Percent is int p ? p + "%" : "?")} {v.Source?.ToString() ?? "-"}" +
            $"{(v.Connected ? "" : " disconnected")}{(v.AwaitingPermission ? " awaiting permission" : "")}"));
        if (summary != _lastSummary)
        {
            _lastSummary = summary;
            Log.Write("devices: " + (summary.Length > 0 ? summary : "none") + $" | HID endpoints: {_endpoints.Count}");
        }

        return views;
    }

    private string? _lastSummary;

    private readonly HashSet<string> _scannedKeys = new(StringComparer.Ordinal);

    private static void ReadKeychronIfAllowed(State state, KeychronM6BatteryEndpoint receiver,
        CancellationToken? permission, in HidPollInput input)
    {
        if (state.Name.Length == 0)
        {
            state.Name = KeychronM6BatteryEndpoint.ReceiverName;
            state.Kind = DeviceKind.Mouse;
            state.Connected = true;
        }

        if (permission is not CancellationToken token || token.IsCancellationRequested)
        {
            state.Percent = null;
            state.Source = null;
            state.ReadAt = null;
            state.LastHidAttempt = null;
            state.LastHidSuccess = null;
            return;
        }

        if (!PollPolicy.ShouldReadHid(input))
        {
            return;
        }

        state.LastHidAttempt = input.Now;
        (int? percent, bool? connected) = receiver.Read(token);
        if (token.IsCancellationRequested)
        {
            return;
        }

        if (connected is bool link)
        {
            state.Connected = link;
            if (link)
            {
                state.Name = KeychronM6BatteryEndpoint.MouseName;
            }
        }

        string result = percent is int p ? p + "%" : connected == false ? "no active M6 link" : "no valid reply";
        Log.Write($"Keychron read {state.Name}: {result}");
        if (percent is int level)
        {
            state.Percent = level;
            state.Source = BatterySource.KeychronM6;
            state.ReadAt = input.Now;
            state.LastHidSuccess = input.Now;
        }
    }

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

    /// <summary>
    /// Without the user's permission nothing is sent and no level is shown (a value read before the permission
    /// was withdrawn is dropped). With it, the request follows the same rules as a HID request.
    /// </summary>
    private static void ReadSwitchProIfAllowed(State state, List<SwitchProEndpoint> controllers, bool allowed,
        in HidPollInput input)
    {
        if (!allowed)
        {
            if (state.Source == BatterySource.SwitchPro)
            {
                state.Percent = null;
                state.Source = null;
                state.ReadAt = null;
                state.Charging = false;
            }

            // Forget both times: a later permission reads at once instead of looking like a retry after a failure.
            state.LastSwitchProSuccess = null;
            state.LastSwitchProAttempt = null;
            return;
        }

        if (controllers.Count == 0 || !PollPolicy.ShouldReadHid(input))
        {
            return;
        }

        state.LastSwitchProAttempt = input.Now;
        SwitchProReading? reading = null;
        foreach (SwitchProEndpoint controller in controllers)
        {
            reading = SwitchProSource.Read(controller);
            if (reading is not null)
            {
                break;
            }
        }

        string result = reading is SwitchProReading r
            ? $"level {r.Level}/8 ({r.Percent}%){(r.Charging ? ", charging" : "")}"
            : "no valid reply";
        Log.Write($"Switch Pro read {state.Name}: {result}" +
                  (input.JustReconnected ? " (after reconnect)" : input.Manual ? " (manual)" : ""));
        if (reading is SwitchProReading ok)
        {
            state.Percent = ok.Percent;
            state.Charging = ok.Charging;
            state.Source = BatterySource.SwitchPro;
            state.ReadAt = input.Now;
            state.LastSwitchProSuccess = input.Now;
        }
    }

    private static string Show(int? percent) => percent is int p ? p + "%" : "?";
}
