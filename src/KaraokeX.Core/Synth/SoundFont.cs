using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using KaraokeX.Core.Formats;

namespace KaraokeX.Core.Synth;

/// <summary>SoundFont generator numbers (SF2.04 section 8.1.2).</summary>
public enum Gen : byte
{
    StartOffset = 0, EndOffset = 1, LoopStartOffset = 2, LoopEndOffset = 3, StartCoarse = 4,
    ModLfoToPitch = 5, VibLfoToPitch = 6, ModEnvToPitch = 7, FilterFc = 8, FilterQ = 9,
    ModLfoToFilter = 10, ModEnvToFilter = 11, EndCoarse = 12, ModLfoToVolume = 13,
    ChorusSend = 15, ReverbSend = 16, Pan = 17,
    ModLfoDelay = 21, ModLfoFreq = 22, VibLfoDelay = 23, VibLfoFreq = 24,
    ModEnvDelay = 25, ModEnvAttack = 26, ModEnvHold = 27, ModEnvDecay = 28, ModEnvSustain = 29, ModEnvRelease = 30,
    KeyToModEnvHold = 31, KeyToModEnvDecay = 32,
    VolEnvDelay = 33, VolEnvAttack = 34, VolEnvHold = 35, VolEnvDecay = 36, VolEnvSustain = 37, VolEnvRelease = 38,
    KeyToVolEnvHold = 39, KeyToVolEnvDecay = 40,
    Instrument = 41, KeyRange = 43, VelRange = 44, LoopStartCoarse = 45, Keynum = 46, Velocity = 47,
    Attenuation = 48, LoopEndCoarse = 50, CoarseTune = 51, FineTune = 52, SampleId = 53, SampleModes = 54,
    ScaleTuning = 56, ExclusiveClass = 57, RootKey = 58,
    /// <summary>Not in the file format: the pitch wheel works through this slot.</summary>
    Pitch = 59,
    Count = 60,
}

public readonly record struct SfModulator(ushort Source, ushort Target, short Amount, ushort AmountSource, ushort Transform)
{
    public bool SameAs(in SfModulator o) => Source == o.Source && Target == o.Target && AmountSource == o.AmountSource && Transform == o.Transform;
}

public sealed class SfSample
{
    public string Name = "";
    public uint Start, End, LoopStart, LoopEnd;
    public int Rate;
    public byte RootKey;
    public sbyte Correction;
    public ushort Type;
}

/// <summary>One playable zone: a sample with all its settings, preset and instrument levels already combined.</summary>
public sealed class SfRegion
{
    public byte KeyLow, KeyHigh = 127, VelLow, VelHigh = 127;
    public required short[] Gens;
    public required SfModulator[] Mods;
    public required SfSample Sample;
}

public sealed class SfPreset(SoundFont font, int bank, int program, string name, int index)
{
    public SoundFont Font { get; } = font;
    public int Bank { get; } = bank;
    public int Program { get; } = program;
    public string Name { get; } = name;
    private SfRegion[]? _regions;

    /// <summary>Built on first use; a bank with hundreds of presets then opens at once.</summary>
    public SfRegion[] Regions => _regions ?? Interlocked.CompareExchange(ref _regions, Font.BuildRegions(index), null) ?? _regions!;

    public override string ToString() => $"{Bank}:{Program} {Name}";
}

/// <summary>
/// A SoundFont 2 file. Samples stay in the memory-mapped file, so a 500 MB font costs almost no memory
/// and opens in milliseconds.
/// </summary>
public sealed unsafe class SoundFont : IDisposable
{
    [StructLayout(LayoutKind.Sequential, Pack = 1)] private struct Bag { public ushort Gen, Mod; }
    [StructLayout(LayoutKind.Sequential, Pack = 1)] private struct GenRec { public ushort Oper; public short Amount; }
    private readonly record struct InstHeader(string Name, int Bag);

