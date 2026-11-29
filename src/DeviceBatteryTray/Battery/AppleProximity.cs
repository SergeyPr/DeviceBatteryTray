namespace DeviceBatteryTray.Battery;

/// <summary>Battery state AirPods (and other Apple/Beats earbuds) broadcast in their BLE advertisements.</summary>
/// <param name="Model">Apple model id; equals the PID in the classic Bluetooth device id (e.g. 0x201B).</param>
/// <param name="Left">Left bud in percent (10 % steps), null when the bud does not report.</param>
/// <param name="Right">Right bud in percent, null when unknown.</param>
/// <param name="Case">Charging case in percent; only reported while a bud is in the open case.</param>
internal sealed record AppleBudsReading(
    ushort Model,
    int? Left,
    int? Right,
    int? Case,
    bool ChargingLeft,
    bool ChargingRight,
    bool ChargingCase)
{
    /// <summary>The value the tray icon shows: the emptier bud (the case does not count).</summary>
    public int? Lowest => (Left, Right) switch
    {
        (int l, int r) => Math.Min(l, r),
        (int l, null) => l,
        (null, int r) => r,
        _ => null,
    };
}

/// <summary>
/// Parses the unencrypted part of Apple's "proximity pairing" advertisement (manufacturer data of company
/// 0x004C, type 0x07). Apple does not document it; the layout below was confirmed with AirPods 4 (model 0x201B):
/// <code>
/// [0] 0x07 type  [1] length  [2] prefix  [3..4] model, little-endian  [5] status
/// [6] bud batteries, one nibble each      [7] high nibble: charging flags, low nibble: case battery
/// [8..] lid counter, colour, then an encrypted part that is never read
/// </code>
/// A nibble of 0..10 is 0..100 %, 15 means "not reported". Status bit 0x20 tells which nibble is the left bud.
/// </summary>
internal static class AppleProximity
{
    public const ushort AppleCompanyId = 0x004C;
    private const byte ProximityPairing = 0x07;
    private const int MinimumLength = 8;

    /// <summary>Returns null for anything that is not a well-formed proximity pairing payload.</summary>
    public static AppleBudsReading? Parse(ReadOnlySpan<byte> data)
    {
        // data[1] is the length of the rest of the payload (0x19 on AirPods).
        if (data.Length < MinimumLength || data[0] != ProximityPairing || data[1] < MinimumLength - 2)
        {
            return null;
        }

        ushort model = (ushort)(data[3] | (data[4] << 8));
        bool leftInLowNibble = (data[5] & 0x20) != 0;
        int high = data[6] >> 4;
        int low = data[6] & 0x0F;
        int charging = data[7] >> 4;

        return new AppleBudsReading(
            model,
            Left: Percent(leftInLowNibble ? low : high),
            Right: Percent(leftInLowNibble ? high : low),
            Case: Percent(data[7] & 0x0F),
            ChargingLeft: (charging & (leftInLowNibble ? 0b001 : 0b010)) != 0,
            ChargingRight: (charging & (leftInLowNibble ? 0b010 : 0b001)) != 0,
            ChargingCase: (charging & 0b100) != 0);
    }

    private static int? Percent(int nibble) => nibble <= 10 ? nibble * 10 : null;
}

/// <summary>One advertisement heard during a scan window.</summary>
internal readonly record struct HeardAdvertisement(ulong Address, short Rssi, DateTimeOffset At, AppleBudsReading Reading);

/// <summary>
/// Decides which heard advertisements belong to the user's own earbuds. Advertisement addresses are random,
/// so the match is: the model equals the connected device's PID, the signal is strong enough to be at this
/// desk, the sender was heard more than once, and among several candidates the strongest one wins.
/// </summary>
internal static class AppleBudsMatcher
{
    /// <summary>Weaker than this is treated as someone else's earbuds (seen at the desk: -76..-50 dBm).</summary>
    public const short MinRssi = -80;

    public const int MinHeard = 2;

    public static AppleBudsReading? Pick(IEnumerable<HeardAdvertisement> heard, ushort model)
    {
        IGrouping<ulong, HeardAdvertisement>? best = heard
            .Where(h => h.Reading.Model == model)
            .GroupBy(h => h.Address)
            .Where(g => g.Count() >= MinHeard && g.Max(h => h.Rssi) >= MinRssi)
            .OrderByDescending(g => g.Max(h => h.Rssi))
            .FirstOrDefault();
        if (best is null)
        {
            return null;
        }

        List<HeardAdvertisement> ordered = best.OrderBy(h => h.At).ToList();
        AppleBudsReading? buds = ordered.LastOrDefault(h => h.Reading.Lowest is not null).Reading;
        if (buds is null)
        {
            return null;
        }

        // The case level only appears while a bud sits in the open case; keep the latest one heard.
        AppleBudsReading? withCase = ordered.LastOrDefault(h => h.Reading.Case is not null).Reading;
        return withCase is null || buds.Case is not null
            ? buds
            : buds with { Case = withCase.Case, ChargingCase = withCase.ChargingCase };
    }
}
