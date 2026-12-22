using Xunit;

namespace PodBridge.Tests;

public class BatteryHistoryTests
{
    static readonly DateTime T0 = new(2026, 12, 1, 9, 0, 0);

    static BatterySample At(double minutes, int? l, int? r, int? c = null, bool lc = false, bool rc = false) =>
        new(T0.AddMinutes(minutes), l, r, c, lc, rc, false);

    [Fact]
    public void Stores_changes_and_a_heartbeat_but_not_repeats()
    {
        var h = new BatteryHistory();
        Assert.True(h.Add(At(0, 100, 100)));
        Assert.False(h.Add(At(1, 100, 100)));      // same levels, too soon
        Assert.True(h.Add(At(2, 90, 100)));        // a level changed
        Assert.True(h.Add(At(13, 90, 100)));       // same levels, but 10+ minutes on
        Assert.False(h.Add(At(12, 80, 80)));       // out of order
        Assert.False(h.Add(At(20, null, null)));   // nothing reported
        Assert.Equal(3, h.Samples.Count);
    }

    [Fact]
    public void Lines_round_trip()
    {
        var s = At(5, 70, null, 40, lc: true);
        var back = BatterySample.Parse(s.ToLine());
        Assert.NotNull(back);
        Assert.Equal(s.Time, back!.Time);
        Assert.True(s.SameLevels(back));
        Assert.Null(BatterySample.Parse("garbage"));
    }

    [Fact]
    public void Drain_rate_ignores_charging_and_gaps()
    {
        var samples = new List<BatterySample>();
        for (int m = 0; m <= 240; m += 10)   // 4 hours: left 100 → 60 (10%/h), right 100 → 40 (15%/h)
            samples.Add(At(m, 100 - m / 60 * 10, 100 - m / 60 * 15));
        samples.Add(At(300, 100, 100, lc: true, rc: true));      // after a gap, charging: ignored
        Assert.Equal(10, BatteryHistory.DrainPerHour(samples, left: true)!.Value, 1);
        Assert.Equal(15, BatteryHistory.DrainPerHour(samples, left: false)!.Value, 1);
        var text = BatteryHistory.Summary(samples)!;
        Assert.Contains("left AirPod lasts about 10 h", text);
        Assert.Contains("right one drains 50% faster", text);
    }

    [Fact]
    public void No_estimate_without_enough_listening() =>
        Assert.Null(BatteryHistory.Summary(new[] { At(0, 100, 100), At(30, 90, 90) }));
}

public class MovedAwayTests
{
    static readonly DateTime Lost = new(2026, 12, 1, 9, 0, 0);

    [Fact]
    public void Still_in_ears_nearby_soon_after_dropping_means_moved() =>
        Assert.True(DeviceState.LooksMovedAway(Lost, Lost.AddSeconds(4), inEar: 2, rssi: -60, minRssi: -80));

    [Theory]
    [InlineData(4, 0, -60)]     // out of your ears (in the case): you put them away
    [InlineData(4, 2, -95)]     // weak signal: you walked off with them
    [InlineData(45, 2, -60)]    // too long after
    [InlineData(-1, 2, -60)]    // a broadcast from before it dropped
    public void Otherwise_not(int afterSeconds, int inEar, int rssi) =>
        Assert.False(DeviceState.LooksMovedAway(Lost, Lost.AddSeconds(afterSeconds), inEar, rssi, minRssi: -80));

    [Fact]
    public void Not_without_an_unexpected_drop() =>
        Assert.False(DeviceState.LooksMovedAway(null, Lost, 2, -60, -80));
}

public class TrayBatteryTests
{
    static ProximityMessage Msg(int? l, int? r, bool lc = false, bool rc = false) =>
        new() { Raw = Array.Empty<byte>(), PlainKey = "", Left = l, Right = r, LeftCharging = lc, RightCharging = rc };

    [Fact]
    public void Shows_the_lower_bud() => Assert.Equal((60, false), TrayBattery.Level(Msg(80, 60)));

    [Fact]
    public void Prefers_the_bud_in_use_over_one_charging() => Assert.Equal((80, false), TrayBattery.Level(Msg(80, 30, rc: true)));

    [Fact]
    public void Charging_when_both_charge() => Assert.Equal((30, true), TrayBattery.Level(Msg(50, 30, true, true)));

    [Fact]
    public void Nothing_without_levels() => Assert.Null(TrayBattery.Level(Msg(null, null)));
}

public class NewSettingsTests
{
    [Fact]
    public void Older_settings_files_get_the_new_defaults()
    {
        var s = System.Text.Json.JsonSerializer.Deserialize<AppSettings>("{\"Hotkey\": true}")!;
        Assert.True(s.MovedAwayCard);
        Assert.True(s.TrayBattery);
        Assert.Equal("Ring", s.TrayBatteryLook);
        Assert.Null(s.NotifiedUpdate);
    }

