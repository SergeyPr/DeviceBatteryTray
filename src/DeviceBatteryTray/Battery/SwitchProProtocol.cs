namespace DeviceBatteryTray.Battery;

/// <summary>Battery state from a Switch Pro reply: level 0..8 (in steps of 2) and the charging flag.</summary>
internal readonly record struct SwitchProReading(int Level, bool Charging)
{
    /// <summary>
    /// The controller reports only five levels. The upper ones follow SDL (level / 8); "critical" (2) and
    /// "empty" (0) are placed below the default low/critical thresholds, so the usual warnings appear.
    /// </summary>
    public int Percent => Level switch
    {
        >= 8 => 100,
        >= 6 => 75,
        >= 4 => 50,
        >= 2 => 15,
        _ => 5,
    };
}

/// <summary>What a HID collection's descriptor declares, as Windows already holds it (no device traffic).</summary>
internal sealed record HidDescriptorSummary(
    ushort UsagePage,
    ushort Usage,
    ushort InputReportLength,
    ushort OutputReportLength,
    IReadOnlySet<(ushort Page, byte ReportId)> InputValues,
    IReadOnlySet<(ushort Page, byte ReportId)> OutputValues);

/// <summary>
/// The one request the app may send to a device: the Nintendo Switch Pro Controller "request device info"
/// subcommand (0x02), which only reads. Its reply carries the battery level. Used only with the user's
/// permission and only for devices that pass every identity check below (see docs/TECHNICAL.md).
/// </summary>
internal static class SwitchProProtocol
{
    public const int OutputReportLength = 49;
    public const int InputReportLength = 362;
    private const ushort VendorPage = 0xFF01;

    /// <summary>Bluetooth HID service, vendor source 0002 (USB-IF), Nintendo VID 057E, Pro Controller 2009.</summary>
    private const string BluetoothHidMarker = "{00001124-0000-1000-8000-00805f9b34fb}_vid&0002057e_pid&2009";

    /// <summary>Neutral rumble data: both motors at rest, so the request never makes the controller vibrate.</summary>
    private static readonly byte[] NeutralRumble = [0x00, 0x01, 0x40, 0x40, 0x00, 0x01, 0x40, 0x40];

    private const byte OutputReportId = 0x01;
    private const byte SubcommandDeviceInfo = 0x02;
    private const byte ReplyReportId = 0x21;
    private const byte AckDeviceInfo = 0x82;
    private const byte ControllerTypePro = 0x03;

    /// <summary>Only Bluetooth: over USB the controller needs a handshake, which the app never sends.</summary>
    public static bool IsCandidatePath(string interfacePath) =>
        interfacePath.Contains(BluetoothHidMarker, StringComparison.OrdinalIgnoreCase);

    /// <summary>The descriptor must be exactly a Pro Controller's: a gamepad, its vendor reports and lengths.</summary>
    public static bool MatchesDescriptor(HidDescriptorSummary d) =>
        d.UsagePage == 0x0001 && d.Usage == 0x0005 &&
        d.InputReportLength == InputReportLength && d.OutputReportLength == OutputReportLength &&
        d.InputValues.Contains((VendorPage, ReplyReportId)) && d.InputValues.Contains((VendorPage, 0x30)) &&
        d.OutputValues.Contains((VendorPage, OutputReportId));

    /// <summary>The complete output report; nothing else is ever written. Only the low 4 bits of
    /// <paramref name="counter"/> are used.</summary>
    public static byte[] DeviceInfoRequest(int counter)
    {
        var report = new byte[OutputReportLength];
        report[0] = OutputReportId;
        report[1] = (byte)(counter & 0x0F);
        NeutralRumble.CopyTo(report, 2);
        report[10] = SubcommandDeviceInfo;
        return report;
    }

    /// <summary>
    /// Accepts only the reply to the device-info request from a Pro Controller: report 0x21, ACK 0x82,
    /// subcommand 0x02, controller type 0x03, and a valid level. Bytes after the type (the controller's
    /// Bluetooth address) are never read.
    /// </summary>
    public static SwitchProReading? ParseDeviceInfoReply(ReadOnlySpan<byte> reply)
    {
        if (reply.Length < 18 || reply[0] != ReplyReportId || reply[13] != AckDeviceInfo ||
            reply[14] != SubcommandDeviceInfo || reply[17] != ControllerTypePro)
        {
            return null;
        }

        int nibble = reply[2] >> 4;
        int level = nibble & 0x0E;
        return level <= 8 ? new SwitchProReading(level, (nibble & 0x01) != 0) : null;
    }
}
