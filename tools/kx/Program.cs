using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using KaraokeX.Core.Formats;
using KaraokeX.Core.Library;
using KaraokeX.Core.Play;
using KaraokeX.Core.Scoring;
using KaraokeX.Core.Synth;

// Command line checks for the song library, the sound engine and the scoring.
Console.OutputEncoding = Encoding.UTF8;
var cmd = args.Length > 0 ? args[0] : "";
try
{
    return cmd switch
    {
        "check" => Check(args[1], args.Length > 2 ? int.Parse(args[2]) : 1),
        "fuzz" => Fuzz(args[1], int.Parse(args[2])),
        "search" => Search(args[1], string.Join(' ', args[2..])),
        "show" => Show(args[1]),
        "render" => Render(args[1], args[2], args[3..]),
        "bench" => Bench(args[1], int.Parse(args[2]), args[3..]),
        "score" => Score(args[1..]),
        "fonts" => Fonts(args[1..]),
        "chords" => Chords(args[1], args.Length > 2 ? int.Parse(args[2]) : 0),
        "demo" => Demo(args[1]),
        _ => Help(),
    };
}
catch (Exception e) when (e is IOException or InvalidDataException)
{
    Console.Error.WriteLine(e.Message);
    return 1;
}

static int Help()
{
    Console.WriteLine("""
        kx check  <library folder> [every nth]      read every song and report what cannot be played
        kx fuzz   <library folder> <songs>          damage songs on purpose: only a clean refusal is allowed
        kx search <library folder> <words>          search the song list
        kx show   <song.emk>                        lyrics, tune and instruments of one song
        kx render <song.emk> <out.wav> <font.sf2>   play a song into a file
        kx bench  <library folder> <songs> <fonts>  render random songs, look for silence, clipping, errors
        kx score  <song.emk> [...]                  let simulated singers sing the song
        kx fonts  <font.sf2> [...]                  list presets
        kx chords <song.emk>                        the chords, bar by bar
        kx chords <library folder> <songs>          how believable the chords of many songs are
        kx demo   <out.mid>                         write the built-in demo song into a file
        """);
    return 2;
}

static int Demo(string path) { File.WriteAllBytes(path, DemoSong.Make().Midi); return Show(path); }

