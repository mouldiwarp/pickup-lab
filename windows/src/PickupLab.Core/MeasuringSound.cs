namespace PickupLab.Core;

/// The sounds played when a measurement started from the app ends. They're made here, not shipped as files, so both
/// apps sound the same (MeasuringSound.swift).
public enum MeasuringSound
{
    /// Within tolerance: two rising notes.
    Pass,
    /// Out of tolerance, or values are missing: two falling notes.
    Fail,
    /// Direct Control, where nothing is judged: one note.
    Done,
    /// No result: three low notes.
    Problem,
}

public static class MeasuringSounds
{
    const int Rate = 44_100;

    /// Null when the measurement gave no result.
    public static MeasuringSound For(QcVerdict? verdict) => verdict switch
    {
        null => MeasuringSound.Problem,
        QcVerdict.Pass => MeasuringSound.Pass,
        _ => MeasuringSound.Fail,
    };

    /// Frequency in Hz and length in seconds.
    static (double Hz, double Seconds)[] Notes(MeasuringSound s) => s switch
    {
        MeasuringSound.Pass => [(880, 0.15), (1320, 0.4)],
        MeasuringSound.Fail => [(660, 0.2), (440, 0.5)],
        MeasuringSound.Done => [(880, 0.5)],
        _ => [(392, 0.2), (392, 0.2), (392, 0.35)],
    };

    /// A WAV file: mono, 16 bits.
    public static byte[] Wav(MeasuringSound sound)
    {
        var samples = new List<short>();
        foreach (var (hz, seconds) in Notes(sound))
        {
            var count = (int)Math.Round(seconds * Rate);
            for (var i = 0; i < count; i++)
            {
                double t = (double)i / Rate, left = seconds - t;
                // Quick in, fading like a bell, and silent at the end so nothing clicks.
                var level = Math.Min(1, t / 0.005) * Math.Min(1, left / 0.02) * Math.Exp(-3 * t / seconds);
                var wave = Math.Sin(2 * Math.PI * hz * t) + 0.3 * Math.Sin(4 * Math.PI * hz * t);
                samples.Add((short)(wave / 1.3 * level * 0.6 * 32_767));
            }
        }
        using var file = new MemoryStream();
        using var w = new BinaryWriter(file);
        var bytes = samples.Count * 2;
        w.Write("RIFF"u8); w.Write(36 + bytes); w.Write("WAVEfmt "u8);
        w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(Rate); w.Write(Rate * 2); w.Write((short)2); w.Write((short)16);
        w.Write("data"u8); w.Write(bytes);
        foreach (var s in samples) w.Write(s);
        w.Flush();
        return file.ToArray();
    }
}
