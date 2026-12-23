namespace KaraokeX.Core.Formats;

/// <summary>
/// Small zlib decoder. The framework's ZLibStream does not say how many input bytes a stream used,
/// and an .emk file is five zlib streams one after the other, so we need that number.
/// </summary>
public sealed class ZlibDecoder
{
    /// <summary>A song's blocks are far below this; anything larger is a damaged or hostile file.</summary>
    public const int MaxOutput = 32 * 1024 * 1024;

    private sealed class Huffman
    {
        private readonly ushort[] _fast = new ushort[512];
        private readonly int[] _firstCode = new int[16];
        private readonly int[] _maxCode = new int[18];
        private readonly int[] _firstSymbol = new int[16];
        private readonly byte[] _size = new byte[320];
        private readonly ushort[] _value = new ushort[320];

        public bool Build(ReadOnlySpan<byte> lengths)
        {
            Span<int> sizes = stackalloc int[17];
            Span<int> nextCode = stackalloc int[16];
            sizes.Clear();
            Array.Clear(_fast);
            Array.Clear(_size);
            foreach (var l in lengths) sizes[l]++;
            sizes[0] = 0;
            int code = 0, k = 0;
            for (var i = 1; i < 16; i++)
            {
                nextCode[i] = code;
                _firstCode[i] = code;
                _firstSymbol[i] = k;
                code += sizes[i];
                if (sizes[i] != 0 && code - 1 >= 1 << i) return false;
                _maxCode[i] = code << (16 - i);
                code <<= 1;
                k += sizes[i];
            }
            _maxCode[16] = 0x10000;
            for (var i = 0; i < lengths.Length; i++)
            {
                int s = lengths[i];
                if (s == 0) continue;
                var c = nextCode[s] - _firstCode[s] + _firstSymbol[s];
                _size[c] = (byte)s;
                _value[c] = (ushort)i;
                if (s <= 9)
                {
                    var j = Reverse(nextCode[s], s);
                    var entry = (ushort)((s << 9) | i);
                    while (j < 512) { _fast[j] = entry; j += 1 << s; }
                }
                nextCode[s]++;
            }
            return true;
        }

        private static int Reverse(int v, int bits)
        {
            var r = 0;
            for (var i = 0; i < bits; i++) { r = (r << 1) | (v & 1); v >>= 1; }
            return r;
        }

        public int Decode(ZlibDecoder d)
        {
            if (d._bitCount < 16) d.Fill();
            int entry = _fast[(int)(d._bits & 511)];
            if (entry != 0)
            {
                var n = entry >> 9;
                d._bits >>= n; d._bitCount -= n;
                return entry & 511;
            }
            var k = Reverse((int)(d._bits & 0xFFFF), 16);
            var s = 10;
            while (k >= _maxCode[s]) s++;
            if (s >= 16) return -1;
            var b = (k >> (16 - s)) - _firstCode[s] + _firstSymbol[s];
            if ((uint)b >= 320 || _size[b] != s) return -1;
            d._bits >>= s; d._bitCount -= s;
            return _value[b];
        }
    }

    private static readonly ushort[] LengthBase = [3, 4, 5, 6, 7, 8, 9, 10, 11, 13, 15, 17, 19, 23, 27, 31, 35, 43, 51, 59, 67, 83, 99, 115, 131, 163, 195, 227, 258, 0, 0];
    private static readonly byte[] LengthExtra = [0, 0, 0, 0, 0, 0, 0, 0, 1, 1, 1, 1, 2, 2, 2, 2, 3, 3, 3, 3, 4, 4, 4, 4, 5, 5, 5, 5, 0, 0, 0];
    private static readonly ushort[] DistBase = [1, 2, 3, 4, 5, 7, 9, 13, 17, 25, 33, 49, 65, 97, 129, 193, 257, 385, 513, 769, 1025, 1537, 2049, 3073, 4097, 6145, 8193, 12289, 16385, 24577, 0, 0];
    private static readonly byte[] DistExtra = [0, 0, 0, 0, 1, 1, 2, 2, 3, 3, 4, 4, 5, 5, 6, 6, 7, 7, 8, 8, 9, 9, 10, 10, 11, 11, 12, 12, 13, 13, 0, 0];
    private static readonly byte[] CodeOrder = [16, 17, 18, 0, 8, 7, 9, 6, 10, 5, 11, 4, 12, 3, 13, 2, 14, 1, 15];

    [ThreadStatic] private static ZlibDecoder? _shared;

    private readonly Huffman _literals = new(), _distances = new(), _codeLengths = new();
    private byte[] _src = [];
    private int _pos, _end, _overrun, _bitCount;
    private ulong _bits;
    private byte[] _out = new byte[64 * 1024];
    private int _outLen;

    /// <summary>Decodes one zlib stream that starts at <paramref name="offset"/>.</summary>
    /// <returns>The decoded bytes, or null when the data there is not a complete zlib stream.</returns>
    public static byte[]? TryDecode(byte[] source, int offset, out int consumed)
    {
        var d = _shared ??= new ZlibDecoder();
        return d.Run(source, offset, out consumed);
    }

