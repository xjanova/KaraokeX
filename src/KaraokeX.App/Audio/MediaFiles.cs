using KaraokeX.Core.Play;
using NAudio.MediaFoundation;
using NAudio.Wave;

namespace KaraokeX.App.Audio;

/// <summary>Reads and writes compressed sound with the codecs that come with Windows.</summary>
internal static class MediaFiles
{
    /// <summary>Loads a short MP3 or similar into memory; null when Windows cannot read it.</summary>
    public static Clip? ReadClip(string path, int rate)
    {
        try
        {
            using var r = new MediaFoundationReader(path, new MediaFoundationReader.MediaFoundationReaderSettings { RequestFloatOutput = true });
            if (r.TotalTime.TotalSeconds > 60) return null;
            var samples = r.ToSampleProvider();
            var ch = samples.WaveFormat.Channels;
            var all = new List<float>();
            var buf = new float[48000];
            for (int n; (n = samples.Read(buf, 0, buf.Length)) > 0;) all.AddRange(buf.AsSpan(0, n));
            var frames = all.Count / ch;
            float[] left = new float[frames], right = new float[frames];
            for (var i = 0; i < frames; i++) { left[i] = all[i * ch]; right[i] = all[i * ch + Math.Min(1, ch - 1)]; }
            return new Clip(Clip.Resample(left, samples.WaveFormat.SampleRate, rate), Clip.Resample(right, samples.WaveFormat.SampleRate, rate));
        }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or IOException or InvalidOperationException or ArgumentException)
        {
            Log.Write($"cannot read {Path.GetFileName(path)}: {e.Message}");
            return null;
        }
    }

    public static void ToMp3(string wav, string mp3)
    {
        MediaFoundationApi.Startup();
        using var r = new WaveFileReader(wav);
        MediaFoundationEncoder.EncodeToMp3(r, mp3, 192_000);
    }
}
