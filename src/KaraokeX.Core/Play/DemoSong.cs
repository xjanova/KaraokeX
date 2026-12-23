using KaraokeX.Core.Formats;

namespace KaraokeX.Core.Play;

/// <summary>
/// A short song written for this program, words and music, so that it can be tried before any song file is there.
/// It is put together here from its score; there is no song file.
/// </summary>
public static class DemoSong
{
    public const string Code = "DEMO", Title = "คืนนี้ร้องให้ดัง", Artist = "KaraokeX";
    private const int Beat = 480, Bpm = 116;

    private enum Ch { Bass, Guitar, Piano, Strings, Brass, Sax, Lead, Accordion, Tune, Drums }

    // chords as (root key, minor); one per bar
    private static readonly (int Root, bool Minor) G = (55, false), D = (50, false), Em = (52, true), Bm = (59, true), C = (48, false), Am = (57, true);

    /// <summary>Syllables, their keys, and where they fall (in beats) inside the two bars of a line.</summary>
    private sealed record Line(string Words, int[] Keys, double[] At);

    private static readonly double[] Six = [0.5, 1, 1.5, 2, 3, 4], Seven = [0, 0.5, 1, 2.5, 3, 3.5, 4];
    private static readonly Line[] Verse1 =
    [
        new("คืน นี้ มา ร้อง เพลง กัน", [67, 71, 69, 71, 69, 67], Six), new("จับ ไมค์ แล้ว ยิ้ม กว้าง กว้าง", [64, 67, 71, 71, 69, 67], Six),
        new("เพื่อน เก่า เพื่อน ใหม่ ข้าง ข้าง", [72, 67, 72, 67, 71, 67], Six), new("ปล่อย ใจ ไป กับ ดน ตรี", [64, 69, 69, 64, 67, 69], Six),
    ];
    private static readonly Line[] Verse2 =
    [
        new("ร้อง เพี้ยน บ้าง ไม่ เป็น ไร", [71, 71, 69, 71, 69, 67], Six), new("ขอ แค่ ใจ มัน ร้อง ด้วย", [64, 67, 67, 67, 71, 67], Six),
        new("กลอง ตี กี ตาร์ ก็ ช่วย", [72, 72, 71, 72, 71, 67], Six), new("ฟ้า สวย คืน นี้ สุข ใจ", [72, 69, 69, 72, 66, 69], Six),
    ];
    private static readonly Line[] Chorus =
    [
        new("ร้อง ให้ ดัง ให้ ฟ้า ได้ ยิน", [74, 74, 71, 74, 76, 74, 69], Seven), new("ร้อง ให้ ดิน รู้ ว่า เรา อยู่", [71, 71, 67, 71, 74, 71, 66], Seven),
        new("จับ มือ กัน แล้ว หัน มา ดู", [67, 72, 72, 76, 72, 71, 71], Seven), new("คืน นี้ เว ที ของ เรา", [69, 72, 69, 69, 66, 69], Six),
    ];

    private sealed class Track { public readonly List<(int Tick, int Order, byte[] Data)> Events = []; }

