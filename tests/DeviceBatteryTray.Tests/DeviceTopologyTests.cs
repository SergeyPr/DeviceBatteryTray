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
        (string Id, bool? Connected, byte? Battery)[] nodes =
        [
            (@"BTHLE\DEV_01", false, 100),
            (@"BTHENUM\DEV_02", true, null),
            (@"BTHENUM\{hands-free-service}", null, 86),
            (@"BTHLE\DEV_03", false, 100),
        ];
        if (reverse)
        {
            Array.Reverse(nodes);
        }

        var state = new DeviceTopology.BluetoothState();
        foreach (var node in nodes)
        {
            state.Observe(node.Id, node.Connected, node.Battery);
        }

        Assert.IsTrue(state.HasRoot);
        Assert.IsTrue(state.Connected);
        Assert.AreEqual(86, state.Percent);
    }

    [TestMethod]
    public void ConnectedLeServiceWinsOverCachedClassicAudio()
    {
        var state = new DeviceTopology.BluetoothState();
        state.Observe(@"BTHLE\DEV_01", true, null);
        state.Observe(@"BTHLEDEVICE\{battery-service}", null, 0);
        state.Observe(@"BTHENUM\DEV_02", false, null);
        state.Observe(@"BTHENUM\{hands-free-service}", null, 70);

        Assert.IsTrue(state.Connected);
        Assert.AreEqual(0, state.Percent);
    }

    [TestMethod]
    public void DisconnectedLeRootDoesNotMaskAnotherConnectedLeRoot()
    {
        var state = new DeviceTopology.BluetoothState();
        state.Observe(@"BTHLE\DEV_01", true, 86);
        state.Observe(@"BTHLE\DEV_02", false, 100);

        Assert.IsTrue(state.Connected);
        Assert.AreEqual(86, state.Percent);
    }

    [TestMethod]
    public void DisconnectedHeadphonesKeepTheirCachedBattery()
    {
        var state = new DeviceTopology.BluetoothState();
        state.Observe(@"BTHENUM\DEV_01", false, null);
        state.Observe(@"BTHENUM\{hands-free-service}", null, 70);

        Assert.IsFalse(state.Connected);
        Assert.AreEqual(70, state.Percent);
    }
}
