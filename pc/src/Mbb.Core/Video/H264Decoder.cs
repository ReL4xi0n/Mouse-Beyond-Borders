using System.Runtime.InteropServices;

namespace Mbb.Core.Video;

/// <summary>
/// Decodes H.264 with the decoder that comes with Windows (Media Foundation), in its low-latency mode: every frame
/// comes out as soon as it went in. Create, use and dispose on one thread.
/// </summary>
/// <remarks>
/// The few COM methods needed are called by their place in the interface's table, in the order of mfobjects.h and
/// mftransform.h, rather than declaring interfaces of thirty methods each.
/// </remarks>
public sealed unsafe class H264Decoder : IDisposable
{
    private readonly int _width, _height;
    private readonly byte[] _bgra;
    private nint _decoder; // IMFTransform
    private nint _output;  // IMFSample the decoder writes pictures to
    private nint _outputBuffer; // its only IMFMediaBuffer
    private int _stride, _planeHeight;
    private bool _started;
    private long _time;

    public H264Decoder(int width, int height)
    {
        (_width, _height) = (width, height);
        _bgra = new byte[width * height * 4];
        try
        {
            Check(MFStartup(MfVersion, 0), "Media Foundation");
            _started = true;
            Check(CoCreateInstance(ClsidH264Decoder, 0, 1, IidTransform, out _decoder), "H.264 decoder");

            nint attributes = 0;
            Check(((delegate* unmanaged<nint, nint*, int>)Slot(_decoder, 8))(_decoder, &attributes), "GetAttributes");
            SetUInt32(attributes, LowLatency, 1);
            Marshal.Release(attributes);

            Check(MFCreateMediaType(out var input), "MFCreateMediaType");
            try
            {
                SetGuid(input, MajorType, Video);
                SetGuid(input, Subtype, H264);
                SetUInt64(input, FrameSize, ((ulong)width << 32) | (uint)height);
                Check(((delegate* unmanaged<nint, uint, nint, uint, int>)Slot(_decoder, 15))(_decoder, 0, input, 0), "SetInputType");
            }
            finally { Marshal.Release(input); }
            ChooseOutput();
            Tell(BeginStreaming);
            Tell(StartOfStream);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    /// <summary>
    /// Decodes one piece of the stream and hands over the frames that came out of it. A frame's pixels are valid only
    /// during the call.
    /// </summary>
    public void Decode(ReadOnlySpan<byte> data, Action<VideoFrame> show)
    {
        var sample = NewSample(data.Length);
        try
        {
            var buffer = ContiguousBuffer(sample);
            try
            {
                data.CopyTo(new Span<byte>(Lock(buffer, out _), data.Length));
                Unlock(buffer);
                SetLength(buffer, data.Length);
            }
            finally { Marshal.Release(buffer); }
            // The times are made up (nothing here is played back later), but the decoder wants them.
            Check(((delegate* unmanaged<nint, long, int>)Slot(sample, 36))(sample, _time), "SetSampleTime");
            Check(((delegate* unmanaged<nint, long, int>)Slot(sample, 38))(sample, FrameTime), "SetSampleDuration");
            _time += FrameTime;

            int result;
            while ((result = ((delegate* unmanaged<nint, uint, nint, uint, int>)Slot(_decoder, 24))(_decoder, 0, sample, 0)) == NotAccepting)
                if (!Drain(show)) break; // full, yet nothing to take: give up on this piece
            Check(result, "ProcessInput");
        }
        finally { Marshal.Release(sample); }
        while (Drain(show)) { }
    }

    /// <summary>Takes one picture out, if there is one.</summary>
    private bool Drain(Action<VideoFrame> show)
    {
        while (true)
        {
            SetLength(_outputBuffer, 0); // it adds to what is there, and the last picture fills it
            var output = new OutputBuffer { Sample = _output };
            uint status = 0;
            var result = ((delegate* unmanaged<nint, uint, uint, OutputBuffer*, uint*, int>)Slot(_decoder, 25))(_decoder, 0, 1, &output, &status);
            if (output.Events != 0) Marshal.Release(output.Events);
            if (result == NeedMoreInput) return false;
            if (result == StreamChange)
            {
                ChooseOutput(); // it has read the real format from the stream
                continue;
            }
            Check(result, "ProcessOutput");

            var pixels = Lock(_outputBuffer, out var length);
            try { Nv12.ToBgra(new ReadOnlySpan<byte>(pixels, (int)length), _stride, _planeHeight, _width, _height, _bgra); }
            finally { Unlock(_outputBuffer); }
            show(new VideoFrame(_width, _height, _bgra));
            return true;
        }
    }

    private void ChooseOutput()
    {
        for (uint i = 0; ; i++)
        {
            nint type = 0;
            Check(((delegate* unmanaged<nint, uint, uint, nint*, int>)Slot(_decoder, 14))(_decoder, 0, i, &type), "NV12 output");
            try
            {
                if (GetGuid(type, Subtype) != Nv12Format) continue;
                Check(((delegate* unmanaged<nint, uint, nint, uint, int>)Slot(_decoder, 16))(_decoder, 0, type, 0), "SetOutputType");
                var size = GetUInt64(type, FrameSize);
                _planeHeight = (int)(size & 0xFFFF_FFFF);
                _stride = (int)(GetUInt32(type, DefaultStride) ?? (uint)(size >> 32));
                break;
            }
            finally { Marshal.Release(type); }
        }

        StreamInfo info;
        Check(((delegate* unmanaged<nint, uint, StreamInfo*, int>)Slot(_decoder, 7))(_decoder, 0, &info), "GetOutputStreamInfo");
        ReleaseOutput();
        _output = NewSample((int)info.Size);
        _outputBuffer = ContiguousBuffer(_output);
    }

    private void Tell(int message) =>
        Check(((delegate* unmanaged<nint, int, nuint, int>)Slot(_decoder, 23))(_decoder, message, 0), "ProcessMessage");

    private static nint NewSample(int size)
    {
        Check(MFCreateSample(out var sample), "MFCreateSample");
        try
        {
            Check(MFCreateMemoryBuffer(size, out var buffer), "MFCreateMemoryBuffer");
            try { Check(((delegate* unmanaged<nint, nint, int>)Slot(sample, 42))(sample, buffer), "AddBuffer"); }
            finally { Marshal.Release(buffer); }
            return sample;
        }
        catch
        {
            Marshal.Release(sample);
            throw;
        }
    }

    private static nint ContiguousBuffer(nint sample)
    {
        nint buffer = 0;
        Check(((delegate* unmanaged<nint, nint*, int>)Slot(sample, 41))(sample, &buffer), "ConvertToContiguousBuffer");
        return buffer;
    }

    private static byte* Lock(nint buffer, out uint length)
    {
        byte* data = null;
        uint max = 0, current = 0;
        Check(((delegate* unmanaged<nint, byte**, uint*, uint*, int>)Slot(buffer, 3))(buffer, &data, &max, &current), "Lock");
        length = current;
        return data;
    }

    private static void SetLength(nint buffer, int length) =>
        Check(((delegate* unmanaged<nint, uint, int>)Slot(buffer, 6))(buffer, (uint)length), "SetCurrentLength");

    private static void Unlock(nint buffer) => ((delegate* unmanaged<nint, int>)Slot(buffer, 4))(buffer);

    private static void SetUInt32(nint attributes, Guid key, uint value) =>
        Check(((delegate* unmanaged<nint, Guid*, uint, int>)Slot(attributes, 21))(attributes, &key, value), "SetUINT32");

    private static void SetUInt64(nint attributes, Guid key, ulong value) =>
        Check(((delegate* unmanaged<nint, Guid*, ulong, int>)Slot(attributes, 22))(attributes, &key, value), "SetUINT64");

    private static void SetGuid(nint attributes, Guid key, Guid value) =>
        Check(((delegate* unmanaged<nint, Guid*, Guid*, int>)Slot(attributes, 24))(attributes, &key, &value), "SetGUID");

    private static uint? GetUInt32(nint attributes, Guid key)
    {
        uint value = 0;
        return ((delegate* unmanaged<nint, Guid*, uint*, int>)Slot(attributes, 7))(attributes, &key, &value) >= 0 ? value : null;
    }

    private static ulong GetUInt64(nint attributes, Guid key)
    {
        ulong value = 0;
        Check(((delegate* unmanaged<nint, Guid*, ulong*, int>)Slot(attributes, 8))(attributes, &key, &value), "GetUINT64");
        return value;
    }

    private static Guid GetGuid(nint attributes, Guid key)
    {
        Guid value;
        Check(((delegate* unmanaged<nint, Guid*, Guid*, int>)Slot(attributes, 10))(attributes, &key, &value), "GetGUID");
        return value;
    }

    private static void* Slot(nint com, int index) => (*(void***)com)[index];

    private static void Check(int hr, string what)
    {
        if (hr < 0) throw new InvalidOperationException($"{what}: 0x{hr:X8}");
    }

    private void ReleaseOutput()
    {
        if (_outputBuffer != 0) Marshal.Release(_outputBuffer);
        if (_output != 0) Marshal.Release(_output);
        _output = _outputBuffer = 0;
    }

    public void Dispose()
    {
        ReleaseOutput();
        if (_decoder != 0) Marshal.Release(_decoder);
        _decoder = 0;
        if (_started) MFShutdown();
        _started = false;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct OutputBuffer { public uint Stream; public nint Sample; public uint Status; public nint Events; }

    [StructLayout(LayoutKind.Sequential)]
    private struct StreamInfo { public uint Flags, Size, Alignment; }

    private const long FrameTime = 10_000_000 / 60; // in 100 ns
    private const int MfVersion = 0x00020070;
    private const int BeginStreaming = 0x10000000, StartOfStream = 0x10000003;
    private const int NeedMoreInput = unchecked((int)0xC00D6D72), StreamChange = unchecked((int)0xC00D6D61), NotAccepting = unchecked((int)0xC00D36B5);

    private static readonly Guid ClsidH264Decoder = new("62CE7E72-4C71-4D20-B15D-452831A87D9D");
    private static readonly Guid IidTransform = new("BF94C121-5B05-4E6F-8000-BA598961414D");
    private static readonly Guid MajorType = new("48EBA18E-F8C9-4687-BF11-0A74C9F96A8F");
    private static readonly Guid Subtype = new("F7E34C9A-42E8-4714-B74B-CB29D72C35E5");
    private static readonly Guid FrameSize = new("1652C33D-D6B2-4012-B834-72030849A37D");
    private static readonly Guid DefaultStride = new("644B4E48-1E02-4516-B0EB-C01CA9D49AC6");
    private static readonly Guid LowLatency = new("9C27891A-ED7A-40E1-88E8-B22727A024EE");
    private static readonly Guid Video = new("73646976-0000-0010-8000-00AA00389B71");
    private static readonly Guid H264 = new("34363248-0000-0010-8000-00AA00389B71");
    private static readonly Guid Nv12Format = new("3231564E-0000-0010-8000-00AA00389B71");

    [DllImport("mfplat.dll")] private static extern int MFStartup(int version, int flags);
    [DllImport("mfplat.dll")] private static extern int MFShutdown();
    [DllImport("mfplat.dll")] private static extern int MFCreateMediaType(out nint type);
    [DllImport("mfplat.dll")] private static extern int MFCreateSample(out nint sample);
    [DllImport("mfplat.dll")] private static extern int MFCreateMemoryBuffer(int size, out nint buffer);
    [DllImport("ole32.dll")] private static extern int CoCreateInstance(in Guid clsid, nint outer, int context, in Guid iid, out nint instance);
}
