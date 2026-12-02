using Xunit;

namespace PodBridge.Tests;

/// <summary>Apple's proximity-pairing broadcast, decoded from real captures in the scan log.</summary>
public class ProximityMessageTests
{
    static byte[] Hex(string s) => Convert.FromHexString(s);

    [Fact]
    public void Decodes_AirPods_Pro_3_while_worn()
    {
        // Captured from a pair of AirPods Pro 3 in both ears (scan log: "2720 status 0B inEar 2 L 10% R 20%").
        Assert.True(ProximityMessage.TryParse(Hex("07190127200B218F100005BDD1EFCD751637F1D27AD7B941D11384"), out var m));
        Assert.Equal("2720", m.ModelHex);
        Assert.Equal("AirPods Pro 3", m.ModelName);
        Assert.Equal(2, m.InEarCount);
        Assert.False(m.InCase);
        Assert.Equal(10, m.Left);
        Assert.Equal(20, m.Right);
        Assert.Null(m.Case);
    }

    [Fact]
    public void Decodes_buds_charging_in_the_case()
    {
        // status 0x55: in the case, none in ear; both buds 80% and charging, case 100%.
        Assert.True(ProximityMessage.TryParse(Hex("071901272055883A3100000000000000000000000000000000000000"), out var m));
        Assert.Equal(0, m.InEarCount);
        Assert.True(m.InCase);
        Assert.Equal(80, m.Left);
        Assert.True(m.LeftCharging);
        Assert.True(m.RightCharging);
        Assert.Equal(100, m.Case);
    }

    [Fact]
    public void Ignores_other_Apple_messages()
    {
        // type 0x10 ("Nearby Info") from an iPhone, not AirPods
        Assert.False(ProximityMessage.TryParse(Hex("100519183C1F40"), out _));
    }

    [Theory]
    [InlineData("2720", "AirPods Pro 3")]
    [InlineData("2420", "AirPods Pro 2 (USB-C)")]
    [InlineData("1F20", "AirPods Max (USB-C)")]
    [InlineData("0F20", "AirPods (2nd gen)")]
    public void Knows_model_names(string hex, string name) => Assert.Equal(name, ProximityMessage.KnownName(hex));

    [Fact]
    public void Unknown_models_have_no_name() => Assert.Null(ProximityMessage.KnownName("ABCD"));
}

/// <summary>Finding AirPods among Windows sound devices by Apple's vendor and model ID.</summary>
public class BluetoothAudioTests
{
    [Fact]
    public void Reads_the_model_from_an_AirPods_stereo_endpoint() =>
        Assert.Equal("2720", BluetoothAudio.AppleModelOf(
            @"{1}.BTHENUM\{0000110B-0000-1000-8000-00805F9B34FB}_VID&0001004C_PID&2027\7&7A1441B&0&743F8ED68732_C00000000"));

    [Theory]
    [InlineData(@"{1}.BTHHFENUM\BTHHFPAUDIO\8&DA99833&0&97")]                                              // hands-free endpoint
    [InlineData(@"{1}.BTHENUM\{0000110B-0000-1000-8000-00805F9B34FB}_VID&0002054C_PID&0CDC\7&7A1441B&0&CC")] // Sony headphones
    [InlineData(@"{1}.BTHENUM\{0000110A-0000-1000-8000-00805F9B34FB}_VID&0001004C_PID&761E\7&7A1441B&0&50")] // an iPhone (audio source)
    [InlineData(null)]
    public void Ignores_everything_else(string? path) => Assert.Null(BluetoothAudio.AppleModelOf(path));

    [Theory]
    [InlineData("Sam’s AirPods Pro", "Sam's AirPods Pro")]
    [InlineData("Sam's AirPods Pro Stereo", "Sam's AirPods Pro")]
    [InlineData("Sam's AirPods Pro Hands-Free AG Audio", "sam's airpods pro")]
    public void Matches_names_Windows_writes_differently(string a, string b) => Assert.True(BluetoothAudio.SameName(a, b));
}

