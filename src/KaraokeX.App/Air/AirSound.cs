using System.Runtime.InteropServices;
using KaraokeX.App.Audio;
using NAudio.MediaFoundation;

namespace KaraokeX.App.Air;

/// <summary>
/// Takes the finished sound from the audio thread and turns it into AAC on a thread of its own. Every piece carries
/// the moment at which it is heard in the room, so that the words in the picture fit the voice.
/// </summary>
internal sealed class AirSound : IDisposable
{
    public const int Bitrate = 128_000;
    private const int Size = 1 << 17, Mask = Size - 1, Notes = 1 << 10; // 2.7 seconds
    private const long Tear = 800_000; // 80 ms, in the 100-nanosecond units of the audio clock

    private struct Note { public long At; public int Count; }
    private readonly float[] _l = new float[Size], _r = new float[Size];
    private readonly Note[] _notes = new Note[Notes];
    private long _write, _read, _noteWrite, _noteRead;
    private readonly AutoResetEvent _wake = new(false);
    private readonly Thread _thread;
    private readonly Action<long, byte[]> _out;
    private readonly Action<Exception> _failed;
    private volatile bool _stop;

    /// <param name="ready">Called for every piece of AAC: the moment it is heard, and the piece.</param>
    public AirSound(Action<long, byte[]> ready, Action<Exception> failed)
    {
        _out = ready;
        _failed = failed;
        _thread = new Thread(Loop) { IsBackground = true, Name = "air sound" };
        _thread.SetApartmentState(ApartmentState.MTA);
        _thread.Start();
    }

    /// <summary>Called by the audio thread. Never waits.</summary>
    public void Add(ReadOnlySpan<float> left, ReadOnlySpan<float> right, long at)
    {
        var w = _write;
        if (w + left.Length - Volatile.Read(ref _read) > Size || _noteWrite - Volatile.Read(ref _noteRead) >= Notes) return;
        for (var i = 0; i < left.Length; i++) { var k = (int)(w + i) & Mask; _l[k] = left[i]; _r[k] = right[i]; }
        _write = w + left.Length;
        _notes[_noteWrite & (Notes - 1)] = new Note { At = at, Count = left.Length };
        Volatile.Write(ref _noteWrite, _noteWrite + 1);
        _wake.Set();
    }

    private void Loop()
    {
        try
        {
            using var aac = new AacEncoder(AudioEngine.Rate, Bitrate);
            var pcm = new short[AacEncoder.Frame * 2];
            int n = 0;
            long samples = 0, start = 0;
            double off = 0;
            var first = true;

            void Put(short l, short r)
            {
                pcm[n++] = l;
                pcm[n++] = r;
                samples++;
                if (n < pcm.Length) return;
                n = 0;
                aac.Encode(pcm, (frame, body) => _out(start + (long)((frame * (long)AacEncoder.Frame - AacEncoder.Delay) * 10_000_000.0 / AudioEngine.Rate), body));
            }

            while (!_stop)
            {
                _wake.WaitOne(200);
                while (!_stop && _noteRead < Volatile.Read(ref _noteWrite))
                {
                    var note = _notes[_noteRead & (Notes - 1)];
                    if (first) { first = false; start = note.At; }
                    var late = note.At - (start + samples * 10_000_000 / AudioEngine.Rate);
                    if (late > Tear)
                    {
                        // the speakers were changed or stood still: fill the hole, or everything after it would come too early
                        for (var k = Math.Min(late, 100_000_000) * AudioEngine.Rate / 10_000_000; k > 0; k--) Put(0, 0);
                        off = 0;
                    }
                    if (late >= -Tear)
                    {
                        // the clock of the sound card and the clock of the PC drift apart; follow so slowly that nobody hears it
                        off += (Math.Min(late, Tear) - off) * 0.004;
                        start += (long)Math.Clamp(off, -200, 200);
                        for (var i = 0; i < note.Count; i++) { var k = (int)(_read + i) & Mask; Put(Short(_l[k]), Short(_r[k])); }
                    }
                    Volatile.Write(ref _read, _read + note.Count);
                    Volatile.Write(ref _noteRead, _noteRead + 1);
                }
            }
        }
        catch (Exception e) { Log.Error("air sound", e); if (!_stop) _failed(e); }
    }

