using System.Buffers.Binary;

namespace KaraokeX.Core.Formats;

/// <summary>One MIDI message. <see cref="Time"/> is in seconds at the song's own tempo.</summary>
public readonly record struct MidiEvent(int Tick, double Time, byte Status, byte D1, byte D2, byte[]? SysEx)
{
    public int Channel => Status & 0x0F;
    public int Kind => Status & 0xF0;
    public bool IsNoteOn => Kind == 0x90 && D2 > 0;
    public bool IsNoteOff => Kind == 0x80 || (Kind == 0x90 && D2 == 0);
}

public readonly record struct TempoPoint(int Tick, double Time, int MicrosPerQuarter)
{
    public double Bpm => 60_000_000.0 / MicrosPerQuarter;
}

public readonly record struct MeterPoint(int Tick, int Beats, int Unit);

/// <summary>A piece of text in a track: 1 = text, 3 = name of the track, 5 = lyric.</summary>
public readonly record struct MidiText(int Tick, byte Type, int Track, byte[] Data);

/// <summary>A sounding note with its start and end already paired.</summary>
public readonly record struct NoteSpan(int Channel, int Key, int Velocity, double Start, double End, int StartTick, int Program);

/// <summary>A standard MIDI file, flattened to one time-ordered event list. Damaged tracks are read as far as they go.</summary>
public sealed class MidiSong
{
    public int Division { get; private init; } = 96;
    public MidiEvent[] Events { get; private init; } = [];
    public TempoPoint[] Tempo { get; private init; } = [];
    public MeterPoint[] Meter { get; private init; } = [];
    public double Duration { get; private init; }
    public List<MidiText> Texts { get; private init; } = [];

    private readonly record struct RawEvent(int Tick, byte Status, byte D1, byte D2, byte[]? SysEx);

    /// <exception cref="InvalidDataException">Not a MIDI file.</exception>
    public static MidiSong Parse(ReadOnlySpan<byte> b)
    {
        if (b.Length < 14 || !b.StartsWith("MThd"u8)) throw new InvalidDataException("Not a MIDI file.");
        int division = BinaryPrimitives.ReadInt16BigEndian(b[12..]);
        if (division <= 0) division = 480; // SMPTE time is not used by karaoke files

        var raw = new List<RawEvent>(16384);
        var tempo = new List<(int Tick, int Micros)>();
        var meter = new List<MeterPoint>();
        var texts = new List<MidiText>();
        var track = 0;
        var p = 8 + Math.Max(6, (int)Math.Min(1024, BinaryPrimitives.ReadUInt32BigEndian(b[4..])));
        while (p + 8 <= b.Length)
        {
            var isTrack = b.Slice(p, 4).SequenceEqual("MTrk"u8);
            if (!isTrack && b.Slice(p, 4).ContainsAnyExceptInRange((byte)' ', (byte)'~'))
            {
                // rubbish between the tracks: go on at the next one
                var next = b[p..].IndexOf("MTrk"u8);
                if (next < 0) break;
                p += next;
                continue;
            }
            var len = BinaryPrimitives.ReadUInt32BigEndian(b[(p + 4)..]);
            var start = p + 8;
            var end = (int)Math.Min(b.Length, start + (long)len);
            if (isTrack) ReadTrack(b[start..end], raw, tempo, meter, texts, track++);
            p = end;
        }

        // List.Sort is unstable, and the order inside one tick matters (program change before note)
        var order = new int[raw.Count];
        for (var i = 0; i < order.Length; i++) order[i] = i;
        Array.Sort(order, (x, y) => raw[x].Tick != raw[y].Tick ? raw[x].Tick.CompareTo(raw[y].Tick) : x.CompareTo(y));

        var points = BuildTempo(tempo, division);
        var events = new MidiEvent[raw.Count];
        var seg = 0;
        for (var i = 0; i < order.Length; i++)
        {
            var e = raw[order[i]];
            while (seg + 1 < points.Length && points[seg + 1].Tick <= e.Tick) seg++;
            events[i] = new MidiEvent(e.Tick, At(points[seg], e.Tick, division), e.Status, e.D1, e.D2, e.SysEx);
        }

        // some files leave a stray event hours after the music: the last note decides the length
        double lastNote = 0;
        for (var i = events.Length - 1; i >= 0; i--)
            if (events[i].IsNoteOn || events[i].IsNoteOff) { lastNote = events[i].Time; break; }
        // and some leave a few stray notes there: nobody should sit through minutes of silence for them
        var total = 0;
        foreach (ref readonly var e in events.AsSpan()) if (e.IsNoteOn) total++;
        int after = 0, few = Math.Max(4, total / 200), stray = Math.Max(4, total / 10), cut = events.Length;
        double later = double.NaN;
        for (var i = events.Length - 1; i >= 0 && after <= stray; i--)
        {
            if (!events[i].IsNoteOn) continue;
            if (after == 0 && lastNote > events[i].Time + 8) { lastNote = events[i].Time + 8; cut = i + 1; } // a key that was never let go
            if (later - events[i].Time > (after <= few ? 20 : 45)) { cut = i + 1; lastNote = events[i].Time + 4; }
            later = events[i].Time;
            after++;
        }
        if (cut < events.Length) events = Array.FindAll(events, e => e.Time <= lastNote);

        meter.Sort((x, y) => x.Tick.CompareTo(y.Tick));
        if (meter.Count == 0 || meter[0].Tick > 0) meter.Insert(0, new MeterPoint(0, 4, 4));
        return new MidiSong
        {
            Division = division,
            Events = events,
            Tempo = points,
            Meter = [.. meter],
            Duration = lastNote,
            Texts = texts,
        };
    }

