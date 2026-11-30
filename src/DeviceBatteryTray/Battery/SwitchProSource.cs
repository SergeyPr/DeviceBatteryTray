using DeviceBatteryTray.Native;
using DeviceBatteryTray.Services;
using Microsoft.Win32.SafeHandles;

namespace DeviceBatteryTray.Battery;

/// <summary>A Bluetooth HID collection identified as a Nintendo Switch Pro Controller (or one acting as it).</summary>
internal sealed record SwitchProEndpoint(string Path, string ContainerKey);

/// <summary>
/// Switch Pro controllers (e.g. 8BitDo Ultimate 2C Bluetooth) declare no standard battery usage; the level
/// comes only in reply to a request. This is the app's single exception to "nothing is written to a device":
/// discovery reads descriptors Windows already holds, and <see cref="Read"/> sends exactly
/// <see cref="SwitchProProtocol.DeviceInfoRequest"/>, only with the user's permission, gated by PollPolicy.
/// </summary>
internal static class SwitchProSource
{
    private static readonly TimeSpan ReplyTimeout = TimeSpan.FromSeconds(1);
    private static int _counter;

    public static IReadOnlyList<SwitchProEndpoint> Discover(DeviceTopology topology)
    {
        Win32.HidD_GetHidGuid(out Guid hidGuid);
        var endpoints = new List<SwitchProEndpoint>();
        foreach (string path in DeviceProperties.PresentInterfaces(hidGuid).Where(SwitchProProtocol.IsCandidatePath))
        {
            using SafeFileHandle handle = Win32.CreateFileW(path, 0, Win32.FILE_SHARE_READ_WRITE, IntPtr.Zero,
                Win32.OPEN_EXISTING, 0, IntPtr.Zero);
            if (handle.IsInvalid)
            {
                continue;
            }

            if (Describe(handle) is not HidDescriptorSummary summary || !SwitchProProtocol.MatchesDescriptor(summary))
            {
                Log.Write("Switch Pro candidate skipped: its HID descriptor is not a Pro Controller's");
                continue;
            }

            string? instanceId = DeviceProperties.InterfaceInstanceId(path);
            string key = instanceId is null ? "path:" + path.ToUpperInvariant() : topology.ContainerKeyFor(instanceId);
            endpoints.Add(new SwitchProEndpoint(path, key));
        }

        return endpoints;
    }

    /// <summary>Sends the device-info request once; returns the battery state, or null without a valid reply.</summary>
    public static SwitchProReading? Read(SwitchProEndpoint endpoint)
    {
        if (!SwitchProProtocol.IsCandidatePath(endpoint.Path))
        {
            return null;
        }

        SafeFileHandle handle = Win32.CreateFileW(endpoint.Path, Win32.GENERIC_READ | Win32.GENERIC_WRITE,
            Win32.FILE_SHARE_READ_WRITE, IntPtr.Zero, Win32.OPEN_EXISTING, Win32.FILE_FLAG_OVERLAPPED, IntPtr.Zero);
        if (handle.IsInvalid)
        {
            handle.Dispose();
            return null;
        }

        // Check the descriptor again on the handle that will be written to: the path could now be another device.
        if (Describe(handle) is not HidDescriptorSummary summary || !SwitchProProtocol.MatchesDescriptor(summary))
        {
            handle.Dispose();
            return null;
        }

        try
        {
            using var stream = new FileStream(handle, FileAccess.ReadWrite, bufferSize: 0, isAsync: true);
            byte[] request = SwitchProProtocol.DeviceInfoRequest(Interlocked.Increment(ref _counter));

            // One deadline for the write and the reply: a stuck device must not block the poll thread.
            using var timeout = new CancellationTokenSource(ReplyTimeout);
            stream.WriteAsync(request, timeout.Token).AsTask().GetAwaiter().GetResult();

            // Other input reports (buttons, sticks) keep arriving; wait for the reply among them.
            var reply = new byte[SwitchProProtocol.InputReportLength];
            while (true)
            {
                int length = stream.ReadAsync(reply, timeout.Token).AsTask().GetAwaiter().GetResult();
                if (SwitchProProtocol.ParseDeviceInfoReply(reply.AsSpan(0, length)) is SwitchProReading reading)
                {
                    return reading;
                }
            }
        }
        catch (Exception e) when (e is IOException or OperationCanceledException or UnauthorizedAccessException or
                                      ArgumentException)
        {
            return null;
        }
        finally
        {
            handle.Dispose(); // also when the FileStream could not be created
        }
    }

    private static HidDescriptorSummary? Describe(SafeFileHandle handle)
    {
        if (!Win32.HidD_GetPreparsedData(handle, out IntPtr preparsed))
        {
            return null;
        }

        try
        {
            if (Win32.HidP_GetCaps(preparsed, out HidpCaps caps) != Win32.HIDP_STATUS_SUCCESS)
            {
                return null;
            }

            return new HidDescriptorSummary(caps.UsagePage, caps.Usage, caps.InputReportByteLength,
                caps.OutputReportByteLength, Values(preparsed, 0, caps.NumberInputValueCaps),
                Values(preparsed, 1, caps.NumberOutputValueCaps));
        }
        finally
        {
            Win32.HidD_FreePreparsedData(preparsed);
        }
    }

    /// <summary>(usage page, report id) of every value a report type declares; 0 = input, 1 = output.</summary>
    private static HashSet<(ushort Page, byte ReportId)> Values(IntPtr preparsed, int reportType, ushort count)
    {
        var result = new HashSet<(ushort Page, byte ReportId)>();
        if (count == 0)
        {
            return result;
        }

        var valueCaps = new HidpValueCaps[count];
        ushort length = count;
        if (Win32.HidP_GetValueCaps(reportType, valueCaps, ref length, preparsed) == Win32.HIDP_STATUS_SUCCESS)
        {
            for (int i = 0; i < length; i++)
            {
                result.Add((valueCaps[i].UsagePage, valueCaps[i].ReportId));
            }
        }

        return result;
    }
}