    private static short Short(float v) => (short)Math.Clamp(v * 32767f, -32768f, 32767f);

    public void Dispose() { _stop = true; _wake.Set(); _thread.Join(1000); }
}

/// <summary>The AAC encoder of Windows.</summary>
internal sealed class AacEncoder : IDisposable
{
    /// <summary>Samples in one piece, and how many the encoder puts in front of the first one.</summary>
    public const int Frame = 1024, Delay = 1024;
    private const int NeedMore = unchecked((int)0xC00D6D72);
    private static readonly Guid Class = new("93AF0C51-2275-45d2-A35B-F2BA21CAED00");
    private static readonly Guid Payload = new("bfbabe79-7434-4d1c-94f0-72a3b9e17188"), Bytes = new("1aab75c8-cfef-451c-ab95-ac034b8e1731"), Align = new("322de230-9eeb-43bd-ab7a-ff412251541d");

    private readonly IMFTransform _mft;
    private readonly int _outSize;
    private long _in, _made;

    /// <summary>What a player has to know first: AAC LC, 48 kHz, stereo.</summary>
    public static readonly byte[] Head = [0x11, 0x90];

    public AacEncoder(int rate, int bitrate)
    {
        MediaFoundationApi.Startup();
        var type = Type.GetTypeFromCLSID(Class, true)!;
        _mft = (IMFTransform)Activator.CreateInstance(type)!;
        var from = new MediaType(new NAudio.Wave.WaveFormat(rate, 16, 2));
        _mft.SetInputType(0, from.MediaFoundationObject, 0);
        var to = new MediaType { MajorType = MediaTypes.MFMediaType_Audio, SubType = AudioSubtypes.MFAudioFormat_AAC, SampleRate = rate, ChannelCount = 2, BitsPerSample = 16 };
        to.SetUInt32(Bytes, bitrate / 8);
        to.SetUInt32(Align, 1);
        to.SetUInt32(Payload, 0);
        _mft.SetOutputType(0, to.MediaFoundationObject, 0);
        _mft.GetOutputStreamInfo(0, out var info);
        _outSize = Math.Max(info.cbSize, 8192);
        _mft.ProcessMessage(MFT_MESSAGE_TYPE.MFT_MESSAGE_NOTIFY_BEGIN_STREAMING, 0);
        _mft.ProcessMessage(MFT_MESSAGE_TYPE.MFT_MESSAGE_NOTIFY_START_OF_STREAM, 0);
    }

    public void Encode(short[] pcm, Action<long, byte[]> made)
    {
        var bytes = pcm.Length * 2;
        var buffer = MediaFoundationApi.CreateMemoryBuffer(bytes);
        var sample = MediaFoundationApi.CreateSample();
        try
        {
            buffer.Lock(out var p, out _, out _);
            Marshal.Copy(pcm, 0, p, pcm.Length);
            buffer.Unlock();
            buffer.SetCurrentLength(bytes);
            sample.AddBuffer(buffer);
            sample.SetSampleTime(_in * 10_000_000 / AudioEngine.Rate);
            sample.SetSampleDuration(pcm.Length / 2 * 10_000_000L / AudioEngine.Rate);
            _in += pcm.Length / 2;
            _mft.ProcessInput(0, sample, 0);
        }
        finally { Marshal.ReleaseComObject(sample); Marshal.ReleaseComObject(buffer); }
        while (Take() is { } piece) made(_made++, piece);
    }

    private byte[]? Take()
    {
        var buffer = MediaFoundationApi.CreateMemoryBuffer(_outSize);
        var sample = MediaFoundationApi.CreateSample();
        try
        {
            sample.AddBuffer(buffer);
            var box = new MFT_OUTPUT_DATA_BUFFER[] { new() { pSample = sample } };
            var result = _mft.ProcessOutput(0, 1, box, out _);
            if (result == NeedMore) return null;
            Marshal.ThrowExceptionForHR(result);
            buffer.Lock(out var p, out _, out var length);
            var piece = new byte[length];
            Marshal.Copy(p, piece, 0, length);
            buffer.Unlock();
            return piece;
        }
        finally { Marshal.ReleaseComObject(sample); Marshal.ReleaseComObject(buffer); }
    }

    public void Dispose() => Marshal.ReleaseComObject(_mft);
}
