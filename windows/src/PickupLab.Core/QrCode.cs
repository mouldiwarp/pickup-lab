// QR codes for labels and certificates (the Mac app uses Core Image). ISO/IEC 18004: UTF-8 text in byte mode, medium error
// correction, versions 1 to 10. That's 213 bytes, which is what PickupLabel.QrText keeps to.
using System.Text;

namespace PickupLab.Core;

/// The dark squares of a QR code, without its quiet border.
public sealed class QrCode
{
    public int Size { get; }
    readonly bool[,] _dark;
    /// Squares that belong to the code's frame, which masks leave alone.
    readonly bool[,] _fixed;
    public bool this[int row, int column] => _dark[row, column];

    // Per version from 1: error correction bytes per block, blocks, data bytes in all, and alignment mark positions.
    static readonly int[] EcPerBlock = [10, 16, 26, 18, 24, 16, 18, 22, 22, 26];
    static readonly int[] Blocks = [1, 1, 1, 2, 2, 4, 4, 4, 5, 5];
    static readonly int[] DataBytes = [16, 28, 44, 64, 86, 108, 124, 154, 182, 216];
    static readonly int[][] Marks = [[], [6, 18], [6, 22], [6, 26], [6, 30], [6, 34], [6, 22, 38], [6, 24, 42], [6, 26, 46], [6, 28, 50]];

    /// Null when the text is too long.
    public static QrCode? Encode(string text)
    {
        var codes = Enumerable.Range(0, 8).Select(m => Encode(text, m)).ToList();
        return codes[0] is null ? null : codes.MinBy(c => c!.Penalty());
    }

