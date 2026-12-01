using System.Buffers.Binary;
using System.Runtime.InteropServices;
using DeviceBatteryTray.Native;
using Microsoft.Win32.SafeHandles;

namespace DeviceBatteryTray.Battery;

/// <summary>Read-only status queries for the M6 8K through its Ultra-Link 8K receiver.</summary>
internal sealed record KeychronM6BatteryEndpoint(string Path)
{
    private const ushort VendorId = 0x3434;
    private const ushort ReceiverId = 0xD028;
    private const ushort MouseId = 0xD049;
    private const ushort UsagePage = 0xFFC1;
    private const int ReportLength = 64;
    private const byte ReceiverStateCommand = 0x03;
    private const byte MouseStatusCommand = 0x06;
    private static readonly TimeSpan QueryTimeout = TimeSpan.FromMilliseconds(1200);

    public const string ReceiverName = "Keychron Ultra-Link 8K";
    public const string MouseName = "Keychron M6 8K";

    public static bool IsReceiver(SafeFileHandle handle, HidpCaps caps)
    {
        if (caps.UsagePage != UsagePage || caps.Usage != 1 ||
            caps.InputReportByteLength != ReportLength || caps.OutputReportByteLength != ReportLength)
        {
            return false;
        }

        var attributes = new HiddAttributes { Size = Marshal.SizeOf<HiddAttributes>() };
        return Win32.HidD_GetAttributes(handle, ref attributes) &&
               attributes.VendorId == VendorId && attributes.ProductId == ReceiverId;
    }

    public (int? Percent, bool? Connected) Read(CancellationToken permission) =>
        ReadAsync(permission).GetAwaiter().GetResult();

    private async Task<(int? Percent, bool? Connected)> ReadAsync(CancellationToken permission)
    {
        if (permission.IsCancellationRequested)
        {
            return default;
        }

        using SafeFileHandle handle = Win32.CreateFileW(Path, Win32.GENERIC_READ | Win32.GENERIC_WRITE,
            Win32.FILE_SHARE_READ_WRITE, IntPtr.Zero, Win32.OPEN_EXISTING, Win32.FILE_FLAG_OVERLAPPED, IntPtr.Zero);
        if (handle.IsInvalid || !Win32.HidD_GetPreparsedData(handle, out IntPtr preparsed))
        {
            return default;
        }

        try
        {
            // Recheck the identity on the same handle that will send the requests.
            if (Win32.HidP_GetCaps(preparsed, out HidpCaps caps) != Win32.HIDP_STATUS_SUCCESS || !IsReceiver(handle, caps))
            {
                return default;
            }
        }
        finally
        {
            Win32.HidD_FreePreparsedData(preparsed);
        }

        bool? connected = null;
        try
        {
            using var stream = new FileStream(handle, FileAccess.ReadWrite, bufferSize: 0, isAsync: true);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(permission);
            timeout.CancelAfter(QueryTimeout);
            // The receiver is shared by several models. Check its active slots before asking the mouse.
            byte[]? receiver = await QueryAsync(stream, 0xB5, ReceiverStateCommand, 0xB6, timeout.Token).ConfigureAwait(false);
            connected = receiver is null ? null : ParseConnection(receiver);
            if (connected != true)
            {
                return (null, connected);
            }

            byte[]? status = await QueryAsync(stream, 0xB3, MouseStatusCommand, 0xB4, timeout.Token).ConfigureAwait(false);
            return (status is null ? null : ParseBattery(status), true);
        }
        catch (Exception e) when (e is IOException or OperationCanceledException or UnauthorizedAccessException or
                                      ArgumentException)
        {
            return (null, connected);
        }
    }

    private static async Task<byte[]?> QueryAsync(FileStream stream, byte requestId, byte command, byte replyId,
        CancellationToken cancellationToken)
    {
        var request = new byte[ReportLength];
        request[0] = requestId;
        request[1] = command;
        await stream.WriteAsync(request, cancellationToken).ConfigureAwait(false);

        var reply = new byte[ReportLength];
        while (true)
        {
            int length = await stream.ReadAsync(reply, cancellationToken).ConfigureAwait(false);
            if (length == 0)
            {
                return null;
            }

            if (length == ReportLength && reply[0] == replyId && reply[1] == command)
            {
                return reply;
            }
        }
    }

    // Each slot contains a little-endian vendor/product pair and a live-link flag.
    internal static bool? ParseConnection(ReadOnlySpan<byte> reply)
    {
        if (reply.Length != ReportLength || reply[0] != 0xB6 || reply[1] != ReceiverStateCommand)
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

    internal static int? ParseBattery(ReadOnlySpan<byte> reply)
    {
        if (reply.Length != ReportLength || reply[0] != 0xB4 || reply[1] != MouseStatusCommand)
        {
            return null;
        }

        int percent = reply[20] & 0x7F; // The high bit indicates charging.
        return percent <= 100 ? percent : null;
    }
}
