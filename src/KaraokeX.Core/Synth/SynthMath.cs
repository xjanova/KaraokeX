using System.Runtime.CompilerServices;

namespace KaraokeX.Core.Synth;

internal static class SynthMath
{
    /// <summary>One render block. Envelopes and LFOs move once per block; amplitude is smoothed inside it.</summary>
    public const int Block = 64;

    private static readonly float[] CentTable = MakeCents();
    private static readonly float[] DecibelTable = MakeDecibels();
    public static readonly float[] Concave = new float[128];
    public static readonly float[] Convex = new float[128];

    static SynthMath()
    {
        Convex[127] = 1;
        Concave[127] = 1;
        for (var i = 1; i < 127; i++)
        {
            var x = (float)(-20.0 / 96.0 * Math.Log10(i * i / (127.0 * 127.0)));
            Convex[i] = Math.Clamp(1 - x, 0, 1);
            Concave[127 - i] = Math.Clamp(x, 0, 1);
        }
    }

    private static float[] MakeCents()
    {
        var t = new float[1200];
        for (var i = 0; i < t.Length; i++) t[i] = (float)Math.Pow(2, i / 1200.0);
        return t;
    }

    private static float[] MakeDecibels()
    {
        var t = new float[1441];
        for (var i = 0; i < t.Length; i++) t[i] = (float)Math.Pow(10, -i / 200.0);
        return t;
    }

    /// <summary>2^(cents/1200)</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float Cents(float cents)
    {
        cents = Math.Clamp(cents, -30000f, 30000f);
        var oct = (int)MathF.Floor(cents / 1200f);
        var rest = cents - oct * 1200f;
        var i = (int)rest;
        if (i > 1199) i = 1199;
        var v = CentTable[i] * (1f + (rest - i) * 0.00057778951f);
        return oct >= 0 ? v * (1L << oct) : v / (1L << -oct);
    }

    /// <summary>Attenuation in centibels (0..1440) to a gain factor.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float Centibels(float cb)
    {
        if (cb <= 0) return 1;
        if (cb >= 1440) return 0;
        var i = (int)cb;
        return DecibelTable[i] + (DecibelTable[i + 1] - DecibelTable[i]) * (cb - i);
    }

    public static float Seconds(float timecents) => timecents <= -32768 ? 0 : Cents(timecents);

    /// <summary>Absolute cents (8.176 Hz = 0) to Hz.</summary>
    public static float Hertz(float cents) => 8.1757989f * Cents(cents);

    public static float Gain(float decibels) => MathF.Pow(10, decibels / 20f);
}