static int Chords(string path, int songs)
{
    if (songs == 0)
    {
        var s = PreparedSong.Load(path);
        var list = ChordFinder.Find(s);
        if (list.Count == 0) { Console.WriteLine("no chords"); return 0; }
        var mode = list[list.Count / 2].Key;
        var flats = mode is 5 or 10 or 3 or 8 or 1 or 14 or 19 or 12 or 17 or 22;
        Console.WriteLine($"key {ChordFinder.Name(new Chord(0, 0, mode % 12, mode / 12, mode % 12, 0), flats)}  {s.Midi.MainBpm():F0} bpm");
        var beats = s.Midi.Beats();
        var line = new StringBuilder();
        int at = 0, bars = 0, shown = -1;
        foreach (var (t, bar) in beats)
        {
            while (at + 1 < list.Count && list[at + 1].Start <= t + 1e-6) at++;
            if (bar) { if (bars++ % 4 == 0) line.Append($"\n{TimeSpan.FromSeconds(t):m\\:ss}  "); line.Append("| "); shown = -1; }
            line.Append(at == shown ? "." : ChordFinder.Name(list[at], flats)).Append(' ');
            shown = at;
        }
        Console.WriteLine(line);
        return 0;
    }
    var clock = Stopwatch.StartNew();
    var lib = SongLibrary.Open([path], CacheDir(), _ => { });
    var random = new Random(7);
    var picks = Enumerable.Range(0, songs).Select(_ => lib.Songs[random.Next(lib.Songs.Length)]).ToArray();
    var kinds = new int[ChordFinder.Kinds.Length];
    var gate = new Lock();
    var keys = new int[5];
    var cover = new List<double>();
    var length = new List<double>();
    var perSong = new List<double>();
    double work = 0;
    Parallel.ForEach(picks, new ParallelOptions { MaxDegreeOfParallelism = 6 }, pick =>
    {
        PreparedSong s;
        try { s = PreparedSong.Load(lib.FullPath(pick)); } catch (Exception) { return; }
        var t0 = Stopwatch.GetTimestamp();
        var list = ChordFinder.Find(s);
        var ms = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
        // share of the accompaniment's sound that belongs to the chord named at that moment
        double inside = 0, all = 0;
        foreach (var n in s.Notes)
        {
            if (n.Channel == 9 || n.Channel == s.MelodyChannel || n.Program >= 112) continue;
            var c = list.FindLast(c => c.Start <= (n.Start + Math.Min(n.End, n.Start + .2)) / 2);
            if (c.End == 0) continue;
            var w = Math.Min(n.End - n.Start, 1) * n.Velocity;
            all += w;
            int[] tones = c.Kind switch { 1 => [0, 3, 7], 2 => [0, 4, 7, 10], 3 => [0, 3, 7, 10], 4 => [0, 4, 7, 11], 5 => [0, 5, 7], 6 => [0, 2, 7], 7 => [0, 3, 6], 8 => [0, 4, 8], 9 => [0, 3, 6, 10], _ => [0, 4, 7] };
            if (tones.Contains((n.Key - c.Root + 120) % 12)) inside += w;
        }
        var written = s.Lyrics.HeaderKey.Trim();
        var m = System.Text.RegularExpressions.Regex.Match(written, "^([A-G])([#b]?)(m?)$");
        lock (gate)
        {
            if (m.Success && list.Count > 0)
            {
                var told = ("C D EF G A B".IndexOf(m.Groups[1].Value[0]) + (m.Groups[2].Value switch { "#" => 1, "b" => 11, _ => 0 })) % 12 + (m.Groups[3].Length > 0 ? 12 : 0);
                var ours = list.GroupBy(c => c.Key).MaxBy(g => g.Sum(c => c.End - c.Start))!.Key;
                keys[told == ours ? 0 : told % 12 == ours % 12 ? 1 : told < 12 && ours >= 12 && (told + 9) % 12 == ours - 12 || told >= 12 && ours < 12 && (ours + 9) % 12 == told - 12 ? 2 : (told - ours + 24) % 12 is 5 or 7 && told / 12 == ours / 12 ? 3 : 4]++;
            }
            work += ms;
            if (all > 0) cover.Add(inside / all);
            foreach (var c in list) { kinds[c.Kind]++; length.Add(c.End - c.Start); }
            perSong.Add(list.Count);
        }
    });
    cover.Sort();
    length.Sort();
    perSong.Sort();
    Console.WriteLine($"{cover.Count} songs in {clock.Elapsed.TotalSeconds:F1} s, {work / Math.Max(1, cover.Count):F1} ms per song");
    Console.WriteLine($"sound inside the named chord: worst tenth {cover[cover.Count / 10]:P0}, median {cover[cover.Count / 2]:P0}, best tenth {cover[cover.Count * 9 / 10]:P0}");
    Console.WriteLine($"key against the one written in the file ({keys.Sum()} songs): same {keys[0] / (double)keys.Sum():P0}, major/minor swapped {keys[1] / (double)keys.Sum():P0}, relative {keys[2] / (double)keys.Sum():P0}, a fifth away {keys[3] / (double)keys.Sum():P0}, other {keys[4] / (double)keys.Sum():P0}");
    Console.WriteLine($"a chord lasts {length[length.Count / 10]:F2} / {length[length.Count / 2]:F2} / {length[length.Count * 9 / 10]:F2} s, chords per song {perSong[perSong.Count / 2]:F0}");
    Console.WriteLine(string.Join("  ", kinds.Select((k, i) => $"{(i == 0 ? "major" : ChordFinder.Kinds[i])} {k / (double)kinds.Sum():P1}")));
    return 0;
}

static string CacheDir() => Path.Combine(Path.GetTempPath(), "kx-cache");

