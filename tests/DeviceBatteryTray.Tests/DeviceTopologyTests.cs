using DeviceBatteryTray.Battery;

namespace DeviceBatteryTray.Tests;

[TestClass]
public sealed class DeviceTopologyTests
{
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void ConnectedClassicAudioWinsOverCachedLeValues(bool reverse)
    {
        (uint Node, string Id, bool Connected)[] roots =
        [
            (1, @"BTHLE\DEV_01", false),
            (2, @"BTHENUM\DEV_02", true),
            (3, @"BTHLE\DEV_03", false),
        ];
        if (reverse)
        {
            Array.Reverse(roots);
        }

        var state = new DeviceTopology.BluetoothState();
        foreach (var root in roots)
        {
            state.AddRoot(root.Node, root.Id, root.Connected);
        }
        state.AddBattery(@"BTHLE\DEV_01", 1, 100);
        state.AddBattery(@"BTHENUM\{hands-free-service}", null, 86);
        state.AddBattery(@"BTHLE\DEV_03", 3, 100);

        Assert.IsTrue(state.HasRoot);
        Assert.IsTrue(state.Connected);
        Assert.AreEqual(86, state.Percent);
    }

    [TestMethod]
    public void ConnectedLeServiceWinsOverCachedClassicAudio()
    {
        var state = new DeviceTopology.BluetoothState();
        state.AddRoot(1, @"BTHLE\DEV_01", true);
        state.AddRoot(2, @"BTHENUM\DEV_02", false);
        state.AddBattery(@"BTHLEDEVICE\{battery-service}", 1, 0);
        state.AddBattery(@"BTHENUM\{hands-free-service}", 2, 70);

        Assert.IsTrue(state.Connected);
        Assert.AreEqual(0, state.Percent);
    }

    [TestMethod]
    public void BatteryOnDisconnectedLeChildDoesNotMaskConnectedLeChild()
    {
        var state = new DeviceTopology.BluetoothState();
        state.AddRoot(1, @"BTHLE\DEV_01", true);
        state.AddRoot(2, @"BTHLE\DEV_02", false);
        state.AddBattery(@"BTHLEDEVICE\{active-child}", 1, 86);
        state.AddBattery(@"BTHLEDEVICE\{stale-child}", 2, 100);

        Assert.IsTrue(state.Connected);
        Assert.AreEqual(86, state.Percent);
    }

    [TestMethod]
    public void AnUnownedChildCannotSupplyTheLevelWhenItsTransportHasTwoRoots()
    {
        var state = new DeviceTopology.BluetoothState();
        state.AddRoot(1, @"BTHLE\DEV_01", true);
        state.AddRoot(2, @"BTHLE\DEV_02", false);
        state.AddBattery(@"BTHLEDEVICE\{unowned-child}", null, 100);

        Assert.IsTrue(state.Connected);
        Assert.IsNull(state.Percent);
    }

    [TestMethod]
    public void DisconnectedHeadphonesKeepTheirCachedBattery()
    {
        var state = new DeviceTopology.BluetoothState();
        state.AddRoot(1, @"BTHENUM\DEV_01", false);
        state.AddBattery(@"BTHENUM\{hands-free-service}", 1, 70);

        Assert.IsFalse(state.Connected);
        Assert.AreEqual(70, state.Percent);
    }
}
