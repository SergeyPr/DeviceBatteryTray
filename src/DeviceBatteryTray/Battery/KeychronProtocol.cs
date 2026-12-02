using System.Buffers.Binary;

namespace DeviceBatteryTray.Battery;

/// <summary>
/// Receiver slot and mouse battery status reports for the Keychron M6 8K (see docs/TECHNICAL.md, "Keychron M6 8K").
/// Sources: <c>B3 06</c> as in Keychron Launcher traffic documented by oBusk/squeak (docs/protocol.md);
/// <c>B5 03</c> and the slot layout from csutcliff/keychron-battery-dkms (keychron_battery.c).
/// </summary>
internal static class KeychronProtocol
{
    public const string ReceiverName = "Keychron Ultra-Link 8K";
    public const string MouseName = "Keychron M6 8K";
    public const int ReportLength = 64;

    private const ushort VendorId = 0x3434;
    private const ushort ReceiverId = 0xD028;
    private const ushort MouseId = 0xD049;
    private const byte ReceiverRequestId = 0xB5;
    private const byte ReceiverReplyId = 0xB6;
    private const byte ReceiverStateCommand = 0x03;
    private const byte MouseRequestId = 0xB3;
    private const byte MouseReplyId = 0xB4;
    private const byte MouseStatusCommand = 0x06;

    public static bool MatchesReceiver(ushort vendorId, ushort productId, HidDescriptorSummary descriptor) =>
        vendorId == VendorId && productId == ReceiverId &&
        descriptor.UsagePage == 0xFFC1 && descriptor.Usage == 1 &&
        descriptor.InputReportLength == ReportLength && descriptor.OutputReportLength == ReportLength &&
        descriptor.InputValues.Any(value => value.ReportId == MouseReplyId) &&
        descriptor.InputValues.Any(value => value.ReportId == ReceiverReplyId) &&
        descriptor.OutputValues.Any(value => value.ReportId == MouseRequestId) &&
        descriptor.OutputValues.Any(value => value.ReportId == ReceiverRequestId);

    public static byte[] ReceiverStateRequest() => Request(ReceiverRequestId, ReceiverStateCommand);

    public static byte[] MouseStatusRequest() => Request(MouseRequestId, MouseStatusCommand);

    public static bool IsReceiverStateReply(ReadOnlySpan<byte> reply) =>
        reply.Length == ReportLength && reply[0] == ReceiverReplyId && reply[1] == ReceiverStateCommand;

    public static bool IsMouseStatusReply(ReadOnlySpan<byte> reply) =>
        reply.Length == ReportLength && reply[0] == MouseReplyId && reply[1] == MouseStatusCommand;

    public static bool? ParseConnection(ReadOnlySpan<byte> reply)
    {
        if (!IsReceiverStateReply(reply))
        {
            return null;
        }

        const int firstSlot = 3;
        const int slotLength = 5;
        const int slotCount = 3;
        for (int offset = firstSlot; offset < firstSlot + slotLength * slotCount; offset += slotLength)
        {
            ReadOnlySpan<byte> slot = reply.Slice(offset, slotLength);
            if (slot[4] == 1 && BinaryPrimitives.ReadUInt16LittleEndian(slot) == VendorId &&
                BinaryPrimitives.ReadUInt16LittleEndian(slot[2..]) == MouseId)
            {
                return true;
            }
        }

        return false;
    }

    public static int? ParseBattery(ReadOnlySpan<byte> reply)
    {
        if (!IsMouseStatusReply(reply))
        {
            return null;
        }

        int percent = reply[20] & 0x7F; // The high bit indicates charging.
        return percent <= 100 ? percent : null;
    }

    private static byte[] Request(byte reportId, byte command)
    {
        var report = new byte[ReportLength];
        report[0] = reportId;
        report[1] = command;
        return report;
    }
}
