using DeviceBatteryTray.Battery;

namespace DeviceBatteryTray.Tests;

[TestClass]
public sealed class AppleProximityTests
{
    // Plain (unencrypted) parts recorded from AirPods 4 (model 0x201B); they contain no address.
    private const string BudsOutCaseClosed = "0719011B202B998F100005";
    private const string LeftBudInOpenCase = "0719011B202D9996310005";

    private static AppleBudsReading? Parse(string hex) => AppleProximity.Parse(Convert.FromHexString(hex));

    [TestMethod]
    public void ReadsBothBudsWhileTheCaseIsClosed()
    {
        AppleBudsReading? r = Parse(BudsOutCaseClosed);
        Assert.IsNotNull(r);
        Assert.AreEqual((ushort)0x201B, r.Model);
        Assert.AreEqual(90, r.Left);
        Assert.AreEqual(90, r.Right);
        Assert.IsNull(r.Case, "the case only reports while a bud is in the open case");
        Assert.IsFalse(r.ChargingLeft || r.ChargingRight || r.ChargingCase);
        Assert.AreEqual(90, r.Lowest);
    }

    [TestMethod]
    public void ReadsTheCaseAndTheChargingBud()
    {
        AppleBudsReading? r = Parse(LeftBudInOpenCase);
        Assert.IsNotNull(r);
        Assert.AreEqual(60, r.Case);
        Assert.IsTrue(r.ChargingLeft, "the left bud was put into the case");
        Assert.IsFalse(r.ChargingRight);
    }

    [TestMethod]
    public void StatusBitSwapsLeftAndRight()
    {
        AppleBudsReading? normal = Parse("0719011B202B958F100005"); // bit 0x20 set: left in the low nibble
        AppleBudsReading? swapped = Parse("0719011B200B958F100005");
        Assert.AreEqual((50, 90), (normal!.Left, normal.Right));
        Assert.AreEqual((90, 50), (swapped!.Left, swapped.Right));
        Assert.AreEqual(50, normal.Lowest);
    }

    [TestMethod]
    public void UnknownBudIsIgnoredForTheIconValue()
    {
        AppleBudsReading? r = Parse("0719011B202BF78F100005");
        Assert.AreEqual(70, r!.Left);
        Assert.IsNull(r.Right);
        Assert.AreEqual(70, r.Lowest);
    }

    [TestMethod]
    [DataRow("")]
    [DataRow("07190110")]                       // too short
    [DataRow("1005011B202B998F100005")]         // another Apple advertisement type
    [DataRow("0703011B202B998F100005")]         // declared length too small
    public void RejectsOtherPayloads(string hex) => Assert.IsNull(Parse(hex));

    private static readonly DateTimeOffset T0 = new(2026, 11, 29, 12, 0, 0, TimeSpan.Zero);

    private static HeardAdvertisement Heard(ulong address, short rssi, int second, string hex) =>
        new(address, rssi, T0.AddSeconds(second), Parse(hex)!);

    [TestMethod]
    public void PicksTheStrongestSenderOfTheConnectedModel()
    {
        AppleBudsReading? picked = AppleBudsMatcher.Pick(
        [
            Heard(1, -78, 0, "0719011B202B558F100005"), Heard(1, -79, 1, "0719011B202B558F100005"), // farther away
            Heard(2, -55, 0, BudsOutCaseClosed), Heard(2, -57, 1, BudsOutCaseClosed),
            Heard(3, -40, 0, "07190114202B118F100005"), Heard(3, -40, 1, "07190114202B118F100005"), // other model
        ], 0x201B);

        Assert.AreEqual(90, picked?.Lowest);
    }

    [TestMethod]
    public void IgnoresWeakAndOneOffSenders()
    {
        Assert.IsNull(AppleBudsMatcher.Pick([Heard(1, -50, 0, BudsOutCaseClosed)], 0x201B), "heard once");
        Assert.IsNull(AppleBudsMatcher.Pick(
            [Heard(1, -85, 0, BudsOutCaseClosed), Heard(1, -90, 1, BudsOutCaseClosed)], 0x201B), "too weak");
        Assert.IsNull(AppleBudsMatcher.Pick([], 0x201B));
    }

    [TestMethod]
    public void KeepsTheCaseLevelHeardEarlierInTheWindow()
    {
        AppleBudsReading? picked = AppleBudsMatcher.Pick(
            [Heard(1, -50, 0, LeftBudInOpenCase), Heard(1, -50, 5, BudsOutCaseClosed)], 0x201B);

        Assert.AreEqual(60, picked?.Case);
        Assert.IsFalse(picked!.ChargingLeft, "bud values come from the latest advertisement");
    }
}
