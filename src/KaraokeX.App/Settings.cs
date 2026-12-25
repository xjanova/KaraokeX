using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using KaraokeX.Core.Dsp;
using KaraokeX.Core.Library;
using KaraokeX.Core.Synth;

namespace KaraokeX.App;

internal static class Json
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals,
    };
    private static readonly JsonSerializerOptions Pretty = new(Options) { WriteIndented = true };

    public static string Text(object? value) => JsonSerializer.Serialize(value, Options);

    public static T Load<T>(string path) where T : class, new() =>
        SafeFile.Read(path, b => JsonSerializer.Deserialize<T>(b, Options)) ?? new T();

    public static void Save(string path, object value)
    {
        try { SafeFile.Write(path, JsonSerializer.SerializeToUtf8Bytes(value, Pretty)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Error("save " + Path.GetFileName(path), e); }
    }
}

public sealed class FontEntry
{
    public string Path { get; set; } = "";
    public bool On { get; set; } = true;
}

/// <summary>One line of the sound map. Empty font = keep the main SoundFont and only change the rest.</summary>
public sealed class MapEntry
{
    public string Font { get; set; } = "";
    public int Bank { get; set; }
    public int Program { get; set; }
    /// <summary>Drums only: which key of the kit to play; -1 = the written one.</summary>
    public int Key { get; set; } = -1;
    public int Transpose { get; set; }
    public float Gain { get; set; } = 1;
    public float Pan { get; set; }
    public float Cents { get; set; }
    public float Reverb { get; set; } = 1;
    public float Chorus { get; set; } = 1;
    public bool Mute { get; set; }

    public MapEntry Clamped() => new()
    {
        Font = Font ?? "", Bank = Math.Clamp(Bank, 0, 128), Program = Math.Clamp(Program, 0, 127), Key = Math.Clamp(Key, -1, 127),
        Transpose = Math.Clamp(Transpose, -24, 24), Gain = Math.Clamp(Gain, 0, 4), Pan = Math.Clamp(Pan, -1, 1), Cents = Math.Clamp(Cents, -100, 100),
        Reverb = Math.Clamp(Reverb, 0, 3), Chorus = Math.Clamp(Chorus, 0, 3), Mute = Mute,
    };
}

/// <summary>SoundFonts, map and tone: everything that decides how songs sound. Can be saved under a name.</summary>
public sealed class SoundSettings
{
    public List<FontEntry> Fonts { get; set; } = [];
    public Dictionary<int, MapEntry> Instruments { get; set; } = [];
    public Dictionary<int, MapEntry> Drums { get; set; } = [];
    public float[] MelodicGain { get; set; } = SoundBank.Ones(Families.Melodic);
    public float[] DrumGain { get; set; } = SoundBank.Ones(Families.Drum);
    public float[] Eq { get; set; } = new float[10];
    public float Tune { get; set; }
    public float Reverb { get; set; } = 0.9f;
    public float Chorus { get; set; } = 0.7f;

    public SoundSettings Copy() => JsonSerializer.Deserialize<SoundSettings>(JsonSerializer.Serialize(this, Json.Options), Json.Options)!;

    /// <summary>Repairs values from an older or hand-edited file.</summary>
    public void Repair()
    {
        Fonts ??= []; Instruments ??= []; Drums ??= [];
        if (MelodicGain is not { Length: Families.Melodic }) MelodicGain = SoundBank.Ones(Families.Melodic);
        if (DrumGain is not { Length: Families.Drum }) DrumGain = SoundBank.Ones(Families.Drum);
        if (Eq is not { Length: 10 }) Eq = new float[10];
    }
}

public sealed class SoundProfile
{
    public string Name { get; set; } = "";
    public SoundSettings Sound { get; set; } = new();
}

public sealed class Singer
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public int Avatar { get; set; }
}

/// <summary>What one screen shows. It follows the look of the main window except for the settings kept here.</summary>
public sealed class ScreenSetup
{
    /// <summary>"main", or the id of a monitor.</summary>
    public string Id { get; set; } = "";
    /// <summary>Name of the monitor when it was last seen.</summary>
    public string Name { get; set; } = "";
    public bool On { get; set; }
    /// <summary>Owned by the interface, like <see cref="Settings.Ui"/>.</summary>
    public JsonObject Ui { get; set; } = [];
}

/// <summary>A camera that may come on stage: one on this PC, or a phone that scanned the code.</summary>
public sealed class CameraSetup
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>The number the browser gives a camera of this PC, and its name in Windows; both empty for a phone.</summary>
    public string Device { get; set; } = "";
    public string Label { get; set; } = "";
    /// <summary>On stage, wherever a screen shows cameras.</summary>
    public bool On { get; set; }
    /// <summary>Background, mirror, light; owned by the interface.</summary>
    public JsonObject Look { get; set; } = [];
}

