namespace DeviceBatteryTray.Battery;

internal enum BatterySource
{
    /// <summary>Value Windows keeps for Bluetooth devices (HFP / GATT Battery Service).</summary>
    Windows,

    /// <summary>Standard HID battery usage read from the device.</summary>
    Hid,

    /// <summary>Bluetooth LE advertisements the device broadcasts on its own (AirPods).</summary>
    AppleBle,

    /// <summary>Reply to the Switch Pro device-info request, sent only with the user's permission.</summary>
    SwitchPro,

    /// <summary>Reply to the Keychron receiver status query, sent only with the user's permission.</summary>
    KeychronM6,
}

internal enum BatteryRequestPermission
{
    SwitchPro,
    KeychronM6,
}

/// <summary>Per-part details for earbuds; the case value may be older than the buds (see CaseReadAt).</summary>
internal sealed record BudsDetail(
    int? Left,
    int? Right,
    int? Case,
    bool ChargingLeft,
    bool ChargingRight,
    bool ChargingCase,
    DateTimeOffset? CaseReadAt);

internal enum BatteryLevel
{
    Unknown,
    Normal,
    Low,
    Critical,
}

/// <summary>
/// What the UI shows for one physical device. <paramref name="RequestPermission"/> identifies the permission
/// needed to request its level; <paramref name="AwaitingPermission"/> means the user has not
/// allowed those requests, so the device is shown greyed out without a level.
/// </summary>
internal sealed record DeviceView(
    string Key,
    string Name,
    int? Percent,
    BatterySource? Source,
    DateTimeOffset? ReadAt,
    bool Connected,
    DeviceKind Kind = DeviceKind.Other,
    BudsDetail? Buds = null,
    bool Charging = false,
    BatteryRequestPermission? RequestPermission = null,
    bool AwaitingPermission = false)
{
    public BatteryLevel Level(int lowPercent, int criticalPercent) => Percent switch
    {
        null => BatteryLevel.Unknown,
        int p when p <= criticalPercent => BatteryLevel.Critical,
        int p when p <= lowPercent => BatteryLevel.Low,
        _ => BatteryLevel.Normal,
    };
}

/// <summary>One physical device as Windows groups it (a device container).</summary>
internal sealed record ContainerInfo(string Key, string Name, bool IsBluetooth, bool Connected, DeviceKind Kind);
