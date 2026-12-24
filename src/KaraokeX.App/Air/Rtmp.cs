using System.Buffers;
using System.Buffers.Binary;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Text;

namespace KaraokeX.App.Air;

/// <summary>Where a broadcast goes, without the secret key that belongs to it.</summary>
internal sealed record AirServer(bool Secure, string Host, int Port, string App)
{
    public string Address => $"{(Secure ? "rtmps" : "rtmp")}://{Host}:{Port}/{App}";

    public static AirServer? Parse(string text)
    {
        if (!Uri.TryCreate(text.Trim(), UriKind.Absolute, out var u) || u.Scheme is not ("rtmp" or "rtmps") || u.Host.Length == 0 || u.UserInfo.Length > 0) return null;
        var secure = u.Scheme == "rtmps";
        return new AirServer(secure, u.IdnHost, u.Port > 0 ? u.Port : secure ? 443 : 1935, u.PathAndQuery.Trim('/'));
    }
}

/// <summary>Kind: unreachable, certificate, timeout, closed (the site hung up) or refused (it said no).</summary>
internal sealed class AirException(string kind, string detail) : Exception(detail) { public string Kind => kind; }

/// <summary>
/// One connection to a site that takes live video. The language is RTMP: a handshake, a few commands, then sound and
/// pictures with their times. Only what is needed for sending is here. The key never reaches the log.
/// </summary>
internal sealed class RtmpSession : IAsyncDisposable
{
    private const int LargeChunk = 4096, LongestAnswer = 1 << 20;
    private const int Control = 2, Commands = 3, Sound = 4, Pictures = 6; // numbers of the chunk streams
    private const byte ChunkSize = 1, Received = 3, UserControl = 4, Window = 5, Bandwidth = 6, SoundType = 8, PictureType = 9, DataType = 18, CommandType = 20;

    private readonly Stream _net;
    private readonly BufferedStream _in;
    private readonly AirServer _to;
    private readonly string _key;
    private readonly SemaphoreSlim _pen = new(1, 1);
    private readonly CancellationTokenSource _over = new();
    private readonly Dictionary<int, TaskCompletionSource<object?>> _answers = [];
    private readonly TaskCompletionSource _started = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private AirException? _why;
    private int _outChunk = 128, _inChunk = 128, _asked;
    private uint _stream, _window = 2_500_000;
    private long _heard, _told;

    private RtmpSession(Stream net, AirServer to, string key) { _net = net; _in = new BufferedStream(net, 8192); _to = to; _key = key; }