    public static SongData Make()
    {
        var tracks = Enumerable.Range(0, 11).Select(_ => new Track()).ToArray();
        var words = tracks[10];
        void Raw(Track t, double beat, int order, params byte[] data) => t.Events.Add(((int)Math.Round(beat * Beat), order, data));
        void Text(double beat, string s) { var b = System.Text.Encoding.UTF8.GetBytes(s); words.Events.Add(((int)Math.Round(beat * Beat), words.Events.Count, [0xFF, 1, (byte)b.Length, .. b])); }
        void Note(Ch ch, double beat, double length, int key, int velocity)
        {
            // hands are never exactly even: small, always equal differences
            var shake = (int)((uint)(HashCode(beat, key) >> 5) % 9) - 4;
            Raw(tracks[(int)ch], beat, 2, (byte)(0x90 | (int)ch), (byte)key, (byte)Math.Clamp(velocity + shake, 1, 127));
            Raw(tracks[(int)ch], beat + length, 1, (byte)(0x80 | (int)ch), (byte)key, 0);
        }
        void Set(Ch ch, int program, int volume, int pan, int reverb)
        {
            var t = tracks[(int)ch];
            Raw(t, 0, 0, (byte)(0xC0 | (int)ch), (byte)program);
            foreach (var (c, v) in ((int, int)[])[(7, volume), (10, pan), (91, reverb), (93, 10)]) Raw(t, 0, 0, (byte)(0xB0 | (int)ch), (byte)c, (byte)v);
        }
        Set(Ch.Bass, 33, 108, 64, 8); Set(Ch.Guitar, 25, 92, 38, 36); Set(Ch.Piano, 0, 84, 84, 34); Set(Ch.Strings, 48, 66, 64, 60); Set(Ch.Brass, 61, 78, 78, 44);
        Set(Ch.Sax, 66, 96, 54, 50); Set(Ch.Lead, 29, 84, 74, 46); Set(Ch.Accordion, 21, 80, 48, 44); Set(Ch.Tune, 73, 100, 64, 30); Set(Ch.Drums, 0, 112, 64, 26);
        const int micros = 60_000_000 / Bpm;
        Raw(words, 0, -9, 0xFF, 0x51, 3, (byte)(micros >> 16), (byte)(micros >> 8 & 255), (byte)(micros & 255));
        Raw(words, 0, -8, 0xFF, 0x58, 4, 4, 2, 24, 8);
        Text(0, "@T" + Title);
        Text(0, "@T" + Artist);

        var bar = 0;
        void Sing(Line[] lines, int from, int last = 0)
        {
            for (var l = 0; l < lines.Length; l++)
            {
                var (syllables, keys) = (lines[l].Words.Split(' '), (int[])lines[l].Keys.Clone());
                if (last > 0 && l == lines.Length - 1) keys[^1] = last;
                for (var i = 0; i < keys.Length; i++)
                {
                    var at = (from + l * 2) * 4 + lines[l].At[i];
                    var end = i + 1 < keys.Length ? (from + l * 2) * 4 + lines[l].At[i + 1] : at + 2.5;
                    Note(Ch.Tune, at, (end - at) * 0.92, keys[i], 100);
                    Text(at, (i == 0 ? "/" : "") + syllables[i]);
                }
            }
        }
        // the band: how each part of the song is played
        void Play((int Root, bool Minor)[] chords, bool big, bool strings, bool brass, bool percussion = true)
        {
            for (var b = 0; b < chords.Length; b++, bar++)
            {
                var (root, minor) = chords[b];
                double t = bar * 4;
                int third = minor ? 3 : 4, low = root > 52 ? root - 24 : root - 12, fifth = low + 7;
                var fill = b % 4 == 3;
                foreach (var (at, len, key) in ((double, double, int)[])[(0, 0.9, low), (1.5, 0.45, low), (2, 0.9, fifth), (3, 0.45, fifth), (3.5, 0.45, low + (b % 2 == 0 ? 12 : 9))]) Note(Ch.Bass, t + at, len, key, 98);

                // guitar: down on the beat, up between
                int[] shape = [root < 52 ? root : root - 12, root < 52 ? root + 7 : root - 5, root < 52 ? root + 12 : root, (root < 52 ? root + 12 : root) + third, (root < 52 ? root + 12 : root) + 7];
                foreach (var (at, up, vel) in ((double, bool, int)[])[(0, false, 86), (1, false, 74), (1.5, true, 64), (2.5, true, 68), (3, false, 78), (3.5, true, 62)])
                    for (var s = 0; s < shape.Length; s++) { var k = up ? shape.Length - 1 - s : s; if (!up || k > 1) Note(Ch.Guitar, t + at + s * 0.018, 0.42, shape[k], vel - s * 2); }

                // piano: the "cha cha" between the beats
                int[] hand = [root < 55 ? root + 12 : root, (root < 55 ? root + 12 : root) + third, (root < 55 ? root + 12 : root) + 7];
                Note(Ch.Piano, t, 1.8, low + 12, 70);
                foreach (var at in (double[])[0.5, 1, 2.5, 3]) foreach (var k in hand) Note(Ch.Piano, t + at, 0.3, k, 72);

                if (strings) foreach (var k in (int[])[hand[0], hand[1] + (big ? 12 : 0), hand[2]]) Note(Ch.Strings, t, 3.95, k, big ? 74 : 60);
                if (brass && b % 2 == 0) foreach (var at in (double[])[0, 1.5]) foreach (var k in hand) Note(Ch.Brass, t + at, at == 0 ? 0.9 : 0.4, k, 92);

                // drums
                if (b == 0) Note(Ch.Drums, t, 1, 49, 104);
                else if (big && b % 4 == 0) Note(Ch.Drums, t, 1, 57, 98);
                foreach (var at in big ? (double[])[0, 1.5, 2, 3.5] : [0, 2, 2.5]) Note(Ch.Drums, t + at, 0.2, 36, 106);
                for (var i = 0; i < 8; i++)
                {
                    if (fill && i >= 5) break;
                    var ride = big && !fill;
                    Note(Ch.Drums, t + i / 2.0, 0.2, ride ? (i % 4 == 0 ? 53 : 51) : i == 7 ? 46 : 42, i % 2 == 0 ? 84 : 62);
                }
                Note(Ch.Drums, t + 1, 0.2, big ? 38 : 37, 102);
                if (!fill) Note(Ch.Drums, t + 3, 0.2, big ? 38 : 37, 104);
                else
                {
                    var run = b % 8 == 7 ? (int[])[38, 38, 50, 50, 47, 47, 43, 41] : [38, 48, 45, 43];
                    for (var i = 0; i < run.Length; i++) Note(Ch.Drums, t + (run.Length == 8 ? 2 : 3) + i * 0.25, 0.2, run[i], 92 + i * 3);
                }
                if (!percussion) continue;
                foreach (var (at, key, vel) in ((double, int, int)[])[(0, 62, 70), (0.5, 64, 60), (1, 62, 92), (1.5, 64, 60), (2, 62, 70), (2.5, 64, 62), (3, 63, 96), (3.5, 63, 92)]) Note(Ch.Drums, t + at, 0.2, key, vel);
                for (var i = 0; i < 4; i++) { Note(Ch.Drums, t + i, 0.2, i % 2 == 0 ? 81 : 80, 74); if (big) Note(Ch.Drums, t + i + 0.5, 0.2, 54, 70); else if (i % 2 == 0) Note(Ch.Drums, t + i, 0.2, 56, 60); }
            }
        }
        void Tune(Ch ch, double from, int velocity, params (double At, double Length, int Key)[] notes) { foreach (var n in notes) Note(ch, from + n.At, n.Length, n.Key, velocity); }

        // count in, then the song
        for (var i = 0; i < 4; i++) Note(Ch.Drums, i, 0.2, 31, 96);
        bar = 1;
        Text(4, "/♪ ♪ ♪");
        Tune(Ch.Sax, 4, 96, (0, 0.9, 67), (1, 0.4, 71), (1.5, 0.9, 74), (2.5, 0.4, 76), (3, 0.9, 74), (4, 1.4, 71), (5.5, 0.4, 69), (6, 1.6, 67), (8, 0.9, 72), (9, 0.4, 76), (9.5, 0.9, 79), (10.5, 0.4, 76), (11, 0.9, 74), (12, 2.4, 74), (14.5, 0.4, 72), (15, 0.4, 71), (15.5, 0.4, 69));
        Play([G, Em, C, D], false, false, true);
        Sing(Verse1, bar);
        foreach (var (at, a, b2, c) in ((double, int, int, int)[])[(6.5, 74, 76, 79), (14.5, 79, 76, 74), (22.5, 72, 74, 76)]) Tune(Ch.Accordion, bar * 4 + at, 82, (0, 0.4, a), (0.5, 0.4, b2), (1, 0.45, c));
        Play([G, Bm, Em, G, C, G, Am, D], false, false, false);
        Sing(Verse2, bar);
        foreach (var at in (double[])[6.5, 14.5, 22.5]) Tune(Ch.Sax, bar * 4 + at, 80, (0, 0.4, 67), (0.5, 0.4, 69), (1, 0.45, 71));
        Play([G, Bm, Em, G, C, G, Am, D], false, true, false);
        Sing(Chorus, bar);
        Play([G, D, Em, Bm, C, G, Am, D], true, true, true);
        Text(bar * 4 + 0.5, "/♪ ♪ ♪");
        Tune(Ch.Sax, bar * 4, 104, (0, 1.4, 76), (1.5, 0.4, 74), (2, 0.4, 71), (2.5, 1.3, 74), (4, 0.4, 72), (4.5, 0.4, 74), (5, 0.4, 76), (5.5, 1.4, 79), (7, 0.9, 76), (8, 1.4, 74), (9.5, 0.4, 71), (10, 0.4, 69), (10.5, 1.4, 67), (12, 0.4, 66), (12.5, 0.4, 69), (13, 0.4, 74), (13.5, 2.2, 78));
        Tune(Ch.Lead, bar * 4 + 16, 104, (0, 0.4, 64), (0.5, 0.4, 67), (1, 0.4, 69), (1.5, 1.4, 71), (3, 0.4, 74), (3.5, 0.4, 71), (4, 0.9, 72), (5, 0.4, 71), (5.5, 0.4, 69), (6, 1.8, 67), (8, 0.25, 62), (8.25, 0.25, 64), (8.5, 0.25, 66), (8.75, 0.25, 69), (9, 1.4, 74), (10.5, 0.4, 76), (11, 0.9, 74), (12, 0.4, 71), (12.5, 0.4, 74), (13, 2.6, 79));
        Play([Em, C, G, D, Em, C, D, G], true, true, false);
        Sing(Chorus, bar);
        Play([G, D, Em, Bm, C, G, Am, D], true, true, true);
        Sing(Chorus, bar, 67);
        Tune(Ch.Lead, bar * 4, 70, (0, 3.8, 55), (0, 3.8, 62), (4, 3.8, 57), (4, 3.8, 62), (8, 3.8, 59), (8, 3.8, 64), (12, 3.8, 59), (12, 3.8, 66), (16, 3.8, 60), (16, 3.8, 67), (20, 3.8, 59), (20, 3.8, 67), (24, 3.8, 57), (24, 3.8, 62), (28, 3.8, 55), (28, 3.8, 62));
        Play([G, D, Em, Bm, C, G, D, G], true, true, true);
        double end = bar * 4;
        foreach (var (at, chord) in ((double, (int Root, bool Minor))[])[(0, C), (2, D), (4, G)])
        {
            var len = at == 4 ? 4 : 1.8;
            int low = chord.Root > 52 ? chord.Root - 24 : chord.Root - 12, r = chord.Root < 55 ? chord.Root + 12 : chord.Root;
            Note(Ch.Bass, end + at, len, low, 108);
            foreach (var k in (int[])[r, r + 4, r + 7]) foreach (var ch in (Ch[])[Ch.Piano, Ch.Guitar, Ch.Strings, Ch.Brass]) Note(ch, end + at, len, k, 96);
            Note(Ch.Drums, end + at, 1, 36, 116);
            Note(Ch.Drums, end + at, 1, at == 4 ? 49 : 57, 112);
        }
        foreach (var (at, key) in ((double, int)[])[(1, 38), (1.5, 48), (3, 38), (3.25, 50), (3.5, 47), (3.75, 43)]) Note(Ch.Drums, end + at, 0.2, key, 104);
        return new SongData { Midi = Write(tracks) };
    }

    private static int HashCode(double beat, int key) => unchecked((int)((uint)(beat * 480) * 2654435761u) ^ key * 40503 * 7919);

    private static byte[] Write(Track[] tracks)
    {
        var file = new MemoryStream();
        void Number(int v, int bytes) { for (var i = bytes - 1; i >= 0; i--) file.WriteByte((byte)(v >> (i * 8))); }
        file.Write("MThd"u8); Number(6, 4); Number(1, 2); Number(tracks.Length, 2); Number(Beat, 2);
        foreach (var t in tracks)
        {
            var body = new MemoryStream();
            void Var(int v) { for (var s = 21; s > 0; s -= 7) if (v >> s != 0) body.WriteByte((byte)(v >> s & 127 | 128)); body.WriteByte((byte)(v & 127)); }
            var at = 0;
            foreach (var e in t.Events.OrderBy(e => e.Tick).ThenBy(e => e.Order)) { Var(e.Tick - at); at = e.Tick; body.Write(e.Data); }
            body.Write([0, 0xFF, 0x2F, 0]);
            file.Write("MTrk"u8); Number((int)body.Length, 4); body.WriteTo(file);
        }
        return file.ToArray();
    }
}
