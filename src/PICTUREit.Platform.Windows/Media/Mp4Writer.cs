using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using PICTUREit.Core.Slideshow;

namespace PICTUREit.Platform.Windows.Media;

/// <summary>
/// MP4 (H.264) writer on Windows Media Foundation's sink writer: BGRA frames in, the encoder of Windows does the rest
/// (hardware encoder when available). Windows N editions lack the encoder: <see cref="IsAvailable"/> is false there.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class Mp4Writer : IVideoSink
{
    private readonly IMFSinkWriter _writer;
    private readonly uint _stream;
    private readonly int _width;
    private readonly int _height;
    private readonly long _frameDuration; // 100 ns units
    private bool _finished;
    private bool _started;

    public Mp4Writer(string path, int width, int height, int fps, int bitrate)
    {
        _width = width;
        _height = height;
        _frameDuration = 10_000_000L / fps;
        Check(MFStartup(MfVersion, 0));
        _started = true;
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }

            Check(MFCreateAttributes(out var attributesPtr, 2));
            var attributes = Wrap<IMFAttributes>(attributesPtr);
            Check(attributes.SetUINT32(MF_READWRITE_ENABLE_HARDWARE_TRANSFORMS, 1));
            Check(attributes.SetUINT32(MF_SINK_WRITER_DISABLE_THROTTLING, 1));
            Check(MFCreateSinkWriterFromURL(path, IntPtr.Zero, attributesPtr, out var writerPtr));
            Marshal.Release(attributesPtr);
            _writer = Wrap<IMFSinkWriter>(writerPtr);

            Check(MFCreateMediaType(out var outPtr));
            var output = Wrap<IMFAttributes>(outPtr);
            Check(output.SetGUID(MF_MT_MAJOR_TYPE, MFMediaType_Video));
            Check(output.SetGUID(MF_MT_SUBTYPE, MFVideoFormat_H264));
            Check(output.SetUINT32(MF_MT_AVG_BITRATE, (uint)bitrate));
            output.SetUINT32(MF_MT_INTERLACE_MODE, 2); // progressive
            output.SetUINT32(MF_MT_MPEG2_PROFILE, 100); // H.264 High
            Check(output.SetUINT64(MF_MT_FRAME_SIZE, Pack((uint)width, (uint)height)));
            Check(output.SetUINT64(MF_MT_FRAME_RATE, Pack((uint)fps, 1)));
            Check(output.SetUINT64(MF_MT_PIXEL_ASPECT_RATIO, Pack(1, 1)));
            Check(_writer.AddStream(outPtr, out _stream));
            Marshal.Release(outPtr);

            Check(MFCreateMediaType(out var inPtr));
            var input = Wrap<IMFAttributes>(inPtr);
            Check(input.SetGUID(MF_MT_MAJOR_TYPE, MFMediaType_Video));
            Check(input.SetGUID(MF_MT_SUBTYPE, MFVideoFormat_RGB32));
            Check(input.SetUINT32(MF_MT_INTERLACE_MODE, 2));
            input.SetUINT32(MF_MT_DEFAULT_STRIDE, (uint)(width * 4)); // positive = top-down rows
            Check(input.SetUINT64(MF_MT_FRAME_SIZE, Pack((uint)width, (uint)height)));
            Check(input.SetUINT64(MF_MT_FRAME_RATE, Pack((uint)fps, 1)));
            Check(input.SetUINT64(MF_MT_PIXEL_ASPECT_RATIO, Pack(1, 1)));
            Check(_writer.SetInputMediaType(_stream, inPtr, IntPtr.Zero));
            Marshal.Release(inPtr);
            Check(_writer.BeginWriting());
        }
        catch
        {
            MFShutdown();
            _started = false;
            throw;
        }
    }

    /// <summary>The H.264 encoder can be created (false on N editions without the Media Feature Pack).</summary>
    public static bool IsAvailable()
    {
        var test = Path.Combine(Path.GetTempPath(), $"pictureit-mf-{Environment.ProcessId}.mp4");
        try
        {
            using var writer = new Mp4Writer(test, 64, 64, 30, 1_000_000);
            return true;
        }
        catch (Exception e) when (e is COMException or DllNotFoundException or EntryPointNotFoundException or IOException)
        {
            return false;
        }
        finally
        {
            try
            {
                File.Delete(test);
            }
            catch (IOException)
            {
            }
        }
    }

    public void WriteFrame(ReadOnlySpan<byte> bgra, long frameIndex)
    {
        var length = _width * _height * 4;
        if (bgra.Length < length)
        {
            throw new ArgumentException("Frame too small.", nameof(bgra));
        }

        Check(MFCreateMemoryBuffer((uint)length, out var bufferPtr));
        try
        {
            var buffer = Wrap<IMFMediaBuffer>(bufferPtr);
            Check(buffer.Lock(out var data, out _, out _));
            unsafe
            {
                bgra[..length].CopyTo(new Span<byte>((void*)data, length));
            }

            Check(buffer.Unlock());
            Check(buffer.SetCurrentLength((uint)length));

            Check(MFCreateSample(out var samplePtr));
            try
            {
                var sample = Wrap<IMFSample>(samplePtr);
                Check(sample.AddBuffer(bufferPtr));
                Check(sample.SetSampleTime(frameIndex * _frameDuration));
                Check(sample.SetSampleDuration(_frameDuration));
                Check(_writer.WriteSample(_stream, samplePtr));
            }
            finally
            {
                Marshal.Release(samplePtr);
            }
        }
        finally
        {
            Marshal.Release(bufferPtr);
        }
    }

    public void Finish()
    {
        if (!_finished)
        {
            _finished = true;
            Check(_writer.Finalize_());
        }
    }

    public void Dispose()
    {
        if (!_finished)
        {
            // Without finalising the file is incomplete; still close the writer.
            try
            {
                _finished = true;
                _writer.Finalize_();
            }
            catch (COMException)
            {
            }
        }

        if (_writer is not null)
        {
            Marshal.FinalReleaseComObject(_writer);
        }

        if (_started)
        {
            MFShutdown();
            _started = false;
        }
    }

    private static ulong Pack(uint high, uint low) => ((ulong)high << 32) | low;

    private static T Wrap<T>(IntPtr unknown) => (T)Marshal.GetObjectForIUnknown(unknown);

    private static void Check(int hr)
    {
        if (hr < 0)
        {
            Marshal.ThrowExceptionForHR(hr);
        }
    }

    // ------------------------------------------------------------------------------------------------ interop

    private const uint MfVersion = 0x00020070;

    private static readonly Guid MF_MT_MAJOR_TYPE = new("48eba18e-f8c9-4687-bf11-0a74c9f96a8f");
    private static readonly Guid MF_MT_SUBTYPE = new("f7e34c9a-42e8-4714-b74b-cb29d72c35e5");
    private static readonly Guid MF_MT_AVG_BITRATE = new("20332624-fb0d-4d9e-bd0d-cbf6786c102e");
    private static readonly Guid MF_MT_INTERLACE_MODE = new("e2724bb8-e676-4806-b4b2-a8d6efb44ccd");
    private static readonly Guid MF_MT_FRAME_SIZE = new("1652c33d-d6b2-4012-b834-72030849a37d");
    private static readonly Guid MF_MT_FRAME_RATE = new("c459a2e8-3d2c-4e44-b132-fee5156c7bb0");
    private static readonly Guid MF_MT_PIXEL_ASPECT_RATIO = new("c6376a1e-8d0a-4027-be45-6d9a0ad39bb6");
    private static readonly Guid MF_MT_DEFAULT_STRIDE = new("644b4e48-1e02-4516-b0eb-c01ca9d49ac6");
    private static readonly Guid MF_MT_MPEG2_PROFILE = new("ad76a80b-2d5c-4e0b-b375-64e520137036");
    private static readonly Guid MF_READWRITE_ENABLE_HARDWARE_TRANSFORMS = new("a634a91c-822b-41b9-a494-4de4643612b0");
    private static readonly Guid MF_SINK_WRITER_DISABLE_THROTTLING = new("08b845d8-2b74-4afe-9d53-be16d2d5ae4f");
    private static readonly Guid MFMediaType_Video = new("73646976-0000-0010-8000-00aa00389b71");
    private static readonly Guid MFVideoFormat_H264 = new("34363248-0000-0010-8000-00aa00389b71");
    private static readonly Guid MFVideoFormat_RGB32 = new("00000016-0000-0010-8000-00aa00389b71");

    [DllImport("mfplat.dll", ExactSpelling = true)]
    private static extern int MFStartup(uint version, uint flags);

    [DllImport("mfplat.dll", ExactSpelling = true)]
    private static extern int MFShutdown();

    [DllImport("mfplat.dll", ExactSpelling = true)]
    private static extern int MFCreateAttributes(out IntPtr attributes, uint initialSize);

    [DllImport("mfplat.dll", ExactSpelling = true)]
    private static extern int MFCreateMediaType(out IntPtr mediaType);

    [DllImport("mfplat.dll", ExactSpelling = true)]
    private static extern int MFCreateSample(out IntPtr sample);

    [DllImport("mfplat.dll", ExactSpelling = true)]
    private static extern int MFCreateMemoryBuffer(uint maxLength, out IntPtr buffer);

    [DllImport("mfreadwrite.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern int MFCreateSinkWriterFromURL(string url, IntPtr byteStream, IntPtr attributes, out IntPtr sinkWriter);

    /// <summary>IMFAttributes (also used for IMFMediaType, which derives from it).</summary>
    [ComImport, Guid("2cd2d921-c447-44a7-a13c-4adabfc247e3"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMFAttributes
    {
        void GetItem(); void GetItemType(); void CompareItem(); void Compare(); void GetUINT32(); void GetUINT64(); void GetDouble(); void GetGUID();
        void GetStringLength(); void GetString(); void GetAllocatedString(); void GetBlobSize(); void GetBlob(); void GetAllocatedBlob(); void GetUnknown();
        void SetItem(); void DeleteItem(); void DeleteAllItems();

        [PreserveSig] int SetUINT32(in Guid key, uint value);

        [PreserveSig] int SetUINT64(in Guid key, ulong value);

        void SetDouble();

        [PreserveSig] int SetGUID(in Guid key, in Guid value);
    }

    [ComImport, Guid("c40a00f2-b93a-4d80-ae8c-5a1c634f58e4"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMFSample
    {
        // IMFAttributes (30 slots, not used here)
        void A0(); void A1(); void A2(); void A3(); void A4(); void A5(); void A6(); void A7(); void A8(); void A9();
        void A10(); void A11(); void A12(); void A13(); void A14(); void A15(); void A16(); void A17(); void A18(); void A19();
        void A20(); void A21(); void A22(); void A23(); void A24(); void A25(); void A26(); void A27(); void A28(); void A29();

        void GetSampleFlags(); void SetSampleFlags(); void GetSampleTime();

        [PreserveSig] int SetSampleTime(long time);

        void GetSampleDuration();

        [PreserveSig] int SetSampleDuration(long duration);

        void GetBufferCount(); void GetBufferByIndex(); void ConvertToContiguousBuffer();

        [PreserveSig] int AddBuffer(IntPtr buffer);
    }

    [ComImport, Guid("045fa593-8799-42b8-bc8d-8968c6453507"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMFMediaBuffer
    {
        [PreserveSig] int Lock(out IntPtr buffer, out uint maxLength, out uint currentLength);

        [PreserveSig] int Unlock();

        void GetCurrentLength();

        [PreserveSig] int SetCurrentLength(uint length);
    }

    [ComImport, Guid("3137f1cd-fe5e-4805-a5d8-fb477448cb3d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMFSinkWriter
    {
        [PreserveSig] int AddStream(IntPtr targetMediaType, out uint streamIndex);

        [PreserveSig] int SetInputMediaType(uint streamIndex, IntPtr inputMediaType, IntPtr encodingParameters);

        [PreserveSig] int BeginWriting();

        [PreserveSig] int WriteSample(uint streamIndex, IntPtr sample);

        void SendStreamTick(); void PlaceMarker(); void NotifyEndOfSegment(); void Flush();

        [PreserveSig] int Finalize_();
    }
}