static int Check(string root, int nth)
{
    var clock = Stopwatch.StartNew();
    var lib = SongLibrary.Open([root], CacheDir(), Console.WriteLine);
    Console.WriteLine($"{lib.Songs.Length:N0} songs listed in {clock.Elapsed.TotalSeconds:F1} s");
    clock.Restart();
    var errors = new ConcurrentBag<string>();
    int done = 0, melody = 0, other = 0, noLyrics = 0;
    var confidence = new int[11];
    var cover = new int[11];
    var odd = new ConcurrentDictionary<string, ConcurrentBag<string>>();
    void Odd(string what, string file) => odd.GetOrAdd(what, _ => []).Add(file);
    var quality = new int[11];
    Parallel.For(0, (lib.Songs.Length + nth - 1) / nth, i =>
    {
        var s = lib.Songs[i * nth];
        try
        {
            var p = PreparedSong.Load(lib.FullPath(s));
            var f = p.Facts();
            if (f.HasMelody == 1) Interlocked.Increment(ref melody);
            if (p.MelodyChannel is >= 0 and not 8) Interlocked.Increment(ref other);
            if (p.Lyrics.Lines.Count == 0) Interlocked.Increment(ref noLyrics);
            Interlocked.Increment(ref confidence[(int)(p.Lyrics.Confidence * 10)]);
            Interlocked.Increment(ref quality[f.Quality / 10]);
            if (p.Melody.Count >= 20)
            {
                Interlocked.Increment(ref cover[(int)(p.MelodyCover * 10)]);
                if (p.MelodyCover < 0.5) Odd("tune covers less than half of the words", s.File);
            }
            // everything the player does with a song, without the sound
            foreach (var l in p.Lyrics.Lines)
            {
                if (l.Text.Contains('\uFFFD')) { Odd("unreadable letters", s.File); break; }
                if (!double.IsFinite(l.Start) || l.End < l.Start) { Odd("line times", s.File); break; }
                for (var k = 1; k < l.Times.Length; k++) if (l.Times[k] < l.Times[k - 1] - 1e-6) { Odd("letters run backwards", s.File); break; }
            }
            if (p.Lyrics.Lines.Count > 0 && p.Lyrics.Lines[^1].Start > p.Duration + 5) Odd("words after the end", s.File);
            if (p.Lyrics.Mended.Length > 0) Odd("mended: " + p.Lyrics.Mended, s.File);
            if (p.Duration > 900) Odd("longer than 15 minutes", s.File);
            double sound = 0;
            foreach (var n in p.Notes) { if (n.Start - sound > 30) { Odd("silent for half a minute", s.File); break; } sound = Math.Max(sound, n.Start); }
            foreach (var c in ChordFinder.Find(p)) if (c.End < c.Start) { Odd("chord times", s.File); break; }
            var score = new ScoreEngine(p).Finish(p.Duration + 1);
            if (score.Total != 0) Odd("silence earns points", s.File);
            if (score.NotesTotal == 0 && p.Lyrics.Lines.Count > 8) Odd("words but nothing to score", s.File);
        }
        catch (Exception e) { errors.Add($"{s.File}: {e.GetType().Name}: {e.Message}"); }
        Interlocked.Increment(ref done);
    });
    Console.WriteLine($"{done:N0} songs read in {clock.Elapsed.TotalSeconds:F1} s ({done / clock.Elapsed.TotalSeconds:N0} per second)");
    Console.WriteLine($"tune found {melody:N0} ({100.0 * melody / done:F1}%), of these on another channel {other:N0}; no lyrics {noLyrics:N0}");
    Console.WriteLine($"lyric timing 0..10: {string.Join(' ', confidence)}");
    Console.WriteLine($"quality 0..10:      {string.Join(' ', quality)}");
    Console.WriteLine($"tune along words 0..10: {string.Join(' ', cover)}");
    foreach (var (what, files) in odd.OrderByDescending(o => o.Value.Count)) Console.WriteLine($"{what}: {files.Count:N0}, e.g. {string.Join(", ", files.Order().Take(5))}");
    Console.WriteLine($"cannot be played: {errors.Count}");
    foreach (var e in errors.Order().Take(40)) Console.WriteLine("  " + e);
    return 0;
}

