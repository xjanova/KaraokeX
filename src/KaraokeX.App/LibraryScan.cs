using System.Diagnostics;
using KaraokeX.Core.Library;
using KaraokeX.Core.Play;

namespace KaraokeX.App;

/// <summary>
/// Reads every song file once, quietly, so that broken files disappear from the list and the best
/// recording of a song is offered first. Rests while somebody sings.
/// </summary>
internal sealed class LibraryScan(SongLibrary library, Func<bool> busy, Action<int, int, int> progress) : IDisposable
{
    private readonly CancellationTokenSource _stop = new();
    private readonly List<Thread> _threads = [];
    private int _next, _done, _bad, _left;
    private Song[] _work = [];

    public void Start()
    {
        _work = [.. library.Songs.Where(s => s.Analysis.Checked == 0)];
        if (_work.Length == 0) return;
        _left = Environment.ProcessorCount >= 8 ? 2 : 1;
        // Not a low priority: when memory is tidied up, every thread waits for this one to reach a safe place, the
        // sound included, and on a busy PC a low priority thread may take a second to get there. It rests instead.
        for (var i = _left; i > 0; i--) _threads.Add(new Thread(Run) { IsBackground = true, Name = "library check" });
        foreach (var t in _threads) t.Start();
    }

    private void Run()
    {
        try
        {
            var began = Stopwatch.GetTimestamp();
            while (!_stop.IsCancellationRequested)
            {
                while (busy() && !_stop.IsCancellationRequested) _stop.Token.WaitHandle.WaitOne(700);
                var i = Interlocked.Increment(ref _next) - 1;
                if (i >= _work.Length || _stop.IsCancellationRequested) break;
                var song = _work[i];
                SongFacts facts;
                try { facts = PreparedSong.Load(library.FullPath(song)).Facts(); }
                catch (Exception e) when (e is IOException and not EndOfStreamException or UnauthorizedAccessException) { continue; } // the drive may be gone: try again next time
                catch (Exception) { facts = new SongFacts { Checked = 2 }; Interlocked.Increment(ref _bad); } // whatever is wrong inside one file must not stop the others
                library.SetFacts(song, facts);
                var n = Interlocked.Increment(ref _done);
                if (n % 400 == 0) progress(n, _work.Length, _bad);
                if (n % 4000 == 0) Save();
                var worked = Stopwatch.GetElapsedTime(began).TotalMilliseconds;
                if (worked < 40) continue;
                _stop.Token.WaitHandle.WaitOne(Math.Clamp((int)worked / 2, 15, 60));
                began = Stopwatch.GetTimestamp();
            }
        }
        catch (ObjectDisposedException) { }
        if (Interlocked.Decrement(ref _left) == 0) { Save(); progress(_done, _work.Length, _bad); }
    }

    private void Save()
    {
        try { library.SaveFacts(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Error("library check save", e); }
    }

    public void Dispose()
    {
        _stop.Cancel();
        foreach (var t in _threads) t.Join(1500);
    }
}
