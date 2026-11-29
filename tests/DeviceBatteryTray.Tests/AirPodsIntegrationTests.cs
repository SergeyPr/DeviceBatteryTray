using DeviceBatteryTray.Battery;
using DeviceBatteryTray.Ui;

namespace DeviceBatteryTray.Tests;

[TestClass]
public sealed class AppleModelTests
{
    [TestMethod]
    [DataRow(@"BTHENUM\{0000110B-0000-1000-8000-00805F9B34FB}_VID&0001004C_PID&201B\7&2A&0&001122AABBCC_C00000000", 0x201B)]
    [DataRow(@"bthenum\{0000110e-0000-1000-8000-00805f9b34fb}_vid&0001004c_pid&2014\x", 0x2014)]
    public void ReadsTheModelFromAppleServiceNodes(string id, int model) =>
        Assert.AreEqual((ushort)model, DeviceTopology.AppleModelFromInstanceId(id));

    [TestMethod]
    [DataRow(@"BTHENUM\DEV_001122AABBCC\7&1A2B3C4D&0&BLUETOOTHDEVICE_001122AABBCC")]
    [DataRow(@"BTHENUM\{0000110B-0000-1000-8000-00805F9B34FB}_VID&0001009E_PID&4013\x")] // another vendor
    [DataRow(@"HID\VID_004C&PID_201B\x")]
    [DataRow(@"BTHENUM\{0000110B}_VID&0001004C_PID&20")]
    public void IgnoresOtherDevices(string id) => Assert.IsNull(DeviceTopology.AppleModelFromInstanceId(id));
}

[TestClass]
public sealed class AdvertisementPolicyTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 29, 12, 0, 0, TimeSpan.Zero);

    [TestMethod]
    public void ListensOnlyWhileConnected()
    {
        Assert.IsFalse(PollPolicy.ShouldScanAdvertisements(Now, connected: false, justReconnected: true, null, manual: true));
        Assert.IsTrue(PollPolicy.ShouldScanAdvertisements(Now, connected: true, justReconnected: false, null, manual: false));
    }

    [TestMethod]
    public void FollowsItsOwnInterval()
    {
        DateTimeOffset recent = Now.AddSeconds(-30);
        DateTimeOffset older = Now.AddMinutes(-2);
        DateTimeOffset due = Now - PollPolicy.AdvertisementInterval;
        Assert.IsFalse(PollPolicy.ShouldScanAdvertisements(Now, true, false, older, manual: false));
        Assert.IsTrue(PollPolicy.ShouldScanAdvertisements(Now, true, false, due, manual: false));
        Assert.IsTrue(PollPolicy.ShouldScanAdvertisements(Now, true, false, older, manual: true));
        Assert.IsFalse(PollPolicy.ShouldScanAdvertisements(Now, true, false, recent, manual: true), "manual keeps a gap");
        Assert.IsTrue(PollPolicy.ShouldScanAdvertisements(Now, true, true, recent, manual: false), "reconnect");
    }
}

[TestClass]
public sealed class BudsTooltipTests
{
    [TestMethod]
    public void ShowsBudsCaseAndSource()
    {
        var read = new DateTimeOffset(2026, 11, 29, 14, 7, 0, TimeSpan.Zero);
        var buds = new BudsDetail(90, 80, 60, true, false, false, read.AddMinutes(-2));
        var view = new DeviceView("a", "AirPods", 80, BatterySource.AppleBle, read, true, DeviceKind.Headphones, buds);
        string tip = TrayIconManager.Tooltip(view);
        StringAssert.Contains(tip, $"{Strings.BudLeft} 90%, {Strings.BudRight} 80%, {Strings.BudCase} 60% (14:05)");
        Assert.IsFalse(tip.Contains('⚡'), "no charging symbol in the tooltip");
        StringAssert.Contains(tip, "Bluetooth LE, 14:07");
        Assert.IsTrue(tip.Length <= 127, tip);
    }

    [TestMethod]
    public void LeavesOutAnUnknownCase()
    {
        string line = TrayIconManager.BudsLine(new BudsDetail(70, null, null, false, false, false, null), null);
        Assert.AreEqual($"{Strings.BudLeft} 70%, {Strings.BudRight} ?", line);
    }
}
