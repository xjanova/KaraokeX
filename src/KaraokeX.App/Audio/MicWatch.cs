namespace KaraokeX.App.Audio;

/// <summary>
/// Notices a microphone that is open but sends nothing at all. A working one always carries a little noise;
/// exact silence means it is muted, or that its driver sends no sound past its own effects. Tells the two apart
/// by trying the plain mode as well, and remembers which devices need it.
/// </summary>
internal sealed class MicWatch
{
    public enum Step { Stay, OpenPlain, OpenRaw }

    /// <summary>-120 dB, far below the noise of any real input.</summary>
    private const float Nothing = 1e-6f;
    private readonly HashSet<string> _plainOnly = [];
    private string _id = "";
    private bool _raw, _chosenPlain, _proving, _heard;
    private long _dead;

    /// <summary>Nothing has arrived for long enough to tell the user.</summary>
    public bool Silent { get; private set; }

    public bool NeedsPlain(string id) => _plainOnly.Contains(id);

    /// <param name="raw">The stream really skips the effects of the driver.</param>
    /// <param name="step">Why it was opened: Stay = by the user or by Windows, otherwise what this class asked for.</param>
    public void Opened(string id, bool raw, Step step)
    {
        _id = id;
        _raw = raw;
        _chosenPlain = step == Step.OpenPlain;
        _proving = step == Step.OpenRaw;
        _heard = false;
        _dead = 0;
        if (step == Step.Stay) Silent = false;
    }

    public Step Hear(float peak, int frames)
    {
        if (peak > Nothing)
        {
            _dead = 0;
            Silent = false;
            if (_heard) return Step.Stay;
            _heard = true;
            // it was only switched off: go back to the mode that does not touch the voice, and see whether that one lives too
            return _chosenPlain && !_plainOnly.Contains(_id) ? Step.OpenRaw : Step.Stay;
        }
        _dead += frames;
        if (!_heard && _raw && _dead > AudioEngine.Rate * 3 / 2)
        {
            if (_proving) _plainOnly.Add(_id);
            return Step.OpenPlain;
        }
        // some drivers cut the noise between two lines of a song to exact silence, so a microphone that worked gets more time
        if (_dead > AudioEngine.Rate * (_heard ? 20L : 3L) / 2) Silent = true;
        return Step.Stay;
    }
}
