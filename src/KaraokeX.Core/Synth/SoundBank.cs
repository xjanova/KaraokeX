namespace KaraokeX.Core.Synth;

/// <summary>What the sound map adds to one note.</summary>
public readonly struct NoteRoute(float gain, float pan, float cents, float reverb, float chorus)
{
    public readonly float Gain = gain, Pan = pan, Cents = cents, Reverb = reverb, Chorus = chorus;
    public static readonly NoteRoute Neutral = new(1, 0, 0, 1, 1);
}

/// <summary>Where one instrument or drum takes its sound from. A null preset means "use the main SoundFont".</summary>
public sealed record SoundRoute
{
    public SfPreset? Preset { get; init; }
    /// <summary>For drums: the key to play inside the kit. -1 keeps the written key.</summary>
    public int Key { get; init; } = -1;
    public int Transpose { get; init; }
    public NoteRoute Note { get; init; } = NoteRoute.Neutral;
    public bool Mute { get; init; }
}

/// <summary>Instrument families, the same 17 the old program used, so its users find their way.</summary>
public static class Families
{
    public const int Melodic = 17, Drum = 8;

    public static readonly string[] MelodicNames =
        ["เปียโน", "ระนาด/ระฆัง", "ออร์แกน/แอคคอร์เดียน", "กีตาร์ใส", "กีตาร์แตก", "เบส", "เครื่องสาย", "วงเครื่องสาย/ประสานเสียง", "เครื่องเป่าทองเหลือง",
         "แซ็กโซโฟน/ปี่", "ขลุ่ย/ฟลุต", "ซินธ์นำ", "ซินธ์พื้น", "ซินธ์เอฟเฟกต์", "เครื่องดนตรีพื้นบ้าน", "เครื่องเคาะ", "เสียงพิเศษ"];

    public static readonly string[] DrumNames =
        ["กระเดื่อง", "สแนร์", "ทอม", "ไฮแฮต", "คาวเบล", "ฉาบ/ไรด์", "คองกา/บองโก", "เครื่องเคาะอื่น"];

    public static int OfProgram(int p) => p switch
    {
        < 24 => p / 8,
        < 29 => 3,
        < 32 => 4,
        _ => p / 8 + 1,
    };

    public static int OfDrum(int key) => key switch
    {
        35 or 36 or 33 => 0,
        37 or 38 or 39 or 40 or 31 => 1,
        41 or 43 or 45 or 47 or 48 or 50 => 2,
        42 or 44 or 46 => 3,
        56 => 4,
        49 or 51 or 52 or 53 or 55 or 57 or 59 => 5,
        >= 60 and <= 68 => 6,
        _ => 7,
    };
}

/// <summary>
/// The loaded SoundFonts together with the sound map. Never changes once built: the player swaps in a
/// new one, so the audio thread always sees a complete set.
/// </summary>
public sealed class SoundBank
{
    public required SoundFont[] Fonts { get; init; }
    /// <summary>One entry per program (0-127); null = not mapped.</summary>
    public SoundRoute?[] Instruments { get; init; } = new SoundRoute?[128];
    /// <summary>One entry per drum key (0-127); null = not mapped.</summary>
    public SoundRoute?[] Drums { get; init; } = new SoundRoute?[128];
    public float[] MelodicGain { get; init; } = Ones(Families.Melodic);
    public float[] DrumGain { get; init; } = Ones(Families.Drum);

    public static float[] Ones(int n) { var a = new float[n]; Array.Fill(a, 1f); return a; }

    public SfPreset? FindMelodic(int bank, int program)
    {
        if (bank != 0)
            foreach (var f in Fonts)
                if (f.Find(bank, program) is { } exact) return exact;
        foreach (var f in Fonts)
            if (f.Find(0, program) is { } basic) return basic;
        return null;
    }

    /// <summary>Most karaoke fonts have a single drum kit, while songs ask for jazz, brush or dance kits.</summary>
    public SfPreset? FindDrums(int program)
    {
        foreach (var wanted in (int[])[program, program & ~7, 0])
            foreach (var f in Fonts)
                if (f.Find(128, wanted) is { } kit) return kit;
        foreach (var f in Fonts)
            foreach (var p in f.Presets)
                if (p.Bank == 128) return p;
        return null;
    }
}
