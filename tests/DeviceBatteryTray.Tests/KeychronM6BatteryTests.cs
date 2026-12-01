using DeviceBatteryTray.Battery;
using DeviceBatteryTray.Services;

namespace DeviceBatteryTray.Tests;

[TestClass]
public sealed class KeychronM6BatteryTests
{
    [TestMethod]
    [DataRow(3, 0xD049, 1, true)]
    [DataRow(13, 0xD049, 1, true)]
    [DataRow(3, 0xD049, 0, false)]
    [DataRow(3, 0xD048, 1, false)]
    public void ReceiverMustReportAnActiveM6Link(int slot, int productId, int connection, bool expected)
    {
        byte[] reply = new byte[64];
        reply[0] = 0xB6;
        reply[1] = 0x03;
        reply[slot] = 0x34;
        reply[slot + 1] = 0x34;
        reply[slot + 2] = (byte)productId;
        reply[slot + 3] = (byte)(productId >> 8);
        reply[slot + 4] = (byte)connection;

        Assert.AreEqual(expected, KeychronM6BatteryEndpoint.ParseConnection(reply));
    }

    [TestMethod]
    [DataRow(0, 0)]
    [DataRow(100, 100)]
    [DataRow(0xD5, 85)]
    public void ExtractsBatteryPercentage(int rawLevel, int expected)
    {
        byte[] reply = new byte[64];
        reply[0] = 0xB4;
        reply[1] = 0x06;
        reply[20] = (byte)rawLevel;

        Assert.AreEqual(expected, KeychronM6BatteryEndpoint.ParseBattery(reply));
    }

    [TestMethod]
    public void RejectsShortAndUnrelatedRepliesAndInvalidPercentages()
    {
        Assert.IsNull(KeychronM6BatteryEndpoint.ParseConnection([0xB6, 0x03]));
        Assert.IsNull(KeychronM6BatteryEndpoint.ParseBattery([0xB4, 0x06]));

        byte[] reply = new byte[64];
        reply[0] = 0xB4;
        reply[1] = 0x06;
        reply[20] = 101;
        Assert.IsNull(KeychronM6BatteryEndpoint.ParseBattery(reply));
        Assert.IsNull(KeychronM6BatteryEndpoint.ParseConnection(reply));
        reply[1] = 0x03;
        reply[20] = 30;
        Assert.IsNull(KeychronM6BatteryEndpoint.ParseBattery(reply));
    }

    [TestMethod]
    public void PermissionIsOffByDefaultAndIndependentOfSwitchPro()
    {
        Assert.IsFalse(new AppSettings().KeychronM6Requests);

        string dir = Path.Combine(Path.GetTempPath(), "DeviceBatteryTray.Tests", Guid.NewGuid().ToString("N"));
        var store = new SettingsStore(Path.Combine(dir, "settings.json"));
        Directory.CreateDirectory(dir);
        File.WriteAllText(store.FilePath, "{\"SwitchProRequests\":true}");
        Assert.IsTrue(store.Load().SwitchProRequests);
        Assert.IsFalse(store.Load().KeychronM6Requests);

        store.Save(new AppSettings { KeychronM6Requests = true });
        AppSettings settings = store.Load();
        Assert.IsTrue(settings.KeychronM6Requests);
        Assert.IsFalse(settings.SwitchProRequests);
    }
}
