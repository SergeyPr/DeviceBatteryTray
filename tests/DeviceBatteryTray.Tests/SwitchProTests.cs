using DeviceBatteryTray.Battery;
using DeviceBatteryTray.Services;
using DeviceBatteryTray.Ui;

namespace DeviceBatteryTray.Tests;

[TestClass]
public sealed class SwitchProProtocolTests
{
    /// <summary>
    /// Start of a real reply from an 8BitDo Ultimate 2C Bluetooth (byte 2 replaced per test). Everything after
    /// byte 17 (the controller's Bluetooth address and colours) is left as zeros: the parser never reads it.
    /// </summary>
    private static byte[] Reply(byte battery, byte ack = 0x82, byte subcommand = 0x02, byte type = 0x03,
        int length = 362)
    {
        // 21 = reply, FC = timer, 60 = battery, buttons, sticks, 00 = rumble, 82 = ACK, 02 = subcommand,
        // 03 48 = firmware, 03 = Pro Controller.
        byte[] start = Convert.FromHexString("21FC60000000E62778ABD776008202034803");
        var reply = new byte[length];
        start.AsSpan(0, Math.Min(start.Length, length)).CopyTo(reply);
        if (length > 2)
        {
            reply[2] = battery;
        }

        if (length > 17)
        {
            reply[13] = ack;
            reply[14] = subcommand;
            reply[17] = type;
        }

        return reply;
    }

    [TestMethod]
    public void RequestIsExactlyTheDeviceInfoSubcommandWithoutVibration()
    {
        byte[] request = SwitchProProtocol.DeviceInfoRequest(0x13);
        Assert.AreEqual(49, request.Length);
        CollectionAssert.AreEqual(
            Convert.FromHexString("0103" + "0001404000014040" + "02"),
            request[..11], "report 01, counter (low 4 bits), neutral rumble, subcommand 02");
        Assert.IsTrue(request[11..].All(b => b == 0), "no arguments");
    }

    [TestMethod]
    [DataRow((byte)0x60, 6, false, 75)] // measured: on battery
    [DataRow((byte)0x70, 6, true, 75)]  // measured: on a wall charger
    [DataRow((byte)0x90, 8, true, 100)] // measured: charged on the charger
    [DataRow((byte)0x80, 8, false, 100)]
    [DataRow((byte)0x40, 4, false, 50)]
    [DataRow((byte)0x20, 2, false, 15)]
    [DataRow((byte)0x00, 0, false, 5)]
    public void ParsesBatteryNibble(byte battery, int level, bool charging, int percent)
    {
        SwitchProReading? reading = SwitchProProtocol.ParseDeviceInfoReply(Reply(battery));
        Assert.IsNotNull(reading);
        Assert.AreEqual(level, reading.Value.Level);
        Assert.AreEqual(charging, reading.Value.Charging);
        Assert.AreEqual(percent, reading.Value.Percent);
    }

    [TestMethod]
    public void RejectsAnythingButTheDeviceInfoReplyOfAProController()
    {
        Assert.IsNull(SwitchProProtocol.ParseDeviceInfoReply(Reply(0x60, ack: 0x80)), "other ACK");
        Assert.IsNull(SwitchProProtocol.ParseDeviceInfoReply(Reply(0x60, subcommand: 0x03)), "other subcommand");
        Assert.IsNull(SwitchProProtocol.ParseDeviceInfoReply(Reply(0x60, type: 0x01)), "Joy-Con (L)");
        Assert.IsNull(SwitchProProtocol.ParseDeviceInfoReply(Reply(0xA0)), "level above full");
        Assert.IsNull(SwitchProProtocol.ParseDeviceInfoReply(Reply(0x60, length: 17)), "too short");

        byte[] simple = Reply(0x60);
        simple[0] = 0x3F;
        Assert.IsNull(SwitchProProtocol.ParseDeviceInfoReply(simple), "simple input report");
    }

