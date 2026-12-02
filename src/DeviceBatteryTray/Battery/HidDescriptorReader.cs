using DeviceBatteryTray.Native;
using Microsoft.Win32.SafeHandles;

namespace DeviceBatteryTray.Battery;

/// <summary>What a HID collection's descriptor declares, as Windows already holds it (no device traffic).</summary>
internal sealed record HidDescriptorSummary(
    ushort UsagePage,
    ushort Usage,
    ushort InputReportLength,
    ushort OutputReportLength,
    IReadOnlySet<(ushort Page, byte ReportId)> InputValues,
    IReadOnlySet<(ushort Page, byte ReportId)> OutputValues);

internal static class HidDescriptorReader
{
    public static HidDescriptorSummary? Read(SafeFileHandle handle)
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
