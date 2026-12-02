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

        Assert.AreEqual(expected, KeychronProtocol.ParseConnection(reply));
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

        Assert.AreEqual(expected, KeychronProtocol.ParseBattery(reply));
    }

    [TestMethod]
    public void RejectsShortAndUnrelatedRepliesAndInvalidPercentages()
    {
        Assert.IsNull(KeychronProtocol.ParseConnection([0xB6, 0x03]));
        Assert.IsNull(KeychronProtocol.ParseBattery([0xB4, 0x06]));

        byte[] reply = new byte[64];
        reply[0] = 0xB4;
        reply[1] = 0x06;
        reply[20] = 101;
        Assert.IsNull(KeychronProtocol.ParseBattery(reply));
        Assert.IsNull(KeychronProtocol.ParseConnection(reply));
        reply[1] = 0x03;
        reply[20] = 30;
        Assert.IsNull(KeychronProtocol.ParseBattery(reply));
    }

    [TestMethod]
    [DataRow(0xB3)]
    [DataRow(0xB4)]
    [DataRow(0xB5)]
    [DataRow(0xB6)]
    public void DescriptorMustDeclareEveryReportInTheCorrectDirection(int missing)
    {
        var input = new HashSet<(ushort Page, byte ReportId)> { (0xFFC1, 0xB4), (0xFFC1, 0xB6) };
        var output = new HashSet<(ushort Page, byte ReportId)> { (0xFFC1, 0xB3), (0xFFC1, 0xB5) };
        var descriptor = new HidDescriptorSummary(0xFFC1, 1, 64, 64, input, output);

        Assert.IsTrue(KeychronProtocol.MatchesReceiver(0x3434, 0xD028, descriptor));
        Assert.IsFalse(KeychronProtocol.MatchesReceiver(0x3434, 0xD049, descriptor));
        Assert.IsFalse(KeychronProtocol.MatchesReceiver(0x3434, 0xD028, descriptor with { UsagePage = 0xFF60 }));
        (ushort Page, byte ReportId) report = (0xFFC1, (byte)missing);
        bool wasInput = input.Remove(report);
        if (wasInput)
        {
            output.Add(report);
        }
        else
        {
            output.Remove(report);
            input.Add(report);
        }

        Assert.IsFalse(KeychronProtocol.MatchesReceiver(0x3434, 0xD028, descriptor));
    }

    [TestMethod]
    public async Task SendsExactReportsAndSkipsForeignOrUnsolicitedReports()
    {
        using var stream = new TestStream(Report(0xB6, 0xE2), MouseReply(99), LiveReceiver(), Report(0xB6, 0xE2),
            MouseReply(86));
        KeychronReading result = await KeychronSource.ReadReportsAsync(stream, CancellationToken.None, () => true);

        Assert.AreEqual(new KeychronReading(86, true), result);
        Assert.HasCount(2, stream.Writes);
        CollectionAssert.AreEqual(Report(0xB5, 0x03), stream.Writes[0]);
        CollectionAssert.AreEqual(Report(0xB3, 0x06), stream.Writes[1]);
    }

    [TestMethod]
    public async Task NoLiveM6LinkSendsOnlyTheReceiverRequest()
    {
        using var stream = new TestStream(Report(0xB6, 0x03));
        KeychronReading result = await KeychronSource.ReadReportsAsync(stream, CancellationToken.None,
            () => throw new AssertFailedException("The gate is asked only on a live link."));

        Assert.AreEqual(new KeychronReading(null, false), result);
        Assert.HasCount(1, stream.Writes);
        CollectionAssert.AreEqual(Report(0xB5, 0x03), stream.Writes[0]);
    }

    [TestMethod]
    public async Task InvalidPercentageIsNotPublished()
    {
        using var stream = new TestStream(LiveReceiver(), MouseReply(101));
        KeychronReading result = await KeychronSource.ReadReportsAsync(stream, CancellationToken.None, () => true);

        Assert.AreEqual(new KeychronReading(null, true), result);
    }

    [TestMethod]
    public void NoPermissionClearsReadingWithoutCallingTransport()
    {
        var state = KnownMouse();
        BatteryPoller.ReadKeychronIfAllowed(state, null, Now, Interval, TimeSpan.Zero, manual: false, (_, _) =>
            throw new AssertFailedException("Transport must not be called without permission."));

        AssertCleared(state);
    }

    [TestMethod]
    public void PermissionWithdrawnBetweenRequestsClearsReadingAndPreventsSecondWrite()
    {
        using var permission = new CancellationTokenSource();
        using var stream = new TestStream(LiveReceiver()) { AfterRead = permission.Cancel };
        var state = KnownMouse();
        Poll(state, stream, TimeSpan.Zero, permission.Token);

        Assert.HasCount(1, stream.Writes);
        CollectionAssert.AreEqual(Report(0xB5, 0x03), stream.Writes[0]);
        AssertCleared(state);
    }

    [TestMethod]
    public async Task PermissionWithdrawnBeforeTransportSendsNothing()
    {
        using var stream = new TestStream(LiveReceiver());
        KeychronReading result = await KeychronSource.ReadReportsAsync(stream, new CancellationToken(canceled: true),
            () => true);

        Assert.AreEqual(default, result);
        Assert.IsEmpty(stream.Writes);
    }

    [TestMethod]
    public void IdleUserWithLiveLinkGetsOnlyTheReceiverCheck()
    {
        var state = new BatteryPoller.State { WasConnected = true };
        using var stream = new TestStream(LiveReceiver(), MouseReply(80));
        Poll(state, stream, Idle);

        Assert.HasCount(1, stream.Writes);
        CollectionAssert.AreEqual(Report(0xB5, 0x03), stream.Writes[0]);
        Assert.IsTrue(state.Connected);
        Assert.IsNull(state.LastHidAttempt);
        Assert.IsNull(state.Percent);
    }

    [TestMethod]
    public void NoLinkMeansNoMouseRequestEvenWhileTheUserIsActive()
    {
        var state = KnownMouse();
        state.WasConnected = true;
        using var stream = new TestStream(Report(0xB6, 0x03), MouseReply(80));
        Poll(state, stream, TimeSpan.Zero);

        Assert.HasCount(1, stream.Writes);
        Assert.IsFalse(state.Connected);
        Assert.IsFalse(state.WasConnected);
        Assert.AreEqual(85, state.Percent); // the last level stays, greyed out like a disconnected Bluetooth device
    }

    [TestMethod]
    public void LinkComingBackIsAReconnectAndReadsAtOnceEvenWhenIdle()
    {
        var state = KnownMouse();
        state.WasConnected = false;
        state.Connected = false;
        state.LastHidAttempt = Now.AddMinutes(-2); // inside the failure back-off, which a reconnect overrides
        state.LastHidSuccess = Now.AddMinutes(-10);
        using var stream = new TestStream(LiveReceiver(), MouseReply(70));
        Poll(state, stream, Idle);

        Assert.HasCount(2, stream.Writes);
        CollectionAssert.AreEqual(Report(0xB3, 0x06), stream.Writes[1]);
        Assert.IsTrue(state.Connected);
        Assert.AreEqual(70, state.Percent);
        Assert.AreEqual(Now, state.LastHidSuccess);
    }

    [TestMethod]
    public void FirstCheckAfterStartIsNotAReconnect()
    {
        var state = new BatteryPoller.State();
        using var stream = new TestStream(LiveReceiver(), MouseReply(70));
        Poll(state, stream, Idle);

        Assert.HasCount(1, stream.Writes);
        Assert.IsTrue(state.WasConnected);
    }

    [TestMethod]
    public void MouseRequestRespectsFailureBackoffOnAStableLink()
    {
        var state = new BatteryPoller.State { WasConnected = true, LastHidAttempt = Now.AddMinutes(-2) };
        using var stream = new TestStream(LiveReceiver(), MouseReply(70));
        Poll(state, stream, TimeSpan.Zero);

        Assert.HasCount(1, stream.Writes);
        Assert.AreEqual(Now.AddMinutes(-2), state.LastHidAttempt);
    }

    [TestMethod]
    public void FailedReceiverCheckKeepsTheLastKnownLink()
    {
        var state = KnownMouse();
        state.WasConnected = true;
        using var stream = new TestStream();
        Poll(state, stream, TimeSpan.Zero);

        Assert.HasCount(1, stream.Writes);
        Assert.IsTrue(state.Connected);
        Assert.IsTrue(state.WasConnected);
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

    private static readonly DateTimeOffset Now = new(2026, 12, 2, 12, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan Idle = TimeSpan.FromMinutes(10);

    private static void Poll(BatteryPoller.State state, TestStream stream, TimeSpan sinceInput) =>
        Poll(state, stream, sinceInput, CancellationToken.None);

    private static void Poll(BatteryPoller.State state, TestStream stream, TimeSpan sinceInput,
        CancellationToken permission) =>
        BatteryPoller.ReadKeychronIfAllowed(state, permission, Now, Interval, sinceInput, manual: false,
            (token, mayAskMouse) => KeychronSource.ReadReportsAsync(stream, token, mayAskMouse).GetAwaiter().GetResult());

    private static BatteryPoller.State KnownMouse() => new()
    {
        Connected = true,
        Percent = 85,
        Source = BatterySource.KeychronM6,
        ReadAt = Now.AddMinutes(-40),
        LastHidAttempt = Now.AddMinutes(-40),
        LastHidSuccess = Now.AddMinutes(-40),
    };

    private static void AssertCleared(BatteryPoller.State state)
    {
        Assert.IsFalse(state.Connected);
        Assert.IsNull(state.Percent);
        Assert.IsNull(state.Source);
        Assert.IsNull(state.ReadAt);
        Assert.IsNull(state.LastHidAttempt);
        Assert.IsNull(state.LastHidSuccess);
    }

    private static byte[] Report(byte id, byte command)
    {
        var report = new byte[64];
        report[0] = id;
        report[1] = command;
        return report;
    }

    private static byte[] LiveReceiver()
    {
        byte[] report = Report(0xB6, 0x03);
        byte[] slot = [0x34, 0x34, 0x49, 0xD0, 0x01];
        slot.CopyTo(report, 3);
        return report;
    }

    private static byte[] MouseReply(byte percent)
    {
        byte[] report = Report(0xB4, 0x06);
        report[20] = percent;
        return report;
    }

    private sealed class TestStream(params byte[][] replies) : MemoryStream
    {
        private readonly Queue<byte[]> _replies = new(replies);
        public List<byte[]> Writes { get; } = [];
        public Action? AfterRead { get; init; }

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Writes.Add(buffer.ToArray());
            return ValueTask.CompletedTask;
        }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!_replies.TryDequeue(out byte[]? reply))
            {
                return ValueTask.FromResult(0);
            }

            reply.AsMemory().CopyTo(buffer);
            AfterRead?.Invoke();
            return ValueTask.FromResult(reply.Length);
        }
    }
}