    [Fact]
    public void Keeps_0_12_settings_and_ignores_unknown_styles()
    {
        var off = System.Text.Json.JsonSerializer.Deserialize<AppSettings>("{\"TrayBattery\": false}")!;
        Assert.False(off.TrayBattery);
        Assert.Equal("Ring", new AppSettings { TrayBatteryStyle = "Sparkles" }.TrayBatteryLook);
        Assert.Equal("Number", new AppSettings { TrayBatteryStyle = "Number" }.TrayBatteryLook);
    }
}

public class AppAudioTests
{
    [Theory]
    [InlineData("SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify", "spotify")]
    [InlineData("Spotify.exe", "spotify")]
    [InlineData("Chrome", "chrome")]
    [InlineData("Claude_pzs8sxrjxfjjc!Claude", "claude")]
    [InlineData(@"C:\Program Files\VideoLAN\VLC\vlc.exe", "vlc")]
    public void Maps_media_app_ids_to_process_names(string appId, string key) =>
        Assert.Equal(key, PodBridge.AppAudio.KeyFor(appId));

    [Fact]
    public async Task Unknown_when_the_app_is_not_running() =>
        Assert.Equal(PodBridge.AppAudio.Result.Unknown,
            await PodBridge.AppAudio.ListenAsync("NoSuchApp_zz!NoSuchPlayer", TimeSpan.Zero));
}

public class AppAudioInteropTests
{
    // Regression: AppAudio once declared its own [ComImport] MMDeviceEnumerator class. Whichever of
    // the two was used second threw InvalidCastException, so the sound check always said "can't tell"
    // (BluetoothAudio runs first in the app) and Spotify Connect still pulled AirPods over.
    [Fact]
    public void Sound_meters_and_bluetooth_audio_work_together()
    {
        Assert.NotNull(PodBridge.AppAudio.Streams(null));
        PodBridge.BluetoothAudio.List(null);
        Assert.NotNull(PodBridge.AppAudio.Streams(null));
    }
}

public class PresenceTests
{
    static readonly TimeSpan Two = TimeSpan.FromMinutes(2);

    [Fact] public void At_the_pc_when_used_recently() => Assert.True(PodBridge.Presence.IsAtPc(TimeSpan.FromSeconds(30), false, Two));
    [Fact] public void Away_after_two_minutes_idle() => Assert.False(PodBridge.Presence.IsAtPc(TimeSpan.FromMinutes(3), false, Two));
    [Fact] public void Away_when_locked_even_if_just_used() => Assert.False(PodBridge.Presence.IsAtPc(TimeSpan.Zero, true, Two));
    [Fact] public void Assume_present_when_idle_time_is_unknown() => Assert.True(PodBridge.Presence.IsAtPc(null, false, Two));
    [Fact] public void Idle_time_is_readable() => Assert.NotNull(PodBridge.Presence.Idle);
}

/// <summary>Drawing on see-through windows: Windows' own text drawing leaves holes in the transparency.</summary>
public class GlassCanvasTests
{
    static Bitmap DrawText(Color back, Color text)
    {
        var bmp = new Bitmap(200, 40, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        GlassCanvas.DrawOn(bmp, g =>
        {
            g.Clear(back);
            Draw.Text(g, "AirPods", Theme.Title(14f), new Rectangle(0, 0, 200, 40), text);
        });
        return bmp;
    }

    [Theory]
    [InlineData(29, 29, 31)]    // light mode text
    [InlineData(245, 245, 247)] // dark mode text
    [InlineData(255, 59, 48)]   // warning
    public void Text_is_solid_and_the_right_colour(int r, int g, int b)
    {
        using var bmp = DrawText(Color.Transparent, Color.FromArgb(r, g, b));
        var solid = Pixels(bmp).Where(p => p.A == 255).ToList();
        Assert.NotEmpty(solid);
        Assert.All(solid, p => Assert.True(Math.Abs(p.R - r) <= 1 && Math.Abs(p.G - g) <= 1 && Math.Abs(p.B - b) <= 1, p.ToString()));
    }

    [Fact]
    public void Text_never_makes_the_glass_more_see_through()
    {
        using var bmp = DrawText(Color.FromArgb(196, 250, 250, 252), Color.FromArgb(29, 29, 31));
        Assert.All(Pixels(bmp), p => Assert.True(p.A >= 195, p.ToString()));
        Assert.Equal(196, bmp.GetPixel(199, 39).A); // untouched away from the text
    }

    [Fact]
    public void Only_a_canvas_gets_the_special_text_drawing()
    {
        using var bmp = new Bitmap(10, 10);
        using var plain = Graphics.FromImage(bmp);
        Assert.False(GlassCanvas.Is(plain));
        GlassCanvas.DrawOn(bmp, g => Assert.True(GlassCanvas.Is(g)));
        Assert.False(GlassCanvas.Is(plain));
    }

    static IEnumerable<Color> Pixels(Bitmap b)
    {
        for (int y = 0; y < b.Height; y++)
            for (int x = 0; x < b.Width; x++)
                yield return b.GetPixel(x, y);
    }
}