    private readonly MemoryMappedFile _map;
    private readonly MemoryMappedViewAccessor _view;
    private readonly byte* _base;
    private int _disposed;

    public string FilePath { get; }
    public string Name { get; }
    public long FileSize { get; }
    public short* Samples { get; private set; }
    public long SampleCount { get; private set; }
    public SfPreset[] Presets { get; private set; } = [];
    private readonly Dictionary<int, SfPreset> _lookup = [];

    private Bag[] _pbag = [], _ibag = [];
    private GenRec[] _pgen = [], _igen = [];
    private SfModulator[] _pmod = [], _imod = [];
    private int[] _presetBags = [];
    private InstHeader[] _insts = [];
    private SfSample[] _samples = [];

    /// <exception cref="InvalidDataException">The file is not a usable SoundFont.</exception>
    public SoundFont(string path)
    {
        FilePath = path;
        FileSize = new FileInfo(path).Length;
        if (FileSize < 64) throw new InvalidDataException("The SoundFont file is empty.");
        _map = MemoryMappedFile.CreateFromFile(path, FileMode.Open, null, 0, MemoryMappedFileAccess.Read);
        _view = _map.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read);
        _view.SafeMemoryMappedViewHandle.AcquirePointer(ref _base);
        try
        {
            Name = Path.GetFileNameWithoutExtension(path);
            Parse();
            if (Samples == null || Presets.Length == 0) throw new InvalidDataException("The SoundFont has no sounds.");
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    private static uint Tag(string s) => (uint)(s[0] | s[1] << 8 | s[2] << 16 | s[3] << 24);

    private ReadOnlySpan<byte> At(long offset, int length)
    {
        if (offset < 0 || length < 0 || offset + length > FileSize) throw new InvalidDataException("The SoundFont file is cut short.");
        return new ReadOnlySpan<byte>(_base + offset, length);
    }

    private uint U32(long offset) => MemoryMarshal.Read<uint>(At(offset, 4));

    private void Parse()
    {
        if (U32(0) != Tag("RIFF") || U32(8) != Tag("sfbk")) throw new InvalidDataException("The file is not a SoundFont 2 file.");
        var tables = new Dictionary<uint, (long At, int Len)>();
        long p = 12;
        while (p + 12 <= FileSize)
        {
            var id = U32(p);
            long len = U32(p + 4);
            var next = p + 8 + len + (len & 1);
            if (id == Tag("LIST"))
            {
                var kind = U32(p + 8);
                var q = p + 12;
                var end = Math.Min(FileSize, p + 8 + len);
                while (q + 8 <= end)
                {
                    var sub = U32(q);
                    long subLen = U32(q + 4);
                    var at = q + 8;
                    if (kind == Tag("sdta") && sub == Tag("smpl"))
                    {
                        Samples = (short*)(_base + at);
                        SampleCount = Math.Min(subLen, FileSize - at) / 2;
                    }
                    else if (kind == Tag("pdta")) tables[sub] = (at, (int)Math.Min(subLen, FileSize - at));
                    q = at + subLen + (subLen & 1);
                }
            }
            p = next;
        }

        _pbag = Table<Bag>(tables, "pbag");
        _ibag = Table<Bag>(tables, "ibag");
        _pgen = Table<GenRec>(tables, "pgen");
        _igen = Table<GenRec>(tables, "igen");
        _pmod = Mods(tables, "pmod");
        _imod = Mods(tables, "imod");
        ReadSamples(tables);
        ReadInstruments(tables);
        ReadPresets(tables);
    }

    private T[] Table<T>(Dictionary<uint, (long At, int Len)> t, string name) where T : unmanaged =>
        t.TryGetValue(Tag(name), out var c) ? MemoryMarshal.Cast<byte, T>(At(c.At, c.Len / sizeof(T) * sizeof(T))).ToArray() : [];

    private SfModulator[] Mods(Dictionary<uint, (long At, int Len)> t, string name)
    {
        var raw = Table<ushort>(t, name);
        var mods = new SfModulator[raw.Length / 5];
        for (var i = 0; i < mods.Length; i++)
            mods[i] = new SfModulator(raw[i * 5], raw[i * 5 + 1], (short)raw[i * 5 + 2], raw[i * 5 + 3], raw[i * 5 + 4]);
        return mods;
    }

    private static string Label(ReadOnlySpan<byte> b)
    {
        var zero = b.IndexOf((byte)0);
        var s = SongData.Thai.GetString(zero < 0 ? b : b[..zero]);
        return string.Concat(s.Where(c => c >= ' ' && c != '\uFFFD' && c is < '\u0080' or >= '\u00A0')).Trim();
    }

    private void ReadSamples(Dictionary<uint, (long At, int Len)> t)
    {
        if (!t.TryGetValue(Tag("shdr"), out var c)) return;
        var n = c.Len / 46;
        _samples = new SfSample[n];
        for (var i = 0; i < n; i++)
        {
            var r = At(c.At + i * 46L, 46);
            _samples[i] = new SfSample
            {
                Name = Label(r[..20]),
                Start = MemoryMarshal.Read<uint>(r[20..]),
                End = MemoryMarshal.Read<uint>(r[24..]),
                LoopStart = MemoryMarshal.Read<uint>(r[28..]),
                LoopEnd = MemoryMarshal.Read<uint>(r[32..]),
                Rate = (int)Math.Clamp(MemoryMarshal.Read<uint>(r[36..]), 400u, 192000u),
                RootKey = r[40],
                Correction = (sbyte)r[41],
                Type = MemoryMarshal.Read<ushort>(r[44..]),
            };
        }
    }

    private void ReadInstruments(Dictionary<uint, (long At, int Len)> t)
    {
        if (!t.TryGetValue(Tag("inst"), out var c)) return;
        _insts = new InstHeader[c.Len / 22];
        for (var i = 0; i < _insts.Length; i++)
        {
            var r = At(c.At + i * 22L, 22);
            _insts[i] = new InstHeader(Label(r[..20]), MemoryMarshal.Read<ushort>(r[20..]));
        }
    }

    private void ReadPresets(Dictionary<uint, (long At, int Len)> t)
    {
        if (!t.TryGetValue(Tag("phdr"), out var c)) return;
        var n = c.Len / 38;
        _presetBags = new int[n];
        var list = new List<SfPreset>(n);
        for (var i = 0; i < n; i++)
        {
            var r = At(c.At + i * 38L, 38);
            _presetBags[i] = MemoryMarshal.Read<ushort>(r[24..]);
            if (i == n - 1) break; // the last record only marks the end
            var preset = new SfPreset(this, MemoryMarshal.Read<ushort>(r[22..]), MemoryMarshal.Read<ushort>(r[20..]), Label(r[..20]), i);
            list.Add(preset);
            _lookup.TryAdd(preset.Bank << 8 | (preset.Program & 255), preset);
        }
        list.Sort((a, b) => a.Bank != b.Bank ? a.Bank.CompareTo(b.Bank) : a.Program.CompareTo(b.Program));
        Presets = [.. list];
    }

    public SfPreset? Find(int bank, int program) => _lookup.GetValueOrDefault(bank << 8 | (program & 255));

    // ---------------------------------------------------------------- zones

    private static readonly short[] Defaults = MakeDefaults();

    private static short[] MakeDefaults()
    {
        var g = new short[(int)Gen.Count];
        g[(int)Gen.FilterFc] = 13500;
        foreach (var i in (Gen[])[Gen.ModLfoDelay, Gen.VibLfoDelay, Gen.ModEnvDelay, Gen.ModEnvAttack, Gen.ModEnvHold, Gen.ModEnvDecay,
                     Gen.ModEnvRelease, Gen.VolEnvDelay, Gen.VolEnvAttack, Gen.VolEnvHold, Gen.VolEnvDecay, Gen.VolEnvRelease])
            g[(int)i] = -12000;
        g[(int)Gen.Keynum] = -1;
        g[(int)Gen.Velocity] = -1;
        g[(int)Gen.ScaleTuning] = 100;
        g[(int)Gen.RootKey] = -1;
        return g;
    }

    /// <summary>
    /// The modulators every SoundFont player adds by itself (section 8.4). "Velocity to filter cutoff" is
    /// left out on purpose: modern players do not use it and fonts made for them sound dull with it.
    /// </summary>
    private static readonly SfModulator[] DefaultMods =
    [
        new(0x0502, (ushort)Gen.Attenuation, 960, 0, 0),   // velocity -> volume
        new(0x000D, (ushort)Gen.VibLfoToPitch, 50, 0, 0),  // channel pressure -> vibrato
        new(0x0081, (ushort)Gen.VibLfoToPitch, 50, 0, 0),  // mod wheel -> vibrato
        new(0x0587, (ushort)Gen.Attenuation, 960, 0, 0),   // CC7 volume
        new(0x028A, (ushort)Gen.Pan, 500, 0, 0),           // CC10 pan
        new(0x058B, (ushort)Gen.Attenuation, 960, 0, 0),   // CC11 expression
        new(0x00DB, (ushort)Gen.ReverbSend, 200, 0, 0),    // CC91 reverb
        new(0x00DD, (ushort)Gen.ChorusSend, 200, 0, 0),    // CC93 chorus
        new(0x020E, (ushort)Gen.Pitch, 12700, 0x0010, 0),  // pitch wheel, scaled by its range
    ];

    private struct Zone
    {
        public byte KeyLow, KeyHigh, VelLow, VelHigh;
        public short[] Gens;
        public ulong Set;
        public List<SfModulator> Mods;
        public int Target; // sample or instrument, -1 = none (a global zone)
    }

    private static Zone ReadZone(int bag, Bag[] bags, GenRec[] gens, SfModulator[] mods, Gen link, in Zone global)
    {
        var z = new Zone
        {
            KeyLow = global.KeyLow, KeyHigh = global.KeyHigh, VelLow = global.VelLow, VelHigh = global.VelHigh,
            Gens = (short[])global.Gens.Clone(), Set = global.Set, Mods = [.. global.Mods], Target = -1,
        };
        int g0 = bags[bag].Gen, g1 = Math.Min((int)bags[bag + 1].Gen, gens.Length);
        for (var g = g0; g < g1; g++)
        {
            var oper = gens[g].Oper;
            var amount = gens[g].Amount;
            if (oper == (ushort)link) { z.Target = (ushort)amount; break; } // anything after the link is ignored
            if (oper == (ushort)Gen.KeyRange) { z.KeyLow = (byte)(amount & 255); z.KeyHigh = (byte)((ushort)amount >> 8); continue; }
            if (oper == (ushort)Gen.VelRange) { z.VelLow = (byte)(amount & 255); z.VelHigh = (byte)((ushort)amount >> 8); continue; }
            if (oper >= (ushort)Gen.Pitch) continue;
            z.Gens[oper] = amount;
            z.Set |= 1UL << oper;
        }
        int m0 = bags[bag].Mod, m1 = Math.Min((int)bags[bag + 1].Mod, mods.Length);
        for (var m = m0; m < m1; m++)
        {
            var mod = mods[m];
            var same = z.Mods.FindIndex(x => x.SameAs(mod));
            if (same >= 0) z.Mods[same] = mod; else z.Mods.Add(mod);
        }
        return z;
    }

    private static bool AddsAtPresetLevel(int gen) => (Gen)gen is not (Gen.StartOffset or Gen.EndOffset or Gen.LoopStartOffset or Gen.LoopEndOffset
        or Gen.StartCoarse or Gen.EndCoarse or Gen.LoopStartCoarse or Gen.LoopEndCoarse or Gen.Keynum or Gen.Velocity or Gen.SampleModes
        or Gen.ExclusiveClass or Gen.RootKey or Gen.Instrument or Gen.SampleId);

    internal SfRegion[] BuildRegions(int presetIndex)
    {
        var regions = new List<SfRegion>();
        int b0 = _presetBags[presetIndex], b1 = Math.Min(_presetBags[presetIndex + 1], _pbag.Length - 1);
        var pGlobal = new Zone { KeyHigh = 127, VelHigh = 127, Gens = new short[(int)Gen.Count], Mods = [], Target = -1 };
        for (var b = b0; b < b1; b++)
        {
            var pz = ReadZone(b, _pbag, _pgen, _pmod, Gen.Instrument, pGlobal);
            if (pz.Target < 0) { if (b == b0) pGlobal = pz; continue; }
            if (pz.Target >= _insts.Length - 1) continue;

            int i0 = _insts[pz.Target].Bag, i1 = Math.Min(_insts[pz.Target + 1].Bag, _ibag.Length - 1);
            var iGlobal = new Zone { KeyHigh = 127, VelHigh = 127, Gens = Defaults, Mods = [.. DefaultMods], Target = -1 };
            for (var i = i0; i < i1; i++)
            {
                var iz = ReadZone(i, _ibag, _igen, _imod, Gen.SampleId, iGlobal);
                if (iz.Target < 0) { if (i == i0) iGlobal = iz; continue; }
                if (iz.Target >= _samples.Length - 1) continue;
                var region = Combine(pz, iz, _samples[iz.Target]);
                if (region is not null) regions.Add(region);
            }
        }
        return [.. regions];
    }

    private SfRegion? Combine(in Zone p, in Zone i, SfSample sample)
    {
        byte kl = Math.Max(p.KeyLow, i.KeyLow), kh = Math.Min(p.KeyHigh, i.KeyHigh);
        byte vl = Math.Max(p.VelLow, i.VelLow), vh = Math.Min(p.VelHigh, i.VelHigh);
        if (kl > kh || vl > vh) return null;
        if ((sample.Type & 0x8000) != 0) return null;                       // lives in the sound card's ROM
        if (sample.Start >= SampleCount || sample.End <= sample.Start + 8) return null;

        var gens = (short[])i.Gens.Clone();
        for (var g = 0; g < (int)Gen.Pitch; g++)
            if ((p.Set >> g & 1) != 0 && AddsAtPresetLevel(g))
                gens[g] = (short)Math.Clamp(gens[g] + p.Gens[g], short.MinValue, short.MaxValue);

        var mods = new List<SfModulator>(i.Mods.Count + p.Mods.Count);
        foreach (var m in i.Mods) if (m.Amount != 0 && m.Target < (int)Gen.Count) mods.Add(m);
        foreach (var m in p.Mods) if (m.Amount != 0 && m.Target < (int)Gen.Count) mods.Add(m);
        return new SfRegion { KeyLow = kl, KeyHigh = kh, VelLow = vl, VelHigh = vh, Gens = gens, Mods = [.. mods], Sample = sample };
    }

    // ---------------------------------------------------------------- memory

    /// <summary>Reads the sample pages in advance, so that the first note never waits for the disk.</summary>
    public void Warm(SfSample s)
    {
        var from = (long)s.Start * 2;
        var to = Math.Min(SampleCount, (long)s.End + 8) * 2;
        var p = (byte*)Samples;
        var sum = 0;
        for (var i = from; i < to; i += 4096) sum += p[i];
        GC.KeepAlive(sum);
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        Samples = null;
        _view.SafeMemoryMappedViewHandle.ReleasePointer();
        _view.Dispose();
        _map.Dispose();
    }
}
