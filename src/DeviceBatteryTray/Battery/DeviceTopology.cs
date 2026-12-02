using DeviceBatteryTray.Native;

namespace DeviceBatteryTray.Battery;

/// <summary>
/// Snapshot of the present devices, grouped by physical device (container), with the Bluetooth
/// battery levels and connection flags Windows already holds. Capturing it sends nothing to any device.
/// </summary>
internal sealed class DeviceTopology
{
    private static readonly Guid LocalMachineContainer = new("00000000-0000-0000-ffff-ffffffffffff");

    internal sealed class BluetoothState
    {
        private enum BluetoothTransport { Other, Classic, LowEnergy }

        private readonly Dictionary<uint, (BluetoothTransport Transport, bool? Connected, int? Percent)> _roots = [];
        private int? _cachedPercent;

        public bool HasRoot => _roots.Count > 0;

        public bool Connected => _roots.Values.Any(root => root.Connected == true) ||
                                 _roots.Values.All(root => root.Connected is null);

        public int? Percent => _roots.Values.Any(root => root.Connected == true)
            ? _roots.Values.Where(root => root.Connected == true).Max(root => root.Percent)
            : _cachedPercent;

        public void AddRoot(uint node, string instanceId, bool? connected)
        {
            _roots.TryAdd(node, (TransportFor(instanceId), connected, null));
        }

        public void AddBattery(string instanceId, uint? owner, byte level)
        {
            if (level > 100)
            {
                return;
            }

            _cachedPercent = Math.Max(_cachedPercent ?? 0, level);
            if (owner is uint root && _roots.TryGetValue(root, out var state))
            {
                _roots[root] = (state.Transport, state.Connected, Math.Max(state.Percent ?? 0, level));
                return;
            }

            // Some Bluetooth services are not below their device root in the Windows tree.
            // Use the transport only when it identifies a single possible owner.
            BluetoothTransport transport = TransportFor(instanceId);
            if (owner is null && transport != BluetoothTransport.Other)
            {
                uint[] candidates = _roots.Where(pair => pair.Value.Transport == transport)
                    .Select(pair => pair.Key).Take(2).ToArray();
                if (candidates.Length == 1)
                {
                    uint candidate = candidates[0];
                    var match = _roots[candidate];
                    _roots[candidate] = (match.Transport, match.Connected, Math.Max(match.Percent ?? 0, level));
                }
            }
        }

