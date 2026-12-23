using KaraokeX.Core.Formats;
using KaraokeX.Core.Synth;

namespace KaraokeX.Core.Play;

/// <summary>Feeds a song into the synthesizer. Used by one thread at a time.</summary>
public sealed class Sequencer(Synthesizer synth)
{
    private MidiSong? _song;
    private int _next;
    private int _tailBlocks;

    /// <summary>Song position in seconds at the song's own tempo.</summary>
    public double Time { get; private set; }
    /// <summary>1 = as written. Pitch does not change.</summary>
    public volatile float TempoRatio = 1;
    public bool Finished { get; private set; } = true;
    public MidiSong? Song => _song;

    public void Load(MidiSong? song)
    {
        synth.Reset();
        _song = song;
        _next = 0;
        _tailBlocks = 0;
        Time = 0;
        Finished = song is null;
    }

    /// <summary>Jumps to a place and brings every controller to the value it has there.</summary>
    public void Seek(double time)
    {
        if (_song is null) return;
        time = Math.Clamp(time, 0, _song.Duration);
        synth.Reset();
        _next = 0;
        _tailBlocks = 0;
        var ev = _song.Events;
        while (_next < ev.Length && ev[_next].Time < time)
        {
            ref readonly var e = ref ev[_next++];
            if (e.SysEx is not null) synth.SysEx(e.SysEx);
            else if (e.Kind is not (0x80 or 0x90 or 0xA0)) synth.Send(e.Status, e.D1, e.D2);
        }
        Time = time;
        Finished = false;
    }

    /// <summary>Plays one block.</summary>
    public void Render(Span<float> left, Span<float> right)
    {
        if (_song is not null && !Finished)
        {
            var step = Synthesizer.BlockSize / (double)synth.SampleRate * TempoRatio;
            var due = Time + step * 0.5;
            var ev = _song.Events;
            while (_next < ev.Length && ev[_next].Time <= due)
            {
                ref readonly var e = ref ev[_next++];
                if (e.SysEx is not null) synth.SysEx(e.SysEx);
                else synth.Send(e.Status, e.D1, e.D2);
            }
            Time += step;
            if (Time > _song.Duration)
            {
                // let the last notes ring, but never wait for a note that hangs
                _tailBlocks++;
                var seconds = _tailBlocks * Synthesizer.BlockSize / (double)synth.SampleRate;
                if (seconds > 0.6 && synth.ActiveVoices == 0 || seconds > 4) { Finished = true; synth.AllNotesFade(); }
            }
        }
        synth.Render(left, right);
    }
}