    internal static QrCode? Encode(string text, int mask)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        for (var v = 1; v <= 10; v++)
            if (4 + (v < 10 ? 8 : 16) + bytes.Length * 8 <= DataBytes[v - 1] * 8) return new QrCode(bytes, v, mask);
        return null;
    }

    QrCode(byte[] text, int version, int mask)
    {
        Size = 17 + 4 * version;
        _dark = new bool[Size, Size];
        _fixed = new bool[Size, Size];
        DrawFrame(version, mask);
        DrawData(Codewords(text, version), mask);
    }

    // MARK: Data

    static byte[] Codewords(byte[] text, int version)
    {
        var bits = new List<bool>();
        void Add(int value, int n) { for (var i = n - 1; i >= 0; i--) bits.Add((value >> i & 1) == 1); }
        var room = DataBytes[version - 1];
        Add(4, 4); // byte mode
        Add(text.Length, version < 10 ? 8 : 16);
        foreach (var b in text) Add(b, 8);
        Add(0, Math.Min(4, room * 8 - bits.Count));
        Add(0, (8 - bits.Count % 8) % 8);
        for (var pad = 0xEC; bits.Count < room * 8; pad ^= 0xEC ^ 0x11) Add(pad, 8);
        var data = new byte[room];
        for (var i = 0; i < bits.Count; i++) if (bits[i]) data[i / 8] |= (byte)(0x80 >> i % 8);

        // Split into blocks (the later ones may be a byte longer), then taken in turns.
        int blocks = Blocks[version - 1], ec = EcPerBlock[version - 1], shorter = room / blocks, longer = room % blocks;
        var parts = new List<(byte[] Data, byte[] Ec)>();
        for (int b = 0, at = 0; b < blocks; b++)
        {
            var n = shorter + (b >= blocks - longer ? 1 : 0);
            var d = data[at..(at + n)];
            at += n;
            parts.Add((d, Remainder(d, ec)));
        }
        var output = new List<byte>();
        for (var i = 0; i <= shorter; i++) output.AddRange(parts.Where(p => i < p.Data.Length).Select(p => p.Data[i]));
        for (var i = 0; i < ec; i++) output.AddRange(parts.Select(p => p.Ec[i]));
        return [.. output];
    }

    /// Multiplies in GF(256) with the QR polynomial x⁸ + x⁴ + x³ + x² + 1.
    static byte Multiply(int a, int b)
    {
        var r = 0;
        for (; b > 0; b >>= 1)
        {
            if ((b & 1) == 1) r ^= a;
            a = a << 1 ^ (a >> 7) * 0x11D;
        }
        return (byte)r;
    }

    /// Reed–Solomon error correction bytes.
    static byte[] Remainder(byte[] data, int n)
    {
        var generator = new byte[n]; // the leading 1 is left out
        generator[^1] = 1;
        var root = 1;
        for (var i = 0; i < n; i++)
        {
            for (var j = 0; j < n; j++) generator[j] = (byte)(Multiply(generator[j], root) ^ (j + 1 < n ? generator[j + 1] : 0));
            root = Multiply(root, 2);
        }
        var r = new byte[n];
        foreach (var b in data)
        {
            var factor = b ^ r[0];
            Array.Copy(r, 1, r, 0, n - 1);
            r[^1] = 0;
            for (var j = 0; j < n; j++) r[j] ^= Multiply(generator[j], factor);
        }
        return r;
    }

    // MARK: Drawing

    void Fix(int row, int column, bool dark) { _dark[row, column] = dark; _fixed[row, column] = true; }

    void DrawFrame(int version, int mask)
    {
        for (var i = 0; i < Size; i++) { Fix(6, i, i % 2 == 0); Fix(i, 6, i % 2 == 0); }
        foreach (var (r, c) in new[] { (3, 3), (3, Size - 4), (Size - 4, 3) })
            for (var y = -4; y <= 4; y++)
                for (var x = -4; x <= 4; x++)
                    if (r + y >= 0 && r + y < Size && c + x >= 0 && c + x < Size)
                        Fix(r + y, c + x, Math.Max(Math.Abs(x), Math.Abs(y)) is not (2 or 4));
        var marks = Marks[version - 1];
        foreach (var r in marks)
            foreach (var c in marks)
            {
                if ((r == 6 && c == 6) || (r == 6 && c == marks[^1]) || (r == marks[^1] && c == 6)) continue;
                for (var y = -2; y <= 2; y++) for (var x = -2; x <= 2; x++) Fix(r + y, c + x, Math.Max(Math.Abs(x), Math.Abs(y)) != 1);
            }

        // Format: medium error correction (00) and the mask, with a BCH code, twice.
        var format = mask << 10;
        for (var i = 14; i >= 10; i--) if ((format >> i & 1) == 1) format ^= 0x537 << i - 10;
        format = (mask << 10 | format) ^ 0x5412;
        for (var i = 0; i < 15; i++)
        {
            var on = (format >> i & 1) == 1;
            if (i < 8) Fix(i < 6 ? i : i + 1, 8, on); else Fix(8, i == 8 ? 7 : 14 - i, on);
            if (i < 8) Fix(8, Size - 1 - i, on); else Fix(Size - 15 + i, 8, on);
        }
        Fix(Size - 8, 8, true);

        if (version < 7) return;
        var v = version << 12;
        for (var i = 17; i >= 12; i--) if ((v >> i & 1) == 1) v ^= 0x1F25 << i - 12;
        v |= version << 12;
        for (var i = 0; i < 18; i++)
        {
            var on = (v >> i & 1) == 1;
            Fix(i / 3, Size - 11 + i % 3, on);
            Fix(Size - 11 + i % 3, i / 3, on);
        }
    }

    static bool Masked(int mask, int r, int c) => mask switch
    {
        0 => (r + c) % 2 == 0, 1 => r % 2 == 0, 2 => c % 3 == 0, 3 => (r + c) % 3 == 0,
        4 => (r / 2 + c / 3) % 2 == 0, 5 => r * c % 2 + r * c % 3 == 0,
        6 => (r * c % 2 + r * c % 3) % 2 == 0, _ => ((r + c) % 2 + r * c % 3) % 2 == 0,
    };

    /// Two columns at a time from the right, up then down, skipping the frame.
    void DrawData(byte[] codewords, int mask)
    {
        var i = 0;
        var up = true;
        for (var right = Size - 1; right > 0; right -= 2, up = !up)
        {
            if (right == 6) right = 5;
            for (var step = 0; step < Size; step++)
                for (var c = right; c >= right - 1; c--)
                {
                    var r = up ? Size - 1 - step : step;
                    if (_fixed[r, c]) continue;
                    var on = i < codewords.Length * 8 && (codewords[i / 8] >> 7 - i % 8 & 1) == 1;
                    i++;
                    _dark[r, c] = on != Masked(mask, r, c);
                }
        }
    }

    /// The standard's score for patterns that are hard to scan; the mask with the lowest is used.
    int Penalty()
    {
        int score = 0, dark = 0;
        foreach (var across in new[] { true, false })
            for (var a = 0; a < Size; a++)
            {
                bool At(int b) => across ? _dark[a, b] : _dark[b, a];
                var run = 0;
                for (var b = 0; b < Size; b++)
                {
                    run = b > 0 && At(b) == At(b - 1) ? run + 1 : 1;
                    if (run == 5) score += 3; else if (run > 5) score++;
                    // Looks like a corner mark: dark 1 light 1 dark 3 light 1 dark 1, with four light on one side.
                    if (b + 7 > Size || !(At(b) && !At(b + 1) && At(b + 2) && At(b + 3) && At(b + 4) && !At(b + 5) && At(b + 6))) continue;
                    bool Light(int from) => Enumerable.Range(from, 4).All(x => x < 0 || x >= Size || !At(x));
                    if (Light(b - 4)) score += 40;
                    if (Light(b + 7)) score += 40;
                }
            }
        for (var r = 0; r < Size; r++)
            for (var c = 0; c < Size; c++)
            {
                if (_dark[r, c]) dark++;
                if (r > 0 && c > 0 && _dark[r, c] == _dark[r - 1, c] && _dark[r, c] == _dark[r, c - 1] && _dark[r, c] == _dark[r - 1, c - 1]) score += 3;
            }
        return score + Math.Abs(dark * 20 - Size * Size * 10) / (Size * Size) * 10;
    }
}