/// <summary>Built-in images are found by model, including models that share a look.</summary>
public class ImageStoreTests
{
    [Theory]
    [InlineData("2720")]   // AirPods Pro 3
    [InlineData("0F20")]   // AirPods 2 → AirPods 1 images
    [InlineData("1420")]   // Pro 2 (Lightning) → Pro 2 (USB-C) images
    [InlineData("1F20")]   // Max (USB-C) → Max images
    [InlineData("1B20")]   // AirPods 4 (ANC) → AirPods 4 images
    public void Has_images_for_every_model(string model) => Assert.True(ImageStore.HasBuiltIn(model));

    [Fact]
    public void Unknown_models_fall_back_to_drawings() => Assert.False(ImageStore.HasBuiltIn("ABCD"));
}

/// <summary>Older settings files keep working.</summary>
public class SettingsTests
{
    [Fact]
    public void Old_auto_connect_switch_becomes_Connect() =>
        Assert.Equal("Connect", new AppSettings { AutoConnectWhenPlaying = true }.WhenPlayingMode);

    [Fact]
    public void New_choice_wins() =>
        Assert.Equal("Ask", new AppSettings { AutoConnectWhenPlaying = true, WhenPlaying = "Ask" }.WhenPlayingMode);

    [Fact]
    public void Defaults_to_off() => Assert.Equal("Off", new AppSettings().WhenPlayingMode);

    [Fact]
    public void Older_settings_files_keep_updating_automatically() =>
        Assert.True(System.Text.Json.JsonSerializer.Deserialize<AppSettings>("{\"Hotkey\": true}")!.AutoUpdate);
}

/// <summary>"What's new" appears once after an update, never on a fresh install.</summary>
public class WhatsNewTests
{
    [Fact]
    public void Not_on_a_fresh_install()
    {
        var s = new AppSettings();
        Assert.False(WhatsNew.ShouldShow(s));
        Assert.Equal(WhatsNew.Version, s.LastVersion);
    }

    [Fact]
    public void Once_after_an_update()
    {
        var s = new AppSettings { LastVersion = "0.0.1" };
        Assert.Equal(WhatsNew.Current != null, WhatsNew.ShouldShow(s));
        Assert.False(WhatsNew.ShouldShow(s));   // second start: already seen
    }

    [Fact]
    public void Every_release_has_notes() => Assert.NotNull(WhatsNew.Current);
}

/// <summary>Pausing and resuming as AirPods go in and out.</summary>
public class EarRulesTests
{
    [Theory]
    [InlineData(2, 1, EarAction.Pause)]     // one out: pause
    [InlineData(2, 0, EarAction.Pause)]
    [InlineData(1, 0, EarAction.None)]      // already paused at one
    [InlineData(1, 2, EarAction.Resume)]    // both back in
    [InlineData(0, 1, EarAction.None)]
    public void Either_out(int before, int now, EarAction expected) =>
        Assert.Equal(expected, EarRules.Decide(before, now, onlyWhenBothOut: false, somethingPaused: true));

    [Theory]
    [InlineData(2, 1, EarAction.None)]      // one out: keep playing
    [InlineData(1, 0, EarAction.Pause)]     // last one out: pause
    [InlineData(2, 0, EarAction.Pause)]
    [InlineData(0, 1, EarAction.Resume)]    // one back in: resume
    [InlineData(1, 2, EarAction.None)]
    public void Both_out(int before, int now, EarAction expected) =>
        Assert.Equal(expected, EarRules.Decide(before, now, onlyWhenBothOut: true, somethingPaused: true));

    [Fact]
    public void Never_resumes_what_it_didnt_pause()
    {
        Assert.Equal(EarAction.None, EarRules.Decide(1, 2, false, somethingPaused: false));
        Assert.Equal(EarAction.None, EarRules.Decide(0, 1, true, somethingPaused: false));
    }
}
