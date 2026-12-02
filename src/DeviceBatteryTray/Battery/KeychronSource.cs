using System.Runtime.InteropServices;
using DeviceBatteryTray.Native;
using Microsoft.Win32.SafeHandles;

namespace DeviceBatteryTray.Battery;

internal sealed record KeychronEndpoint(string Path);

internal readonly record struct KeychronReading(int? Percent, bool? Connected);

/// <summary>
/// Discovers Ultra-Link 8K receivers without writing and sends status queries only with consent.
/// The receiver-state query is the Keychron-specific connection check: the receiver answers it from its own
/// slot table without involving the mouse. The mouse status request follows only after a fresh reply reports
/// a live M6 8K link and the caller's power-safe gate allows it.
/// </summary>
internal static class KeychronSource
{
    private static readonly TimeSpan QueryTimeout = TimeSpan.FromMilliseconds(1200);

    public static IReadOnlyDictionary<string, KeychronEndpoint> Discover(DeviceTopology topology)
    {
        Win32.HidD_GetHidGuid(out Guid hidGuid);
        var endpoints = new Dictionary<string, KeychronEndpoint>(StringComparer.Ordinal);
        foreach (string path in DeviceProperties.PresentInterfaces(hidGuid))
        {
            if (!path.Contains(@"HID#VID_3434&PID_D028", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            using SafeFileHandle handle = Open(path, 0, 0);
            if (!IsReceiver(handle))
            {
                continue;
            }

            string? instanceId = DeviceProperties.InterfaceInstanceId(path);
            string key = instanceId is null ? "path:" + path.ToUpperInvariant() : topology.ContainerKeyFor(instanceId);
            endpoints.TryAdd("keychron-m6:" + key, new KeychronEndpoint(path));
        }

        return endpoints;
    }

    /// <param name="mayAskMouse">Called only after a fresh reply reports a live M6 link; false sends nothing more.</param>
    public static KeychronReading Read(KeychronEndpoint endpoint, CancellationToken permission, Func<bool> mayAskMouse)
    {
        if (permission.IsCancellationRequested)
        {
            return default;
        }

        using SafeFileHandle handle = Open(endpoint.Path, Win32.GENERIC_READ | Win32.GENERIC_WRITE, Win32.FILE_FLAG_OVERLAPPED);
        // Validate the same handle that will be written to, even if discovery already checked the path.
        if (permission.IsCancellationRequested || !IsReceiver(handle))
        {
            return default;
        }

        try
        {
            using var stream = new FileStream(handle, FileAccess.ReadWrite, bufferSize: 0, isAsync: true);
            return ReadReportsAsync(stream, permission, mayAskMouse).GetAwaiter().GetResult();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return default;
        }
    }

    internal static async Task<KeychronReading> ReadReportsAsync(Stream stream, CancellationToken permission,
        Func<bool> mayAskMouse)
    {
        bool? connected = null;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(permission);
        timeout.CancelAfter(QueryTimeout);
        try
        {
            byte[]? receiver = await QueryAsync(stream, KeychronProtocol.ReceiverStateRequest(),
                receiverQuery: true, timeout.Token).ConfigureAwait(false);
            permission.ThrowIfCancellationRequested();
            connected = receiver is null ? null : KeychronProtocol.ParseConnection(receiver);
            if (connected != true || !mayAskMouse())
            {
                return new KeychronReading(null, connected);
            }

            byte[]? status = await QueryAsync(stream, KeychronProtocol.MouseStatusRequest(),
                receiverQuery: false, timeout.Token).ConfigureAwait(false);
            permission.ThrowIfCancellationRequested();
            return new KeychronReading(status is null ? null : KeychronProtocol.ParseBattery(status), true);
        }
        catch (OperationCanceledException) when (permission.IsCancellationRequested)
        {
            return default;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            return new KeychronReading(null, connected);
        }
    }

    private static async Task<byte[]?> QueryAsync(Stream stream, byte[] request, bool receiverQuery,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await stream.WriteAsync(request, cancellationToken).ConfigureAwait(false);
        var reply = new byte[KeychronProtocol.ReportLength];
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int length = await stream.ReadAsync(reply, cancellationToken).ConfigureAwait(false);
            if (length == 0)
            {
                return null;
            }

            if (receiverQuery ? KeychronProtocol.IsReceiverStateReply(reply.AsSpan(0, length))
                : KeychronProtocol.IsMouseStatusReply(reply.AsSpan(0, length)))
            {
                return reply;
            }
        }
    }

    private static bool IsReceiver(SafeFileHandle handle)
    {
        var attributes = new HiddAttributes { Size = Marshal.SizeOf<HiddAttributes>() };
        return !handle.IsInvalid && Win32.HidD_GetAttributes(handle, ref attributes) &&
               HidDescriptorReader.Read(handle) is HidDescriptorSummary descriptor &&
               KeychronProtocol.MatchesReceiver(attributes.VendorId, attributes.ProductId, descriptor);
    }

    private static SafeFileHandle Open(string path, uint access, uint flags) =>
        Win32.CreateFileW(path, access, Win32.FILE_SHARE_READ_WRITE, IntPtr.Zero, Win32.OPEN_EXISTING, flags, IntPtr.Zero);
}
