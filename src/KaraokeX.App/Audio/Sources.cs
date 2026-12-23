using System.Runtime.InteropServices;
using KaraokeX.Core.Play;
using KaraokeX.Core.Synth;

namespace KaraokeX.App.Audio;

/// <summary>Something that plays along a time line: a song or a recording.</summary>
internal interface ISoundSource : IDisposable
{
    double Time { get; }
    /// <summary>Song seconds per real second.</summary>
    double Speed { get; }
    bool Finished { get; }
    void Render(Span<float> left, Span<float> right);
    void Seek(double time);
}

internal sealed class SongSource(Sequencer sequencer) : ISoundSource
{
    /// <summary>Brings songs to the same loudness.</summary>
    public volatile float Level = 1;
    private float _level = -1;

    public double Time => sequencer.Time;
    public double Speed => sequencer.TempoRatio;
    public bool Finished => sequencer.Finished;
    public void Seek(double time) => sequencer.Seek(time);

    public void Render(Span<float> left, Span<float> right)
    {
        sequencer.Render(left, right);
        if (_level < 0) _level = Level;
        var step = Math.Clamp(Level - _level, -0.004f, 0.004f) / left.Length;
        for (var i = 0; i < left.Length; i++) { _level += step; left[i] *= _level; right[i] *= _level; }
    }

    public void Dispose() { }
}

/// <summary>Plays back a recording this program made (16-bit stereo, 48 kHz).</summary>
internal sealed class RecordingSource : ISoundSource
{
    private readonly FileStream _file;
    private readonly byte[] _buf = new byte[Synthesizer.BlockSize * 4];
    private readonly long _frames;
    private long _at;

    public RecordingSource(string path)
    {
        _file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1 << 16, FileOptions.SequentialScan);
        _frames = Math.Max(0, (_file.Length - 44) / 4);
        _file.Position = Math.Min(44, _file.Length);
    }

    public double Duration => _frames / (double)AudioEngine.Rate;
    public double Time => _at / (double)AudioEngine.Rate;
    public double Speed => 1;
    public bool Finished => _at >= _frames;

    public void Seek(double time)
    {
        _at = Math.Clamp((long)(time * AudioEngine.Rate), 0, _frames);
        _file.Position = 44 + _at * 4;
    }

    public void Render(Span<float> left, Span<float> right)
    {
        var got = _file.ReadAtLeast(_buf, _buf.Length, false) / 4;
        var s = MemoryMarshal.Cast<byte, short>(_buf.AsSpan(0, got * 4));
        left.Clear(); right.Clear();
        for (var i = 0; i < got; i++) { left[i] = s[i * 2] / 32768f; right[i] = s[i * 2 + 1] / 32768f; }
        _at = got < left.Length ? _frames : _at + got;
    }

    public void Dispose() => _file.Dispose();
}
