namespace PodBridge;

/// <summary>Live state for one pair of AirPods.</summary>
internal sealed class DeviceState
{
    public DeviceState(DeviceProfile profile) => Profile = profile;

    public DeviceProfile Profile { get; }
    public string Name => Profile.DisplayName;

    public bool EndpointFound;
    public bool Connected;

    public ProximityMessage? Last;
    public DateTime LastTime = DateTime.MinValue;   // last broadcast we acted on
    public DateTime LastSeen = DateTime.MinValue;   // used to detect "case just opened"

    public DateTime SnoozeUntil = DateTime.MinValue;
    public int IgnoredOffers;   // offers that timed out in a row; each one backs off longer
    public readonly List<DateTime> OfferHits = new();

    public int? StableInEar, PendingInEar;
    public int PendingCount;
    public DateTime? InCaseSince;
    public bool LowAlerted;
    public bool MicChecked;

    /// <summary>PodBridge itself is disconnecting this pair, so losing it isn't news.</summary>
    public DateTime ExpectDisconnectUntil = DateTime.MinValue;
    /// <summary>When the pair dropped off this PC without PodBridge asking (another device may have taken it).</summary>
    public DateTime? LostAt;

    public void ExpectDisconnect() => ExpectDisconnectUntil = DateTime.Now + TimeSpan.FromSeconds(20);

    /// <summary>
    /// A pair that left this PC on its own and is still broadcasting nearby from someone's ears a moment
    /// later was taken by another device, almost always the iPhone it's paired with.
    /// </summary>
    public static bool LooksMovedAway(DateTime? lostAt, DateTime seen, int inEar, int? rssi, int minRssi) =>
        lostAt is DateTime lost && seen > lost && seen - lost < TimeSpan.FromSeconds(30)
        && inEar > 0 && (rssi ?? -999) >= minRssi;

    readonly List<(DateTime time, short rssi)> _rssi = new();

    public void AddRssi(DateTime time, short rssi)
    {
        _rssi.Add((time, rssi));
        _rssi.RemoveAll(x => time - x.time > TimeSpan.FromSeconds(5));
    }

    /// <summary>Median of the last few seconds of signal readings: one odd packet can't trigger anything.</summary>
    public int? SmoothedRssi
    {
        get
        {
            if (_rssi.Count == 0) return null;
            var sorted = _rssi.Select(x => (int)x.rssi).OrderBy(x => x).ToList();
            return sorted[sorted.Count / 2];
        }
    }

    public bool SeenWithin(TimeSpan t) => DateTime.Now - LastTime < t;

    public string Battery(TimeSpan maxAge) => Last != null && SeenWithin(maxAge) ? Last.BatteryText() : "";

    public void ResetEar()
    {
        StableInEar = null;
        PendingInEar = null;
        PendingCount = 0;
        InCaseSince = null;
    }
}