    private const string BluetoothHid = @"\\?\hid#{00001124-0000-1000-8000-00805f9b34fb}_";
    private const string HidInterface = "#{4d1e55b2-f16f-11cf-88cb-001111000030}";

    [TestMethod]
    public void AcceptsOnlyBluetoothProControllerPaths()
    {
        static bool Candidate(string path) => SwitchProProtocol.IsCandidatePath(path + HidInterface);

        Assert.IsTrue(Candidate(BluetoothHid + "vid&0002057e_pid&2009#8&27d8653&0&0000"));
        Assert.IsFalse(Candidate(@"\\?\hid#vid_057e&pid_2009&mi_00#8&1&0&0000"), "USB");
        Assert.IsFalse(Candidate(BluetoothHid + "vid&0002057e_pid&2006#8&1&0&0000"), "Joy-Con (L)");
        Assert.IsFalse(Candidate(BluetoothHid + "vid&000205ac_pid&024f#8&1&0&0000"), "keyboard");
    }

    /// <summary>The descriptor of the tested 8BitDo Ultimate 2C Bluetooth, as Windows reports it.</summary>
    private static HidDescriptorSummary ProController(ushort usage = 0x0005, ushort outputLength = 49,
        (ushort, byte)[]? inputs = null) =>
        new(0x0001, usage, 362, outputLength,
            (inputs ?? [(0xFF01, 0x21), (0xFF01, 0x30), (0xFF01, 0x31), (0xFF01, 0x32), (0xFF01, 0x33),
                (0x0001, 0x3F)]).ToHashSet(),
            new HashSet<(ushort, byte)> { (0xFF01, 0x01), (0xFF01, 0x10), (0xFF01, 0x11), (0xFF01, 0x12) });

    [TestMethod]
    public void DescriptorMustBeAProControllers()
    {
        Assert.IsTrue(SwitchProProtocol.MatchesDescriptor(ProController()));
        Assert.IsFalse(SwitchProProtocol.MatchesDescriptor(ProController(usage: 0x0004)), "joystick, not gamepad");
        Assert.IsFalse(SwitchProProtocol.MatchesDescriptor(ProController(outputLength: 64)), "other output length");
        Assert.IsFalse(SwitchProProtocol.MatchesDescriptor(ProController(inputs: [(0x0001, 0x3F)])),
            "no vendor reports");
    }
}

[TestClass]
public sealed class SwitchProPermissionTests
{
    [TestMethod]
    public void PermissionIsOffByDefaultAndPersists()
    {
        Assert.IsFalse(new AppSettings().SwitchProRequests);

        string dir = Path.Combine(Path.GetTempPath(), "DeviceBatteryTray.Tests", Guid.NewGuid().ToString("N"));
        var store = new SettingsStore(Path.Combine(dir, "settings.json"));
        store.Save(new AppSettings { SwitchProRequests = true });
        Assert.IsTrue(store.Load().SwitchProRequests);
    }

    [TestMethod]
    public void TooltipAsksForPermissionAndShowsCharging()
    {
        var waiting = new DeviceView("k", "Pro Controller", null, null, null, true, DeviceKind.Gamepad,
            RequestPermission: BatteryRequestPermission.SwitchPro, AwaitingPermission: true);
        StringAssert.StartsWith(TrayIconManager.Tooltip(waiting), "Pro Controller: " + Strings.NeedsPermission);
        StringAssert.Contains(TrayIconManager.Tooltip(waiting), Strings.PermissionHint);

        var charging = new DeviceView("k", "Pro Controller", 75, BatterySource.SwitchPro, DateTimeOffset.Now, true,
            DeviceKind.Gamepad, Charging: true, RequestPermission: BatteryRequestPermission.SwitchPro);
        StringAssert.StartsWith(TrayIconManager.Tooltip(charging), $"Pro Controller: 75%, {Strings.Charging}");
        StringAssert.Contains(TrayIconManager.Tooltip(charging), Strings.SourceSwitchPro);
    }
}