static int Fuzz(string root, int songs)
{
    var lib = SongLibrary.Open([root], CacheDir());
    var rnd = new Random(5);
    var folder = Directory.CreateTempSubdirectory("kx-fuzz").FullName;
    var kinds = new SortedDictionary<string, int>();
    var bad = 0;
    double slowest = 0;
    for (var i = 0; i < songs; i++)
    {
        var data = SongData.Load(lib.FullPath(lib.Songs[rnd.Next(lib.Songs.Length)]));
        var midi = (byte[])data.Midi.Clone();
        // the packed file itself, and the notes inside it, which packing would otherwise protect
        var whole = File.ReadAllBytes(lib.FullPath(lib.Songs[rnd.Next(lib.Songs.Length)]));
        if (i % 3 == 0) { midi = midi[..rnd.Next(midi.Length)]; whole = whole[..rnd.Next(whole.Length)]; }
        else for (var k = rnd.Next(1, 40); k > 0; k--) { midi[rnd.Next(midi.Length)] = (byte)rnd.Next(256); whole[rnd.Next(whole.Length)] = (byte)rnd.Next(256); }
        foreach (var (name, bytes) in new[] { ("a.mid", midi), ("a.emk", whole) })
        {
            var file = Path.Combine(folder, name);
            File.WriteAllBytes(file, bytes);
            var t = Stopwatch.GetTimestamp();
            string end;
            try { var p = PreparedSong.Load(file); ChordFinder.Find(p); p.Facts(); end = "plays"; }
            catch (InvalidDataException) { end = "refused"; }
            catch (Exception e) { end = "CRASH " + e.GetType().Name + " " + e.StackTrace?.Split('\n')[0].Trim(); bad++; }
            var ms = Stopwatch.GetElapsedTime(t).TotalMilliseconds;
            if (ms > slowest) { slowest = ms; if (ms > 3000) File.WriteAllBytes(Path.Combine(CacheDir(), "slow-" + name), bytes); }
            kinds[$"{name[2..]} {end}"] = kinds.GetValueOrDefault($"{name[2..]} {end}") + 1;
        }
    }
    Directory.Delete(folder, true);
    foreach (var (k, n) in kinds) Console.WriteLine($"{n,6}  {k}");
    Console.WriteLine($"slowest {slowest:F0} ms, crashes {bad}");
    return bad == 0 ? 0 : 1;
}

static int Search(string root, string words)
{
    var clock = Stopwatch.StartNew();
    var lib = SongLibrary.Open([root], CacheDir());
    var open = clock.Elapsed.TotalMilliseconds;
    lib.Search("อุ่นเครื่อง");
    clock.Restart();
    var hits = lib.Search(words, limit: 15);
    Console.WriteLine($"open {open:F0} ms, search {clock.Elapsed.TotalMilliseconds:F1} ms, {hits.Count} rows");
    if (hits.Count < 4)
    {
        clock.Restart();
        var (said, near) = lib.Nearest(words, limit: 8);
        Console.WriteLine($"nearest {clock.Elapsed.TotalMilliseconds:F1} ms, \"{said}\", {near.Count} rows");
        hits.AddRange(near);
    }
    foreach (var h in hits) Console.WriteLine($"  {h.Song.Code,-14} {h.Song.Title} — {h.Song.Artist}  [{h.Song.Key}] x{h.Versions}");
    return 0;
}

static int Show(string path)
{
    var s = PreparedSong.Load(path);
    Console.WriteLine(string.Join("  ", s.Info.Select(x => $"{x.Key}={x.Value}")));
    Console.WriteLine($"length {s.Duration:F1} s, tempo {s.Midi.MainBpm()}, notes {s.Notes.Count}, tune on channel {s.MelodyChannel + 1} with {s.Melody.Count} notes, sung {s.FirstVocal:F1}..{s.LastVocal:F1}, timing {s.Lyrics.Confidence:F2}");
    foreach (var g in s.Notes.GroupBy(n => n.Channel).OrderBy(g => g.Key))
        Console.WriteLine($"  ch {g.Key + 1,2}: {g.Count(),5} notes, programs {string.Join(',', g.Select(n => n.Program).Distinct())}, keys {g.Min(n => n.Key)}..{g.Max(n => n.Key)}");
    var ons = s.Midi.Events.Where(e => e.IsNoteOn).Select(e => e.Time).ToArray();
    for (var i = 1; i < ons.Length; i++) if (ons[i] - ons[i - 1] > 8) Console.WriteLine($"  silence {ons[i - 1]:F1}..{ons[i]:F1}, {ons.Length - i} notes after it");
    foreach (var l in s.Lyrics.Lines) Console.WriteLine($"  {l.Start,7:F2} - {l.End,7:F2}  {l.Text}");
    return 0;
}

static SoundBank LoadBank(string[] fonts) => new() { Fonts = [.. fonts.Select(f => new SoundFont(f))] };

