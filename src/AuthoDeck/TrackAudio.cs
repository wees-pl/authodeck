using NLayer;

namespace AuthoDeck;

/// <summary>A decoded stereo track, held in memory.</summary>
public sealed class TrackAudio
{
    public required int SampleRate { get; init; }
    public required float[] Left { get; init; }
    public required float[] Right { get; init; }
    public int Length => Left.Length;

    public static TrackAudio Decode(byte[] mp3, double maxSeconds = double.MaxValue)
    {
        using var file = new MpegFile(new MemoryStream(mp3));
        var channels = file.Channels;
        List<float> left = [], right = [];
        var buffer = new float[16384 * channels];
        int read;
        while (left.Count < maxSeconds * file.SampleRate && (read = file.ReadSamples(buffer, 0, buffer.Length)) > 0)
            for (var i = 0; i + channels <= read; i += channels)
            {
                left.Add(buffer[i]);
                right.Add(buffer[i + channels - 1]);
            }
        if (left.Count == 0) throw new InvalidDataException("The stream contained no audio.");
        return new TrackAudio { SampleRate = file.SampleRate, Left = [.. left], Right = [.. right] };
    }

    /// <summary>Reads between samples with a four-point curve. Outside the track it is silent.</summary>
    public static float At(float[] x, double position)
    {
        var i = (int)Math.Floor(position);
        if (i < 1 || i + 2 >= x.Length) return 0;
        var t = (float)(position - i);
        float a = x[i - 1], b = x[i], c = x[i + 1], d = x[i + 2];
        return b + 0.5f * t * (c - a + t * (2 * a - 5 * b + 4 * c - d + t * (3 * (b - c) + d - a)));
    }
}