    private static void ReadTrack(ReadOnlySpan<byte> t, List<RawEvent> raw, List<(int, int)> tempo, List<MeterPoint> meter, List<MidiText> texts, int track)
    {
        int p = 0, tick = 0;
        byte running = 0;
        while (p < t.Length)
        {
            tick = (int)Math.Min(int.MaxValue / 2, tick + (long)VarLen(t, ref p));
            if (p >= t.Length) return;
            var c = t[p];
            if (c == 0xFF)
            {
                if (p + 1 >= t.Length) return;
                var type = t[p + 1];
                p += 2;
                var len = VarLen(t, ref p);
                if (p + (long)len > t.Length) return;
                var d = t.Slice(p, len);
                p += len;
                if (type == 0x51 && len >= 3)
                {
                    var micros = d[0] << 16 | d[1] << 8 | d[2];
                    if (micros > 0) tempo.Add((tick, micros));
                }
                else if (type == 0x58 && len >= 2 && d[0] > 0) meter.Add(new MeterPoint(tick, d[0], 1 << Math.Min((int)d[1], 6)));
                else if (type is 1 or 3 or 5 && len is > 0 and < 2048) texts.Add(new MidiText(tick, type, track, d.ToArray()));
                else if (type == 0x2F) return;
            }
            else if (c is 0xF0 or 0xF7)
            {
                p++;
                var len = VarLen(t, ref p);
                if (p + (long)len > t.Length) return;
                raw.Add(new RawEvent(tick, 0xF0, 0, 0, t.Slice(p, len).ToArray()));
                p += len;
            }
            else
            {
                if ((c & 0x80) != 0) { running = c; p++; }
                if (running < 0x80 || running >= 0xF0) { p++; continue; }
                var kind = running & 0xF0;
                if (kind is 0xC0 or 0xD0)
                {
                    if (p >= t.Length) return;
                    raw.Add(new RawEvent(tick, running, (byte)(t[p++] & 127), 0, null));
                }
                else
                {
                    if (p + 1 >= t.Length) return;
                    raw.Add(new RawEvent(tick, running, (byte)(t[p] & 127), (byte)(t[p + 1] & 127), null));
                    p += 2;
                }
            }
        }
    }

    private static int VarLen(ReadOnlySpan<byte> t, ref int p)
    {
        var v = 0;
        for (var i = 0; i < 4 && p < t.Length; i++)
        {
            var c = t[p++];
            v = (v << 7) | (c & 127);
            if (c < 128) break;
        }
        return v;
    }