    /// <summary>Connects and starts the stream; afterwards the site waits for sound and pictures.</summary>
    /// <param name="check">For tests with a certificate of their own. Otherwise Windows decides.</param>
    public static async Task<RtmpSession> Open(AirServer to, string key, CancellationToken stop, RemoteCertificateValidationCallback? check = null)
    {
        Stream net = new NetworkStream(await Reach(to, stop), true);
        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
            limit.CancelAfter(15_000);
            try
            {
                if (to.Secure)
                {
                    var tls = new SslStream(net, false, check);
                    net = tls;
                    await tls.AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = to.Host }, limit.Token);
                }
                var s = new RtmpSession(net, to, key);
                await s.Begin(limit.Token);
                return s;
            }
            catch (OperationCanceledException) when (!stop.IsCancellationRequested) { throw new AirException("timeout", "no answer in time"); }
            catch (AuthenticationException e) { throw new AirException("certificate", e.Message); }
            catch (IOException e) { throw new AirException("closed", e.Message); }
        }
        catch { net.Dispose(); throw; }
    }

    private static async Task<Socket> Reach(AirServer to, CancellationToken stop)
    {
        IPAddress[] all;
        try { all = IPAddress.TryParse(to.Host, out var number) ? [number] : await Dns.GetHostAddressesAsync(to.Host, stop); }
        catch (SocketException e) { throw new AirException("unreachable", e.Message); }
        var last = "no address";
        // IPv4 first: in many homes IPv6 looks open and leads nowhere
        foreach (var a in all.OrderBy(a => a.AddressFamily == AddressFamily.InterNetwork ? 0 : 1).Take(4))
        {
            // a fixed buffer: Windows would otherwise hide seconds of video in it, and a slow line would be noticed too late
            var s = new Socket(a.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true, SendBufferSize = 384 << 10 };
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
            limit.CancelAfter(5000);
            try { await s.ConnectAsync(a, to.Port, limit.Token); return s; }
            catch (Exception e) { s.Dispose(); if (stop.IsCancellationRequested || e is not (SocketException or OperationCanceledException)) throw; last = e.Message; }
        }
        throw new AirException("unreachable", last);
    }

    private async Task Begin(CancellationToken stop)
    {
        var hello = new byte[1537];
        hello[0] = 3;
        RandomNumberGenerator.Fill(hello.AsSpan(9));
        await _net.WriteAsync(hello, stop);
        var theirs = new byte[1537];
        await _in.ReadExactlyAsync(theirs, stop);
        if (theirs[0] != 3) throw new AirException("closed", "this is not a server for live video");
        await _net.WriteAsync(theirs.AsMemory(1), stop);
        await _in.ReadExactlyAsync(theirs.AsMemory(1), stop);
        _ = Task.Run(Listen, CancellationToken.None);

        await Ask("connect", stop, new AmfObject(("app", _to.App), ("type", "nonprivate"), ("flashVer", "FMLE/3.0 (compatible; KaraokeX)"), ("swfUrl", _to.Address), ("tcUrl", _to.Address)));
        var size = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(size, LargeChunk);
        await Write(Control, ChunkSize, 0, 0, size, stop);
        _outChunk = LargeChunk;
        // old servers want the first two, the others do not mind them
        await Tell("releaseStream", 0, stop, null, _key);
        await Tell("FCPublish", 0, stop, null, _key);
        _stream = (uint)Convert.ToDouble(await Ask("createStream", stop, [null]) ?? 1.0);
        await Tell("publish", _stream, stop, null, _key, "live");
        // some servers begin without saying so
        if (await Task.WhenAny(_started.Task, Task.Delay(6000, stop)) == _started.Task) await _started.Task;
        stop.ThrowIfCancellationRequested();
        if (_over.IsCancellationRequested) throw Why();
    }

    private AirException Why() => _why ?? new AirException("closed", "the site closed the connection");

    // ---------------------------------------------------------------- sending

    public Task Describe(params (string Name, object? Value)[] facts) => Send(DataType, 0, Amf.Bytes("@setDataFrame", "onMetaData", new AmfMap(facts)));
    public Task SendSound(uint time, byte[] body) => Send(SoundType, time, body);
    public Task SendPicture(uint time, byte[] body) => Send(PictureType, time, body);

    private async Task Send(byte type, uint time, byte[] body)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(_over.Token);
        limit.CancelAfter(12_000);
        try { await Write(type == PictureType ? Pictures : Sound, type, time, _stream, body, limit.Token); }
        catch (OperationCanceledException) { throw _over.IsCancellationRequested ? Why() : new AirException("timeout", "nothing gets through any more"); }
        catch (Exception e) when (e is IOException or ObjectDisposedException) { throw _why ?? new AirException("closed", e.Message); }
    }

    private Task Tell(string command, uint stream, CancellationToken stop, params object?[] values) => Write(Commands, CommandType, 0, stream, Amf.Bytes([command, ++_asked, .. values]), stop);

    private async Task<object?> Ask(string command, CancellationToken stop, params object?[] values)
    {
        var answer = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_answers) _answers[_asked + 1] = answer;
        await Tell(command, 0, stop, values);
        if (_over.IsCancellationRequested) throw Why();
        return await answer.Task.WaitAsync(stop);
    }

    /// <summary>Writes one message, cut into chunks as the other side expects them.</summary>
    private async Task Write(int chunkStream, byte type, uint time, uint stream, ReadOnlyMemory<byte> body, CancellationToken stop)
    {
        var late = time >= 0xFFFFFF; // after four and a half hours the time needs a field of its own
        var b = ArrayPool<byte>.Shared.Rent(16 + body.Length + body.Length / _outChunk * 5);
        await _pen.WaitAsync(stop);
        try
        {
            var n = 0;
            b[n++] = (byte)chunkStream;
            Number24(b, ref n, late ? 0xFFFFFF : time);
            Number24(b, ref n, (uint)body.Length);
            b[n++] = type;
            BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(n), stream);
            n += 4;
            for (var at = 0; ;)
            {
                if (late) { BinaryPrimitives.WriteUInt32BigEndian(b.AsSpan(n), time); n += 4; }
                var part = Math.Min(_outChunk, body.Length - at);
                body.Span.Slice(at, part).CopyTo(b.AsSpan(n));
                n += part;
                if ((at += part) >= body.Length) break;
                b[n++] = (byte)(0xC0 | chunkStream);
            }
            await _net.WriteAsync(b.AsMemory(0, n), stop);
        }
        finally { _pen.Release(); ArrayPool<byte>.Shared.Return(b); }
    }

    private static void Number24(byte[] b, ref int n, uint v) { b[n++] = (byte)(v >> 16); b[n++] = (byte)(v >> 8); b[n++] = (byte)v; }

    // ---------------------------------------------------------------- listening

    private sealed class Incoming { public uint Time; public int Length, Got; public byte Type; public byte[] Body = []; }

    private async Task Listen()
    {
        try
        {
            var streams = new Dictionary<int, Incoming>();
            var b = new byte[16];
            async Task<int> Byte() { await _in.ReadExactlyAsync(b.AsMemory(0, 1), _over.Token); _heard++; return b[0]; }
            while (true)
            {
                var first = await Byte();
                var id = first & 63;
                if (id == 0) id = 64 + await Byte();
                else if (id == 1) { id = 64 + await Byte(); id += 256 * await Byte(); }
                if (!streams.TryGetValue(id, out var m)) { if (streams.Count > 64) throw new InvalidDataException("too many streams"); streams[id] = m = new Incoming(); }
                var size = (first >> 6) switch { 0 => 11, 1 => 7, 2 => 3, _ => 0 };
                if (size > 0)
                {
                    await _in.ReadExactlyAsync(b.AsMemory(0, size), _over.Token);
                    m.Time = (uint)(b[0] << 16 | b[1] << 8 | b[2]);
                    if (size > 3) { m.Length = b[3] << 16 | b[4] << 8 | b[5]; m.Type = b[6]; }
                    m.Got = 0;
                }
                if (m.Time == 0xFFFFFF) { await _in.ReadExactlyAsync(b.AsMemory(0, 4), _over.Token); size += 4; }
                if (m.Length > LongestAnswer) throw new InvalidDataException("an answer that is too long");
                if (m.Got == 0) m.Body = new byte[m.Length];
                var part = Math.Min(_inChunk, m.Length - m.Got);
                await _in.ReadExactlyAsync(m.Body.AsMemory(m.Got, part), _over.Token);
                m.Got += part;
                _heard += size + part;
                if (m.Got < m.Length) continue;
                m.Got = 0;
                await Hear(m.Type, m.Body);
                if (_heard - _told >= _window) { _told = _heard; await Write(Control, Received, 0, 0, Big((uint)_heard), _over.Token); }
            }
        }
        catch (Exception e) when (e is IOException or OperationCanceledException or ObjectDisposedException or InvalidDataException or SocketException) { End(new AirException("closed", e.Message)); }
        catch (Exception e) { Log.Error("live video answer", e); End(new AirException("closed", "an answer nobody understands")); }
    }

    private void End(AirException why)
    {
        _why ??= why;
        _started.TrySetException(_why);
        lock (_answers) { foreach (var a in _answers.Values) a.TrySetException(_why); _answers.Clear(); }
        _over.Cancel();
        // nobody may be waiting for these any more
        _ = _started.Task.Exception;
    }

    private static byte[] Big(uint v) { var b = new byte[4]; BinaryPrimitives.WriteUInt32BigEndian(b, v); return b; }

    private async Task Hear(byte type, byte[] body)
    {
        switch (type)
        {
            case ChunkSize when body.Length >= 4:
                _inChunk = Math.Clamp(BinaryPrimitives.ReadInt32BigEndian(body), 1, LongestAnswer);
                break;
            case UserControl when body.Length >= 6 && body[1] == 6: // are you still there?
                await Write(Control, UserControl, 0, 0, (byte[])[0, 7, .. body.AsSpan(2, 4)], _over.Token);
                break;
            case Window when body.Length >= 4:
                _window = Math.Max(1000, BinaryPrimitives.ReadUInt32BigEndian(body));
                break;
            case Bandwidth when body.Length >= 4:
                await Write(Control, Window, 0, 0, body.AsMemory(0, 4), _over.Token);
                break;
            case CommandType:
            case 17 when body.Length > 1:
                Answer(Amf.Read(type == 17 ? body.AsSpan(1) : body));
                break;
        }
    }

    private void Answer(List<object?> v)
    {
        if (v is not [string name, double number, ..]) return;
        var facts = v.OfType<Dictionary<string, object?>>().LastOrDefault();
        string Fact(string key) => facts?.GetValueOrDefault(key) as string ?? "";
        if (name is "_result" or "_error")
        {
            TaskCompletionSource<object?>? a;
            lock (_answers) _answers.Remove((int)number, out a);
            if (name == "_result") a?.TrySetResult(v.Count > 3 ? v[3] : null);
            else a?.TrySetException(new AirException("refused", Fact("code")));
        }
        else if (name == "onStatus")
        {
            var code = Fact("code");
            if (code == "NetStream.Publish.Start") _started.TrySetResult();
            else if (Fact("level") == "error" || code is "NetStream.Publish.BadName" or "NetStream.Publish.Denied" or "NetStream.Publish.Rejected") End(new AirException("refused", code));
            else Log.Write("live video: " + (code.Length > 80 ? code[..80] : code));
        }
        else if (name == "close") End(new AirException("closed", "the site ended the stream"));
    }

    /// <summary>Says goodbye, so that the site ends the broadcast now and not after a minute of silence.</summary>
    public async ValueTask DisposeAsync()
    {
        if (!_over.IsCancellationRequested)
        {
            using var limit = new CancellationTokenSource(1200);
            try
            {
                await Tell("FCUnpublish", 0, limit.Token, null, _key);
                await Tell("deleteStream", 0, limit.Token, null, _stream);
                await _net.FlushAsync(limit.Token);
                if (_net is SslStream tls) await tls.ShutdownAsync().WaitAsync(limit.Token);
            }
            catch (Exception e) when (e is IOException or OperationCanceledException or ObjectDisposedException or InvalidOperationException or TimeoutException) { }
        }
        End(new AirException("closed", "ended here"));
        await _net.DisposeAsync();
    }
}