        private static BluetoothTransport TransportFor(string instanceId)
        {
            if (instanceId.StartsWith(@"BTHENUM\", StringComparison.OrdinalIgnoreCase) ||
                instanceId.StartsWith(@"BTHHFENUM\", StringComparison.OrdinalIgnoreCase))
            {
                return BluetoothTransport.Classic;
            }

            if (instanceId.StartsWith(@"BTHLE\", StringComparison.OrdinalIgnoreCase) ||
                instanceId.StartsWith(@"BTHLEDEVICE\", StringComparison.OrdinalIgnoreCase))
            {
                return BluetoothTransport.LowEnergy;
            }

            return BluetoothTransport.Other;
        }
    }

    public required IReadOnlyDictionary<string, ContainerInfo> Containers { get; init; }

    /// <summary>Device instance id (upper case) to container key.</summary>
    public required IReadOnlyDictionary<string, string> InstanceToContainer { get; init; }

    /// <summary>Container key to the Windows Bluetooth battery percentage.</summary>
    public required IReadOnlyDictionary<string, int> WindowsBattery { get; init; }

    /// <summary>Container key to the Apple product id of classic Bluetooth Apple/Beats audio devices (AirPods).</summary>
    public IReadOnlyDictionary<string, ushort> AppleModels { get; init; } = new Dictionary<string, ushort>();

    public string ContainerKeyFor(string instanceId) =>
        InstanceToContainer.TryGetValue(instanceId.ToUpperInvariant(), out string? key) ? key : InstanceKey(instanceId);

    public static DeviceTopology Capture()
    {
        var instanceToContainer = new Dictionary<string, string>(StringComparer.Ordinal);
        var bluetooth = new Dictionary<string, BluetoothState>(StringComparer.Ordinal);
        var bluetoothRoots = new HashSet<uint>();
        var batteryNodes = new List<(BluetoothState State, string Id, uint Node, byte Level)>();
        var rootName = new Dictionary<string, string>(StringComparer.Ordinal);
        var anyName = new Dictionary<string, string>(StringComparer.Ordinal);
        var kinds = new Dictionary<string, DeviceKind>(StringComparer.Ordinal);
        var appleModels = new Dictionary<string, ushort>(StringComparer.Ordinal);

        foreach (string id in DeviceProperties.PresentDeviceIds())
        {
            if (!DeviceProperties.TryLocate(id, out uint node))
            {
                continue;
            }

            Guid? container = DeviceProperties.GetGuid(node, DevKeys.ContainerId);
            string key = container is Guid g && g != LocalMachineContainer && g != Guid.Empty
                ? g.ToString("B").ToUpperInvariant()
                : InstanceKey(id);
            instanceToContainer[id.ToUpperInvariant()] = key;

            if (AppleModelFromInstanceId(id) is ushort model)
            {
                appleModels[key] = model;
            }

            string? name = DeviceProperties.GetString(node, DevKeys.FriendlyName);
            if (name is not null)
            {
                anyName.TryAdd(key, name);
            }

            bool isBluetoothRoot = IsBluetoothRoot(id);
            if (isBluetoothRoot)
            {
                if (name is not null)
                {
                    rootName[key] = name;
                }

                DeviceKind kind = DeviceKinds.FromCategory(DeviceProperties.GetFirstString(node, DevKeys.ContainerCategory));
                if (kind == DeviceKind.Other && DeviceProperties.GetUInt32(node, DevKeys.BluetoothClassOfDevice) is uint cod)
                {
                    kind = DeviceKinds.FromClassOfDevice(cod);
                }

                kinds[key] = kind;
            }
            else if (!kinds.ContainsKey(key) &&
                     DeviceKinds.FromCategory(DeviceProperties.GetFirstString(node, DevKeys.ContainerCategory)) is var other &&
                     other != DeviceKind.Other)
            {
                kinds[key] = other; // non-Bluetooth devices (e.g. USB receivers) may carry the category too
            }

            byte? level = DeviceProperties.GetByte(node, DevKeys.BluetoothBattery);
            if (isBluetoothRoot || level is <= 100)
            {
                if (!bluetooth.TryGetValue(key, out BluetoothState? state))
                {
                    state = new BluetoothState();
                    bluetooth.Add(key, state);
                }

                if (isBluetoothRoot)
                {
                    bluetoothRoots.Add(node);
                    state.AddRoot(node, id, DeviceProperties.GetBool(node, DevKeys.BluetoothConnected));
                }

                if (level is byte percent && percent <= 100)
                {
                    batteryNodes.Add((state, id, node, percent));
                }
            }
        }

        foreach (var (state, id, node, level) in batteryNodes)
        {
            state.AddBattery(id, FindBluetoothRoot(node, bluetoothRoots), level);
        }

        var containers = new Dictionary<string, ContainerInfo>(StringComparer.Ordinal);
        var battery = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (string key in instanceToContainer.Values.Distinct())
        {
            BluetoothState? state = bluetooth.GetValueOrDefault(key);
            string name = rootName.GetValueOrDefault(key) ?? anyName.GetValueOrDefault(key) ?? key;
            containers[key] = new ContainerInfo(key, name, state?.HasRoot ?? false, state?.Connected ?? true,
                kinds.GetValueOrDefault(key, DeviceKind.Other));
            if (state?.Percent is int percent)
            {
                battery.Add(key, percent);
            }
        }

        return new DeviceTopology
        {
            Containers = containers,
            InstanceToContainer = instanceToContainer,
            WindowsBattery = battery,
            AppleModels = appleModels,
        };
    }

    internal static bool IsBluetoothRoot(string instanceId) =>
        instanceId.StartsWith(@"BTHENUM\DEV_", StringComparison.OrdinalIgnoreCase) ||
        instanceId.StartsWith(@"BTHLE\DEV_", StringComparison.OrdinalIgnoreCase);

    private static uint? FindBluetoothRoot(uint node, HashSet<uint> roots)
    {
        while (!roots.Contains(node))
        {
            if (Win32.CM_Get_Parent(out uint parent, node, 0) != Win32.CR_SUCCESS)
            {
                return null;
            }

            node = parent;
        }

        return node;
    }

    /// <summary>
    /// Classic Bluetooth service nodes carry the device id, e.g. <c>BTHENUM\{0000110B-...}_VID&amp;0001004C_PID&amp;201B\...</c>:
    /// vendor source 0001 (Bluetooth SIG) with Apple's company id 004C, and the model as PID.
    /// </summary>
    internal static ushort? AppleModelFromInstanceId(string instanceId)
    {
        const string marker = "_VID&0001004C_PID&";
        int at = instanceId.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
        if (!instanceId.StartsWith(@"BTHENUM\", StringComparison.OrdinalIgnoreCase) || at < 0 ||
            at + marker.Length + 4 > instanceId.Length)
        {
            return null;
        }

        return ushort.TryParse(instanceId.AsSpan(at + marker.Length, 4), System.Globalization.NumberStyles.HexNumber,
            System.Globalization.CultureInfo.InvariantCulture, out ushort model)
            ? model
            : null;
    }

    private static string InstanceKey(string instanceId) => "dev:" + instanceId.ToUpperInvariant();
}