    private static TempoPoint[] BuildTempo(List<(int Tick, int Micros)> tempo, int division)
    {
        tempo.Sort((x, y) => x.Tick.CompareTo(y.Tick));
        var points = new List<TempoPoint>(tempo.Count + 1);
        if (tempo.Count == 0 || tempo[0].Tick > 0) points.Add(new TempoPoint(0, 0, 500_000));
        foreach (var (tick, micros) in tempo)
        {
            var time = points.Count == 0 ? 0 : At(points[^1], tick, division);
            if (points.Count > 0 && points[^1].Tick == tick) points[^1] = new TempoPoint(tick, time, micros);
            else points.Add(new TempoPoint(tick, time, micros));
        }
        return [.. points];
    }

    private static double At(in TempoPoint p, double tick, int division) =>
        p.Time + (tick - p.Tick) * p.MicrosPerQuarter / (division * 1_000_000.0);

    public double TickToTime(double tick)
    {
        int lo = 0, hi = Tempo.Length - 1;
        while (lo < hi)
        {
            var mid = (lo + hi + 1) / 2;
            if (Tempo[mid].Tick <= tick) lo = mid; else hi = mid - 1;
        }
        return At(Tempo[lo], tick, Division);
    }

    public double TimeToTick(double time)
    {
        int lo = 0, hi = Tempo.Length - 1;
        while (lo < hi)
        {
            var mid = (lo + hi + 1) / 2;
            if (Tempo[mid].Time <= time) lo = mid; else hi = mid - 1;
        }
        return Tempo[lo].Tick + (time - Tempo[lo].Time) * Division * 1_000_000.0 / Tempo[lo].MicrosPerQuarter;
    }

    /// <summary>The tempo that lasts longest: the first tempo event is often a dummy value for the count-in.</summary>
    public double MainBpm()
    {
        var weight = new Dictionary<int, double>();
        for (var i = 0; i < Tempo.Length; i++)
        {
            var end = i + 1 < Tempo.Length ? Tempo[i + 1].Time : Duration;
            var bpm = (int)Math.Round(Tempo[i].Bpm);
            weight[bpm] = weight.GetValueOrDefault(bpm) + Math.Max(0, end - Tempo[i].Time);
        }
        return weight.Count == 0 ? 120 : weight.MaxBy(x => x.Value).Key;
    }

    /// <summary>Beat times for the whole song; true marks the first beat of a bar.</summary>
    public List<(double Time, bool Bar)> Beats()
    {
        var list = new List<(double, bool)>();
        var endTick = TimeToTick(Duration);
        for (var m = 0; m < Meter.Length; m++)
        {
            var step = Division * 4.0 / Meter[m].Unit;
            var stop = m + 1 < Meter.Length ? Meter[m + 1].Tick : endTick;
            var beat = 0;
            for (double t = Meter[m].Tick; t < stop && list.Count < 20000; t += step, beat++)
                list.Add((TickToTime(t), beat % Meter[m].Beats == 0));
        }
        return list;
    }

    /// <summary>All notes with their length and the program that was active when they started.</summary>
    public List<NoteSpan> Notes()
    {
        var result = new List<NoteSpan>(Events.Length / 2);
        var open = new Dictionary<int, List<int>>();
        var program = new int[16];
        foreach (ref readonly var e in Events.AsSpan())
        {
            if (e.Kind == 0xC0) program[e.Channel] = e.D1;
            else if (e.IsNoteOn)
            {
                var k = e.Channel << 7 | e.D1;
                if (!open.TryGetValue(k, out var stack)) open[k] = stack = new List<int>(2);
                stack.Add(result.Count);
                result.Add(new NoteSpan(e.Channel, e.D1, e.D2, e.Time, -1, e.Tick, program[e.Channel]));
            }
            else if (e.IsNoteOff && open.TryGetValue(e.Channel << 7 | e.D1, out var stack) && stack.Count > 0)
            {
                var i = stack[0];
                stack.RemoveAt(0);
                result[i] = result[i] with { End = e.Time };
            }
        }
        for (var i = 0; i < result.Count; i++)
            if (result[i].End < 0) result[i] = result[i] with { End = Math.Min(Duration, result[i].Start + 1) };
        return result;
    }
}