static (double Peak, double Rms, double Speed, int Voices, bool Bad) Play(PreparedSong song, SoundBank bank, Action<float[], float[]>? sink, double limit = double.MaxValue)
{
    using var synth = new Synthesizer(48000, bank) { GuideChannel = song.MelodyChannel };
    var seq = new Sequencer(synth);
    seq.Load(song.Midi);
    float[] l = new float[Synthesizer.BlockSize], r = new float[Synthesizer.BlockSize];
    double peak = 0, power = 0;
    long blocks = 0;
    var voices = 0;
    var bad = false;
    var clock = Stopwatch.StartNew();
    while (!seq.Finished && seq.Time < limit)
    {
        seq.Render(l, r);
        for (var i = 0; i < l.Length; i++)
        {
            if (!float.IsFinite(l[i]) || !float.IsFinite(r[i])) bad = true;
            peak = Math.Max(peak, Math.Max(Math.Abs(l[i]), Math.Abs(r[i])));
            power += l[i] * l[i] + r[i] * r[i];
        }
        voices = Math.Max(voices, synth.ActiveVoices);
        blocks++;
        sink?.Invoke(l, r);
    }
    var seconds = blocks * Synthesizer.BlockSize / 48000.0;
    return (peak, Math.Sqrt(power / Math.Max(1, blocks * Synthesizer.BlockSize * 2)), seconds / clock.Elapsed.TotalSeconds, voices, bad);
}

static int Render(string path, string wav, string[] fonts)
{
    var song = PreparedSong.Load(path);
    using var w = new WavWriter(wav, 48000);
    var limiter = new KaraokeX.Core.Dsp.Limiter(48000);
    var (peak, rms, speed, voices, bad) = Play(song, LoadBank(fonts), (l, r) =>
    {
        limiter.Process(l, r);
        w.Write(l, r);
    });
    Console.WriteLine($"peak {peak:F2}, level {20 * Math.Log10(rms):F1} dB, {speed:F0}x real time, most voices {voices}, bad numbers {bad}");
    return bad ? 1 : 0;
}

static int Bench(string root, int count, string[] fonts)
{
    var lib = SongLibrary.Open([root], CacheDir());
    var bank = LoadBank(fonts);
    var rnd = new Random(7);
    var picks = Enumerable.Range(0, count).Select(_ => lib.Songs[rnd.Next(lib.Songs.Length)]).ToArray();
    var rows = new ConcurrentBag<(Song S, double Peak, double Db, double Speed, int Voices, string Note)>();
    var clock = Stopwatch.StartNew();
    Parallel.ForEach(picks, new ParallelOptions { MaxDegreeOfParallelism = 5 }, s =>
    {
        try
        {
            var p = PreparedSong.Load(lib.FullPath(s));
            var (peak, rms, speed, voices, bad) = Play(p, bank, null, 100);
            rows.Add((s, peak, 20 * Math.Log10(rms + 1e-9), speed, voices, bad ? "BAD NUMBERS" : rms < 0.002 ? "SILENT" : ""));
        }
        catch (Exception e) { rows.Add((s, 0, 0, 0, 0, e.GetType().Name + " " + e.Message)); }
    });
    var ok = rows.Where(r => r.Note == "").ToArray();
    static double Mid(IEnumerable<double> x) { var a = x.Order().ToArray(); return a.Length == 0 ? 0 : a[a.Length / 2]; }
    Console.WriteLine($"{rows.Count} songs in {clock.Elapsed.TotalSeconds:F0} s; fine {ok.Length}; level median {Mid(ok.Select(r => r.Db)):F1} dB (low {ok.Min(r => r.Db):F1}, high {ok.Max(r => r.Db):F1}); peak median {Mid(ok.Select(r => r.Peak)):F2}, highest {ok.Max(r => r.Peak):F2}; speed median {Mid(ok.Select(r => r.Speed)):F0}x, slowest {ok.Min(r => r.Speed):F0}x; most voices {ok.Max(r => r.Voices)}");
    foreach (var r in rows.Where(r => r.Note != "")) Console.WriteLine($"  {r.S.File} {r.Note}");
    return 0;
}

static int Fonts(string[] fonts)
{
    foreach (var f in fonts)
    {
        var clock = Stopwatch.StartNew();
        using var sf = new SoundFont(f);
        var open = clock.Elapsed.TotalMilliseconds;
        var regions = sf.Presets.Sum(p => p.Regions.Length);
        Console.WriteLine($"{sf.Name}: {sf.FileSize / 1048576.0:F0} MB, {sf.Presets.Length} presets, {regions} zones, opened in {open:F0} ms, zones in {clock.Elapsed.TotalMilliseconds - open:F0} ms");
        foreach (var g in sf.Presets.GroupBy(p => p.Bank)) Console.WriteLine($"  bank {g.Key}: {string.Join(", ", g.Take(8).Select(p => $"{p.Program} {p.Name}"))}");
    }
    return 0;
}

