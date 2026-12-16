namespace Mbb.Core.Video;

/// <summary>A picture, four bytes a pixel (blue, green, red, 255), rows from the top without gaps.</summary>
public sealed record VideoFrame(int Width, int Height, byte[] Bgra);

/// <summary>NV12, what video decoders give: a plane of brightness, then one of colour at half the size.</summary>
public static class Nv12
{
    /// <summary>Converts with BT.709's limited range, which is what the phone is told to record in.</summary>
    public static unsafe void ToBgra(ReadOnlySpan<byte> nv12, int stride, int planeHeight, int width, int height, byte[] bgra)
    {
        if (nv12.Length < stride * planeHeight + stride * ((height + 1) / 2 - 1) + width || bgra.Length < width * height * 4)
            throw new ArgumentException("picture too small for its size");
        fixed (byte* source = nv12)
        fixed (byte* target = bgra)
        {
            var (from, to) = ((nint)source, (nint)target); // a lambda cannot capture pointers from fixed
            Parallel.For(0, height, y => Row((byte*)from + y * stride, (byte*)from + (planeHeight + y / 2) * stride, (byte*)to + y * width * 4, width));
        }
    }

    private static unsafe void Row(byte* luma, byte* chroma, byte* target, int width)
    {
        for (var x = 0; x < width; x++, target += 4)
        {
            var c = 298 * (luma[x] - 16) + 128;
            var d = chroma[x & ~1] - 128;
            var e = chroma[x | 1] - 128;
            target[0] = Clamp(c + 541 * d);
            target[1] = Clamp(c - 55 * d - 136 * e);
            target[2] = Clamp(c + 459 * e);
            target[3] = 255;
        }
    }

    private static byte Clamp(int v) => (byte)Math.Clamp(v >> 8, 0, 255);
}
