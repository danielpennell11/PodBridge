namespace PodBridge;

/// <summary>
/// Decodes Apple's "proximity pairing" BLE advertisement (manufacturer data, company 0x004C,
/// message type 0x07). This is what AirPods broadcast when the case is opened and, to some
/// degree, while worn. Layout based on the community reverse-engineering (OpenPods,
/// AirPodsDesktop, furiousMAC). Anything we are unsure about is kept in the raw bytes so the
/// scan log can be used to verify it.
/// </summary>
internal sealed class ProximityMessage
{
    public required byte[] Raw { get; init; }          // full Apple manufacturer payload
    public required string PlainKey { get; init; }     // unencrypted part, hex (for change detection)
    public ushort ModelId { get; init; }
    public byte Status { get; init; }
    public byte Lid { get; init; }
    public int? Left { get; init; }
    public int? Right { get; init; }
    public int? Case { get; init; }
    public bool LeftCharging { get; init; }
    public bool RightCharging { get; init; }
    public bool CaseCharging { get; init; }

    /// <summary>Bit 1 = broadcasting bud in ear, bit 3 = other bud in ear.</summary>
    public int InEarCount => ((Status >> 1) & 1) + ((Status >> 3) & 1);

    /// <summary>Bit 2 appears to mean "buds in the case" (e.g. status 0x55). Verify in the scan log.</summary>
    public bool InCase => (Status & 0x04) != 0;

    public string ModelHex => ModelId.ToString("X4");

    public string ModelName => KnownName(ModelHex) ?? $"Unknown model {ModelHex}";

    public static string? KnownName(string? modelHex) =>
        modelHex != null && ushort.TryParse(modelHex, System.Globalization.NumberStyles.HexNumber, null, out var id)
        && Models.TryGetValue(id, out var n) ? n : null;

    // Model IDs as they appear in byte order in the advertisement (Apple's product ID byte-swapped:
    // 0x2027 → 0x2720). 2720 and 2420 are confirmed on real hardware; AirPods 4 and Max (USB-C)
    // come from community lists (LibrePods, The Apple Wiki).
    static readonly Dictionary<ushort, string> Models = new()
    {
        [0x0220] = "AirPods (1st gen)",
        [0x0F20] = "AirPods (2nd gen)",
        [0x1320] = "AirPods (3rd gen)",
        [0x1920] = "AirPods 4",
        [0x1B20] = "AirPods 4 (ANC)",
        [0x0E20] = "AirPods Pro",
        [0x1420] = "AirPods Pro 2",
        [0x2420] = "AirPods Pro 2 (USB-C)",
        [0x2720] = "AirPods Pro 3",
        [0x0A20] = "AirPods Max",
        [0x1F20] = "AirPods Max (USB-C)",
    };

    public static bool TryParse(byte[] data, out ProximityMessage msg)
    {
        msg = null!;
        // Apple manufacturer data is a list of [type][length][payload] records.
        for (int i = 0; i + 1 < data.Length;)
        {
            byte type = data[i];
            int len = data[i + 1];
            if (i + 2 + len > data.Length) break;
            if (type == 0x07 && len >= 7)
            {
                var p = new ReadOnlySpan<byte>(data, i + 2, len);
                msg = Decode(data, p);
                return true;
            }
            i += 2 + len;
        }
        return false;
    }

    static ProximityMessage Decode(byte[] raw, ReadOnlySpan<byte> p)
    {
        // p[0] prefix, p[1..2] model, p[3] status, p[4] bud batteries, p[5] charging+case, p[6] lid
        byte status = p[3];
        bool flip = (status & 0x20) == 0;
        int hi = p[4] >> 4, lo = p[4] & 0xF;
        int chg = p[5] >> 4;
        int plainLen = Math.Min(p.Length, 9);

        return new ProximityMessage
        {
            Raw = raw,
            PlainKey = Convert.ToHexString(p[..plainLen]),
            ModelId = (ushort)((p[1] << 8) | p[2]),
            Status = status,
            Lid = p.Length > 6 ? p[6] : (byte)0,
            Left = Pct(flip ? lo : hi),
            Right = Pct(flip ? hi : lo),
            Case = Pct(p[5] & 0xF),
            LeftCharging = flip ? (chg & 0b010) != 0 : (chg & 0b001) != 0,
            RightCharging = flip ? (chg & 0b001) != 0 : (chg & 0b010) != 0,
            CaseCharging = (chg & 0b100) != 0,
        };
    }

    static int? Pct(int nibble) => nibble <= 10 ? nibble * 10 : null;

    public string BatteryText()
    {
        static string One(string label, int? v, bool c) =>
            v is null ? $"{label} —" : $"{label} {v}%{(c ? " ⚡" : "")}";
        return $"{One("L", Left, LeftCharging)}   {One("R", Right, RightCharging)}   {One("Case", Case, CaseCharging)}";
    }
}

internal sealed class Sighting
{
    public required ulong Address { get; init; }
    public required short Rssi { get; init; }
    public required DateTime Time { get; init; }
    public required ProximityMessage Msg { get; init; }
}