static int Score(string[] paths)
{
    foreach (var path in paths)
    {
        var song = PreparedSong.Load(path);
        Console.WriteLine($"{song.Info.GetValueOrDefault("TITLE")}: {song.Melody.Count} notes, exact {song.CanScorePitch}");
        (string Name, SimSinger Who)[] people =
        [
            ("exact", new SimSinger()),
            ("exact, one octave down", new SimSinger { Octave = -1 }),
            ("exact, equipment 90 ms late", new SimSinger { Delay = 0.09 }),
            ("with vibrato", new SimSinger { Vibrato = 0.45 }),
            ("good amateur", new SimSinger { Cents = 28, Jitter = 0.035, Vibrato = 0.25 }),
            ("average", new SimSinger { Cents = 60, Jitter = 0.07, WrongNotes = 0.12 }),
            ("weak", new SimSinger { Cents = 110, Jitter = 0.12, WrongNotes = 0.35 }),
            ("half of the words", new SimSinger { Skip = 0.5 }),
            ("one semitone flat", new SimSinger { Shift = -1 }),
            ("random notes", new SimSinger { WrongNotes = 1, Jitter = 0.15 }),
            ("one flat tone (humming)", new SimSinger { Monotone = true }),
            ("silent", new SimSinger { Skip = 1 }),
        ];
        var rows = new string[people.Length];
        Parallel.For(0, people.Length, i =>
        {
            var r = people[i].Who.Sing(song);
            rows[i] = $"  {people[i].Name,-30} total {r.Total,3}  pitch {r.Pitch,3}  timing {r.Timing,3}  sustain {r.Sustain,3}  vibrato {r.Vibrato,3}  stars {r.Stars}  combo {r.BestCombo,3}  hit {r.NotesHit}/{r.NotesTotal}";
        });
        foreach (var row in rows) Console.WriteLine(row);
    }
    return 0;
}

/// <summary>A made-up voice with known mistakes, to see whether the score notices them.</summary>
internal sealed class SimSinger
{
    public double Cents, Jitter, WrongNotes, Skip, Vibrato, Delay, Shift;
    public int Octave;
    public bool Monotone;

    public ScoreResult Sing(PreparedSong song)
    {
        const int rate = 48000;
        var rnd = new Random(11);
        double Gauss() => Math.Sqrt(-2 * Math.Log(1 - rnd.NextDouble())) * Math.Cos(2 * Math.PI * rnd.NextDouble());
        var end = song.Duration + 1;
        var voice = new float[(int)(end * rate)];
        double phase = 0, pitch = 60, f1 = 0, f2 = 0;
        var list = song.CanScorePitch ? song.Melody : [.. song.Lyrics.Lines.Where(l => !PreparedSong.IsNotSung(l.Text)).Select(l => new MelodyNote(l.Start, l.End, 60))];
        foreach (var n in list)
        {
            var skip = rnd.NextDouble() < Skip;
            double wrong = rnd.NextDouble() < WrongNotes ? (rnd.Next(2) == 0 ? -1 : 1) * rnd.Next(1, 7) : 0;
            var target = Monotone ? 57 : n.Key + Octave * 12 + Shift + wrong + Gauss() * Cents / 100;
            var from = n.Start + Delay + Gauss() * Jitter;
            var to = n.End + Delay;
            if (skip) continue;
            var a = (int)Math.Max(0, from * rate);
            var b = (int)Math.Min(voice.Length, to * rate);
            for (var i = a; i < b; i++)
            {
                var t = (i - a) / (double)rate;
                pitch += (target - pitch) * 0.0009;  // slide into the note
                var p = pitch + (Vibrato > 0 && t > 0.25 ? Vibrato * Math.Sin(2 * Math.PI * 5.6 * t) : 0);
                phase += 440 * Math.Pow(2, (p - 69) / 12) / rate;
                if (phase >= 1) phase -= 1;
                // a buzzy source through two soft resonances: close enough to a sung vowel
                var src = phase < 0.4 ? Math.Sin(Math.PI * phase / 0.4) : 0;
                f1 += (src - f1) * 0.18; f2 += (f1 - f2) * 0.25;
                var env = Math.Min(1, Math.Min(t / 0.02, (b - i) / (0.02 * rate)));
                voice[i] = (float)((f2 - 0.25) * 0.5 * env + Gauss() * 0.002);
            }
        }
        var tracker = new PitchTracker(rate);
        var engine = new ScoreEngine(song);
        tracker.Process(voice, f => engine.Add(f.Position / (double)rate, f.Pitch));
        return engine.Finish(end);
    }
}