    private byte[]? Run(byte[] source, int offset, out int consumed)
    {
        consumed = 0;
        if (offset + 6 > source.Length) return null;
        int cmf = source[offset], flg = source[offset + 1];
        if ((cmf & 15) != 8 || (cmf * 256 + flg) % 31 != 0 || (flg & 32) != 0) return null;

        _src = source; _pos = offset + 2; _end = source.Length;
        _overrun = 0; _bits = 0; _bitCount = 0; _outLen = 0;
        try
        {
            bool last;
            do
            {
                last = Take(1) == 1;
                var ok = Take(2) switch
                {
                    0 => Stored(),
                    1 => Fixed(),
                    2 => Dynamic(),
                    _ => false,
                };
                if (!ok || _overrun > 8) return null;
            } while (!last);

            // give whole unread bytes back, then the 4-byte checksum follows
            _pos -= _bitCount / 8;
            if (_pos + 4 > _end) return null;
            var want = (uint)(_src[_pos] << 24 | _src[_pos + 1] << 16 | _src[_pos + 2] << 8 | _src[_pos + 3]);
            if (want != Adler(_out.AsSpan(0, _outLen))) return null;
            consumed = _pos + 4 - offset;
            return _out.AsSpan(0, _outLen).ToArray();
        }
        finally { _src = []; }
    }

    private void Fill()
    {
        while (_bitCount <= 48)
        {
            if (_pos < _end) _bits |= (ulong)_src[_pos] << _bitCount;
            else _overrun++;
            _pos++;
            _bitCount += 8;
        }
    }

    private int Take(int n)
    {
        if (_bitCount < n) Fill();
        var v = (int)(_bits & ((1UL << n) - 1));
        _bits >>= n; _bitCount -= n;
        return v;
    }

    private bool Room(int extra)
    {
        var need = (long)_outLen + extra;
        if (need > MaxOutput) return false;
        if (need > _out.Length) Array.Resize(ref _out, (int)Math.Min(MaxOutput, Math.Max(need, _out.Length * 2L)));
        return true;
    }

    private bool Stored()
    {
        Take(_bitCount & 7);
        int len = Take(16), nlen = Take(16);
        if ((len ^ 0xFFFF) != nlen || !Room(len)) return false;
        while (len > 0 && _bitCount > 0) { _out[_outLen++] = (byte)Take(8); len--; }
        if (_pos + len > _end) return false;
        Array.Copy(_src, _pos, _out, _outLen, len);
        _pos += len; _outLen += len;
        return true;
    }

    private bool Fixed()
    {
        Span<byte> l = stackalloc byte[288];
        l[..144].Fill(8); l[144..256].Fill(9); l[256..280].Fill(7); l[280..].Fill(8);
        Span<byte> d = stackalloc byte[32];
        d.Fill(5);
        return _literals.Build(l) && _distances.Build(d) && Codes();
    }

    private bool Dynamic()
    {
        int hlit = Take(5) + 257, hdist = Take(5) + 1, hclen = Take(4) + 4;
        Span<byte> lengths = stackalloc byte[286 + 32 + 137];
        lengths.Clear();
        for (var i = 0; i < hclen; i++) lengths[CodeOrder[i]] = (byte)Take(3);
        if (!_codeLengths.Build(lengths[..19])) return false;
        lengths.Clear();
        int n = 0, total = hlit + hdist;
        while (n < total)
        {
            if (_overrun > 8) return false;
            var c = _codeLengths.Decode(this);
            if (c is < 0 or > 18) return false;
            if (c < 16) { lengths[n++] = (byte)c; continue; }
            byte fill = 0;
            int rep;
            if (c == 16)
            {
                if (n == 0) return false;
                rep = Take(2) + 3; fill = lengths[n - 1];
            }
            else rep = c == 17 ? Take(3) + 3 : Take(7) + 11;
            if (total - n < rep) return false;
            lengths.Slice(n, rep).Fill(fill);
            n += rep;
        }
        return _literals.Build(lengths[..hlit]) && _distances.Build(lengths.Slice(hlit, hdist)) && Codes();
    }

    private bool Codes()
    {
        while (true)
        {
            var sym = _literals.Decode(this);
            if (sym < 0 || _overrun > 8) return false;
            if (sym < 256)
            {
                if (_outLen == _out.Length && !Room(1)) return false;
                _out[_outLen++] = (byte)sym;
                continue;
            }
            if (sym == 256) return true;
            sym -= 257;
            if (sym >= 29) return false;
            int len = LengthBase[sym];
            if (LengthExtra[sym] != 0) len += Take(LengthExtra[sym]);
            var ds = _distances.Decode(this);
            if (ds is < 0 or >= 30) return false;
            int dist = DistBase[ds];
            if (DistExtra[ds] != 0) dist += Take(DistExtra[ds]);
            if (dist > _outLen || !Room(len)) return false;
            var from = _outLen - dist;
            var o = _out;
            if (dist >= len) Array.Copy(o, from, o, _outLen, len);
            else for (var i = 0; i < len; i++) o[_outLen + i] = o[from + i];
            _outLen += len;
        }
    }

    private static uint Adler(ReadOnlySpan<byte> data)
    {
        uint a = 1, b = 0;
        while (data.Length > 0)
        {
            var n = Math.Min(5552, data.Length);
            for (var i = 0; i < n; i++) { a += data[i]; b += a; }
            a %= 65521; b %= 65521;
            data = data[n..];
        }
        return (b << 16) | a;
    }
}