/// <summary>One site that takes live video.</summary>
public sealed class AirPlace
{
    /// <summary>youtube, facebook, tiktok or other.</summary>
    public string Kind { get; set; } = "";
    public bool On { get; set; }
    /// <summary>Empty = the usual one of this site.</summary>
    public string Server { get; set; } = "";
    /// <summary>The stream key, locked by Windows for this user on this PC.</summary>
    public string Key { get; set; } = "";
}

public sealed class AirSettings
{
    public bool Upright { get; set; }
    /// <summary>sd, hd or fhd.</summary>
    public string Quality { get; set; } = "hd";
    /// <summary>The processor makes the video, and not the graphics card.</summary>
    public bool Processor { get; set; }
    public List<AirPlace> Places { get; set; } = [];
}

public sealed class Settings
{
    /// <summary>Where the songs are, in the order they are read.</summary>
    public List<string> Folders { get; set; } = [];
    /// <summary>Look and layout choices; owned by the interface, stored here.</summary>
    public JsonObject Ui { get; set; } = [];

    public float Music { get; set; } = 1;
    public float Master { get; set; } = 0.85f;
    public float Sfx { get; set; } = 0.7f;
    public float Guide { get; set; } = 0.45f;

    public string Speaker { get; set; } = "";
    public string MicDevice { get; set; } = "";
    public bool MicOn { get; set; } = true;
    public bool MicToSpeakers { get; set; } = true;
    public string MicPreset { get; set; } = "karaoke";
    public MicSettings Mic { get; set; } = new();
    public float MicFloor { get; set; } = -50;
    /// <summary>Seconds the speakers are late (TV, Bluetooth).</summary>
    public float SpeakerDelay { get; set; }
    /// <summary>Longer sound buffer for slow PCs.</summary>
    public bool SafeBuffer { get; set; }

    public SoundSettings Sound { get; set; } = new();
    public List<SoundProfile> Profiles { get; set; } = [];
    /// <summary>Our own SoundFont was offered in place of the older one. Once only: who goes back to the older one keeps it.</summary>
    public bool OwnFont { get; set; }
    /// <summary>Our own SoundFont was put before the fonts of the old program. Once only, for the same reason.</summary>
    public bool OwnFontLeads { get; set; }

    /// <summary>The first set-up was finished or put off. Null = a file from before there was one: whoever has it knows the program.</summary>
    public bool? Welcomed { get; set; }

    public List<Singer> Singers { get; set; } = [];
    public string Singer { get; set; } = "";
    public int Coins { get; set; } = 2000;

    public bool AutoNext { get; set; } = true;
    public bool Record { get; set; } = true;
    public bool Announce { get; set; } = true;
    public bool LevelSongs { get; set; } = true;
    public bool CheckLibrary { get; set; } = true;
    public bool CheckUpdates { get; set; } = true;
    /// <summary>Show news and new songs of XMAN Studio, asked for once an hour.</summary>
    public bool News { get; set; } = true;

    public bool PhoneSongs { get; set; } = true;
    public string PhoneToken { get; set; } = "";

    public AirSettings Air { get; set; } = new();
    public List<ScreenSetup> Screens { get; set; } = [];
    public List<CameraSetup> Cameras { get; set; } = [];
    /// <summary>A phone that scans the camera code comes on stage at once, without asking here.</summary>
    public bool CameraAtOnce { get; set; } = true;

    public void Repair()
    {
        Folders ??= []; Ui ??= []; Sound ??= new(); Sound.Repair(); Mic ??= new(); Profiles ??= []; Singers ??= [];
        foreach (var p in Profiles) { p.Sound ??= new(); p.Sound.Repair(); }
        Screens ??= []; Cameras ??= []; Air ??= new(); Air.Places ??= []; Air.Quality ??= "hd";
        Air.Places.RemoveAll(p => p?.Kind is not { Length: > 0 });
        foreach (var p in Air.Places) { p.Server ??= ""; p.Key ??= ""; }
        Screens.RemoveAll(s => s?.Id is not { Length: > 0 }); Cameras.RemoveAll(c => c?.Id is not { Length: > 0 });
        foreach (var s in Screens) { s.Ui ??= []; s.Name ??= ""; }
        foreach (var c in Cameras) { c.Look ??= []; c.Name ??= ""; c.Device ??= ""; c.Label ??= ""; }
        Music = Fix(Music, 0, 1.5f, 1); Master = Fix(Master, 0, 1, 0.85f); Sfx = Fix(Sfx, 0, 1.5f, 0.7f); Guide = Fix(Guide, 0, 1.5f, 0.45f);
        SpeakerDelay = Fix(SpeakerDelay, 0, 1, 0); MicFloor = Fix(MicFloor, -80, -15, -50);
        Coins = Math.Clamp(Coins, 0, 9_999_999);
    }

    private static float Fix(float v, float low, float high, float standard) => float.IsFinite(v) ? Math.Clamp(v, low, high) : standard;
}