/// <summary>An object of AMF0, the small language in which RTMP writes its commands.</summary>
internal sealed record AmfObject(params (string Name, object? Value)[] Items);
/// <summary>The same as a list with a length.</summary>
internal sealed record AmfMap(params (string Name, object? Value)[] Items);

internal static class Amf
{
    public static byte[] Bytes(params object?[] values)
    {
        var m = new MemoryStream();
        foreach (var v in values) Write(m, v);
        return m.ToArray();
    }

    private static void Write(MemoryStream m, object? v)
    {
        Span<byte> b = stackalloc byte[8];
        switch (v)
        {
            case null: m.WriteByte(5); break;
            case bool yes: m.WriteByte(1); m.WriteByte(yes ? (byte)1 : (byte)0); break;
            case string s: m.WriteByte(2); Name(m, s); break;
            case AmfObject o: m.WriteByte(3); Items(m, o.Items); break;
            case AmfMap o:
                m.WriteByte(8);
                BinaryPrimitives.WriteInt32BigEndian(b, o.Items.Length);
                m.Write(b[..4]);
                Items(m, o.Items);
                break;
            default:
                m.WriteByte(0);
                BinaryPrimitives.WriteDoubleBigEndian(b, Convert.ToDouble(v));
                m.Write(b);
                break;
        }
    }

    private static void Items(MemoryStream m, (string Name, object? Value)[] items)
    {
        foreach (var (name, value) in items) { Name(m, name); Write(m, value); }
        m.Write([0, 0, 9]);
    }

    private static void Name(MemoryStream m, string s)
    {
        var b = Encoding.UTF8.GetBytes(s);
        if (b.Length > ushort.MaxValue) throw new ArgumentException("too long");
        m.WriteByte((byte)(b.Length >> 8));
        m.WriteByte((byte)b.Length);
        m.Write(b);
    }

    /// <summary>Numbers, texts, yes and no, and objects; reading ends at anything else.</summary>
    public static List<object?> Read(ReadOnlySpan<byte> b)
    {
        var list = new List<object?>();
        try { while (b.Length > 0) list.Add(One(ref b, 0)); }
        catch (Exception e) when (e is ArgumentOutOfRangeException or InvalidDataException or IndexOutOfRangeException) { }
        return list;
    }

    private static object? One(ref ReadOnlySpan<byte> b, int depth)
    {
        if (depth > 8) throw new InvalidDataException();
        var kind = b[0];
        b = b[1..];
        switch (kind)
        {
            case 0: { var v = BinaryPrimitives.ReadDoubleBigEndian(b); b = b[8..]; return v; }
            case 1: { var v = b[0] != 0; b = b[1..]; return v; }
            case 2: return Text(ref b);
            case 3: return Object(ref b, depth);
            case 5 or 6: return null;
            case 8: b = b[4..]; return Object(ref b, depth);
            case 10:
                var n = BinaryPrimitives.ReadUInt32BigEndian(b);
                b = b[4..];
                var all = new List<object?>();
                for (var i = 0u; i < n && b.Length > 0; i++) all.Add(One(ref b, depth + 1));
                return all;
            case 11: b = b[10..]; return null; // a date
            case 12: { var length = BinaryPrimitives.ReadInt32BigEndian(b); var v = Encoding.UTF8.GetString(b.Slice(4, length)); b = b[(4 + length)..]; return v; }
            default: throw new InvalidDataException();
        }
    }

    private static string Text(ref ReadOnlySpan<byte> b)
    {
        var length = BinaryPrimitives.ReadUInt16BigEndian(b);
        var v = Encoding.UTF8.GetString(b.Slice(2, length));
        b = b[(2 + length)..];
        return v;
    }

    private static Dictionary<string, object?> Object(ref ReadOnlySpan<byte> b, int depth)
    {
        var o = new Dictionary<string, object?>();
        while (true)
        {
            var name = Text(ref b);
            if (name.Length == 0 && b[0] == 9) { b = b[1..]; return o; }
            o[name] = One(ref b, depth + 1);
        }
    }
}
