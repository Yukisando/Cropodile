using System.Runtime.InteropServices;

namespace Cropodile.Capture;

// Writes an H.264 (+ optional AAC) MP4 with Windows' own Media Foundation sink writer: no codec ships with Cropodile,
// and the GPU's encoder when asked (`hardware`; clips use the software one, see ScreenRecorder). Video frames come in as top-down 32-bit BGRA; the sink
// writer converts them to the encoder's format. Audio comes in as 16-bit PCM. Thread-safe: video and audio can be
// written from different threads.
public sealed class Mp4Writer : IDisposable
{
    public sealed record AudioFormat(int SampleRate, int Channels);

    readonly IMFSinkWriter _writer;
    readonly int _video, _audio = -1, _width, _height;
    readonly AudioFormat? _audioFormat;
    readonly object _lock = new();
    bool _finished;

    public Mp4Writer(string path, int width, int height, int fps, int bitrate, AudioFormat? audio, bool hardware = true)
    {
        if (width % 2 != 0 || height % 2 != 0) throw new ArgumentException("Video size must be even.");
        _width = width;
        _height = height;
        _audioFormat = audio;
        MF.Check(MF.MFStartup(0x00020070, 0));
        MF.Check(MF.MFCreateAttributes(out var attrs, 2));
        attrs.SetUINT32(MF.MF_READWRITE_ENABLE_HARDWARE_TRANSFORMS, hardware ? 1u : 0u);
        // Fragmented MP4: written in small self-contained pieces, so a clip cut short by a crash or a power cut still
        // plays up to its last seconds (a plain MP4 is unreadable until it is finished). Players, browsers, Discord read it.
        attrs.SetGUID(MF.MF_TRANSCODE_CONTAINERTYPE, MF.MFTranscodeContainerType_FMPEG4);
        MF.Check(MF.MFCreateSinkWriterFromURL(path, IntPtr.Zero, attrs, out _writer));
        Marshal.ReleaseComObject(attrs);

        // video: H.264 out, BGRA in
        MF.Check(MF.MFCreateMediaType(out var vOut));
        vOut.SetGUID(MF.MF_MT_MAJOR_TYPE, MF.MFMediaType_Video);
        vOut.SetGUID(MF.MF_MT_SUBTYPE, MF.MFVideoFormat_H264);
        vOut.SetUINT32(MF.MF_MT_AVG_BITRATE, (uint)bitrate);
        vOut.SetUINT32(MF.MF_MT_INTERLACE_MODE, 2); // progressive
        vOut.SetUINT32(MF.MF_MT_MPEG2_PROFILE, 100); // High
        vOut.SetUINT64(MF.MF_MT_FRAME_SIZE, Pack(width, height));
        vOut.SetUINT64(MF.MF_MT_FRAME_RATE, Pack(fps, 1));
        vOut.SetUINT64(MF.MF_MT_PIXEL_ASPECT_RATIO, Pack(1, 1));
        MF.Check(_writer.AddStream(vOut, out _video));
        Marshal.ReleaseComObject(vOut);

        MF.Check(MF.MFCreateMediaType(out var vIn));
        vIn.SetGUID(MF.MF_MT_MAJOR_TYPE, MF.MFMediaType_Video);
        vIn.SetGUID(MF.MF_MT_SUBTYPE, MF.MFVideoFormat_RGB32);
        vIn.SetUINT32(MF.MF_MT_INTERLACE_MODE, 2);
        vIn.SetUINT32(MF.MF_MT_DEFAULT_STRIDE, (uint)(width * 4)); // positive stride = top-down rows
        vIn.SetUINT64(MF.MF_MT_FRAME_SIZE, Pack(width, height));
        vIn.SetUINT64(MF.MF_MT_FRAME_RATE, Pack(fps, 1));
        vIn.SetUINT64(MF.MF_MT_PIXEL_ASPECT_RATIO, Pack(1, 1));
        MF.Check(_writer.SetInputMediaType(_video, vIn, IntPtr.Zero));
        Marshal.ReleaseComObject(vIn);

        if (audio != null)
        {
            MF.Check(MF.MFCreateMediaType(out var aOut));
            aOut.SetGUID(MF.MF_MT_MAJOR_TYPE, MF.MFMediaType_Audio);
            aOut.SetGUID(MF.MF_MT_SUBTYPE, MF.MFAudioFormat_AAC);
            aOut.SetUINT32(MF.MF_MT_AUDIO_BITS_PER_SAMPLE, 16);
            aOut.SetUINT32(MF.MF_MT_AUDIO_SAMPLES_PER_SECOND, (uint)audio.SampleRate);
            aOut.SetUINT32(MF.MF_MT_AUDIO_NUM_CHANNELS, (uint)audio.Channels);
            aOut.SetUINT32(MF.MF_MT_AUDIO_AVG_BYTES_PER_SECOND, 16000); // 128 kbit/s
            MF.Check(_writer.AddStream(aOut, out _audio));
            Marshal.ReleaseComObject(aOut);

            MF.Check(MF.MFCreateMediaType(out var aIn));
            aIn.SetGUID(MF.MF_MT_MAJOR_TYPE, MF.MFMediaType_Audio);
            aIn.SetGUID(MF.MF_MT_SUBTYPE, MF.MFAudioFormat_PCM);
            aIn.SetUINT32(MF.MF_MT_AUDIO_BITS_PER_SAMPLE, 16);
            aIn.SetUINT32(MF.MF_MT_AUDIO_SAMPLES_PER_SECOND, (uint)audio.SampleRate);
            aIn.SetUINT32(MF.MF_MT_AUDIO_NUM_CHANNELS, (uint)audio.Channels);
            aIn.SetUINT32(MF.MF_MT_AUDIO_BLOCK_ALIGNMENT, (uint)(2 * audio.Channels));
            aIn.SetUINT32(MF.MF_MT_AUDIO_AVG_BYTES_PER_SECOND, (uint)(2 * audio.Channels * audio.SampleRate));
            MF.Check(_writer.SetInputMediaType(_audio, aIn, IntPtr.Zero));
            Marshal.ReleaseComObject(aIn);
        }
        MF.Check(_writer.BeginWriting());
    }

    static ulong Pack(int hi, int lo) => ((ulong)(uint)hi << 32) | (uint)lo;

    public bool HasAudio => _audio >= 0;

    // One frame: rows of width*4 bytes, top-down. time and duration in 100 ns units.
    public void WriteVideo(IntPtr bgra, int stride, long time, long duration)
    {
        int bytes = _width * 4 * _height;
        lock (_lock)
        {
            if (_finished) return;
            MF.Check(MF.MFCreateMemoryBuffer(bytes, out var buffer));
            try
            {
                MF.Check(buffer.Lock(out var dst, out _, out _));
                unsafe
                {
                    for (int y = 0; y < _height; y++)
                        Buffer.MemoryCopy((byte*)bgra + (long)y * stride, (byte*)dst + (long)y * _width * 4, _width * 4, _width * 4);
                }
                buffer.Unlock();
                buffer.SetCurrentLength(bytes);
                Write(_video, buffer, time, duration);
            }
            finally { Marshal.ReleaseComObject(buffer); }
        }
    }

    // Interleaved 16-bit samples.
    public void WriteAudio(ReadOnlySpan<short> pcm, long time)
    {
        if (_audio < 0 || pcm.Length == 0) return;
        int bytes = pcm.Length * 2;
        long duration = pcm.Length / _audioFormat!.Channels * 10_000_000L / _audioFormat.SampleRate;
        lock (_lock)
        {
            if (_finished) return;
            MF.Check(MF.MFCreateMemoryBuffer(bytes, out var buffer));
            try
            {
                MF.Check(buffer.Lock(out var dst, out _, out _));
                MemoryMarshal.AsBytes(pcm).CopyTo(Unsafe(dst, bytes));
                buffer.Unlock();
                buffer.SetCurrentLength(bytes);
                Write(_audio, buffer, time, duration);
            }
            finally { Marshal.ReleaseComObject(buffer); }
        }
    }

    static unsafe Span<byte> Unsafe(IntPtr p, int len) => new((void*)p, len);

    void Write(int stream, IMFMediaBuffer buffer, long time, long duration)
    {
        MF.Check(MF.MFCreateSample(out var sample));
        try
        {
            MF.Check(sample.AddBuffer(buffer));
            MF.Check(sample.SetSampleTime(time));
            MF.Check(sample.SetSampleDuration(duration));
            MF.Check(_writer.WriteSample(stream, sample));
        }
        finally { Marshal.ReleaseComObject(sample); }
    }

    // Finalizes the file (writes the MP4 index). Without it the file is unplayable.
    public void Finish()
    {
        lock (_lock)
        {
            if (_finished) return;
            _finished = true;
            MF.Check(_writer.Finalize_());
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _finished = true;
            Marshal.ReleaseComObject(_writer);
        }
        MF.MFShutdown();
    }
}

// ---- Media Foundation interop: only what the writer needs. Unused vtable slots are placeholders (their order matters,
// not their signatures). ----

static class MF
{
    public static void Check(int hr)
    {
        if (hr < 0) Marshal.ThrowExceptionForHR(hr);
    }

    [DllImport("mfplat.dll")] public static extern int MFStartup(int version, int flags);
    [DllImport("mfplat.dll")] public static extern int MFShutdown();
    [DllImport("mfplat.dll")] public static extern int MFCreateAttributes(out IMFAttributes attrs, int size);
    [DllImport("mfplat.dll")] public static extern int MFCreateMediaType(out IMFMediaType type);
    [DllImport("mfplat.dll")] public static extern int MFCreateMemoryBuffer(int max, out IMFMediaBuffer buffer);
    [DllImport("mfplat.dll")] public static extern int MFCreateSample(out IMFSample sample);
    [DllImport("mfreadwrite.dll", CharSet = CharSet.Unicode)]
    public static extern int MFCreateSinkWriterFromURL(string url, IntPtr byteStream, IMFAttributes attrs, out IMFSinkWriter writer);

    public static readonly Guid MF_TRANSCODE_CONTAINERTYPE = new("150ff23f-4abc-478b-ac4f-e1916fba1cca");
    public static readonly Guid MFTranscodeContainerType_FMPEG4 = new("9ba876f1-419f-4b77-a1e0-35959d9d4004");
    public static readonly Guid MF_MT_MAJOR_TYPE = new("48eba18e-f8c9-4687-bf11-0a74c9f96a8f");
    public static readonly Guid MF_MT_SUBTYPE = new("f7e34c9a-42e8-4714-b74b-cb29d72c35e5");
    public static readonly Guid MF_MT_AVG_BITRATE = new("20332624-fb0d-4d9e-bd0d-cbf6786c102e");
    public static readonly Guid MF_MT_INTERLACE_MODE = new("e2724bb8-e676-4806-b4b2-a8d6efb44ccd");
    public static readonly Guid MF_MT_FRAME_SIZE = new("1652c33d-d6b2-4012-b834-72030849a37d");
    public static readonly Guid MF_MT_FRAME_RATE = new("c459a2e8-3d2c-4e44-b132-fee5156c7bb0");
    public static readonly Guid MF_MT_PIXEL_ASPECT_RATIO = new("c6376a1e-8d0a-4027-be45-6d9a0ad39bb6");
    public static readonly Guid MF_MT_DEFAULT_STRIDE = new("644b4e48-1e02-4516-b0eb-c01ca9d49ac6");
    public static readonly Guid MF_MT_MPEG2_PROFILE = new("ad76a80b-2d5c-4e0b-b375-64e520137036");
    public static readonly Guid MF_MT_AUDIO_NUM_CHANNELS = new("37e48bf5-645e-4c5b-89de-ada9e29b696a");
    public static readonly Guid MF_MT_AUDIO_SAMPLES_PER_SECOND = new("5faeeae7-0290-4c31-9e8a-c534f68d9dba");
    public static readonly Guid MF_MT_AUDIO_BITS_PER_SAMPLE = new("f2deb57f-40fa-4764-aa33-ed4f2d1ff669");
    public static readonly Guid MF_MT_AUDIO_AVG_BYTES_PER_SECOND = new("1aab75c8-cfef-451c-ab95-ac034b8e1731");
    public static readonly Guid MF_MT_AUDIO_BLOCK_ALIGNMENT = new("322de230-9eeb-43bd-ab7a-ff412251541d");
    public static readonly Guid MF_READWRITE_ENABLE_HARDWARE_TRANSFORMS = new("a634a91c-822b-41b9-a494-4de4643612b0");
    public static readonly Guid MFMediaType_Video = new("73646976-0000-0010-8000-00AA00389B71");
    public static readonly Guid MFMediaType_Audio = new("73647561-0000-0010-8000-00AA00389B71");
    public static readonly Guid MFVideoFormat_H264 = new("34363248-0000-0010-8000-00AA00389B71");
    public static readonly Guid MFVideoFormat_RGB32 = new("00000016-0000-0010-8000-00AA00389B71");
    public static readonly Guid MFAudioFormat_AAC = new("00001610-0000-0010-8000-00AA00389B71");
    public static readonly Guid MFAudioFormat_PCM = new("00000001-0000-0010-8000-00AA00389B71");
}

[ComImport, Guid("2cd2d921-c447-44a7-a13c-4adabfc247e3"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IMFAttributes
{
    void GetItem(); void GetItemType(); void CompareItem(); void Compare(); void GetUINT32(); void GetUINT64(); void GetDouble();
    void GetGUID(); void GetStringLength(); void GetString(); void GetAllocatedString(); void GetBlobSize(); void GetBlob();
    void GetAllocatedBlob(); void GetUnknown(); void SetItem(); void DeleteItem(); void DeleteAllItems();
    [PreserveSig] int SetUINT32(in Guid key, uint value);
    [PreserveSig] int SetUINT64(in Guid key, ulong value);
    void SetDouble();
    [PreserveSig] int SetGUID(in Guid key, in Guid value);
    void SetString(); void SetBlob(); void SetUnknown(); void LockStore(); void UnlockStore(); void GetCount(); void GetItemByIndex(); void CopyAllItems();
}

[ComImport, Guid("44ae0fa8-ea31-4109-8d2e-4cae4997c555"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IMFMediaType
{
    // IMFAttributes
    void GetItem(); void GetItemType(); void CompareItem(); void Compare(); void GetUINT32(); void GetUINT64(); void GetDouble();
    void GetGUID(); void GetStringLength(); void GetString(); void GetAllocatedString(); void GetBlobSize(); void GetBlob();
    void GetAllocatedBlob(); void GetUnknown(); void SetItem(); void DeleteItem(); void DeleteAllItems();
    [PreserveSig] int SetUINT32(in Guid key, uint value);
    [PreserveSig] int SetUINT64(in Guid key, ulong value);
    void SetDouble();
    [PreserveSig] int SetGUID(in Guid key, in Guid value);
    void SetString(); void SetBlob(); void SetUnknown(); void LockStore(); void UnlockStore(); void GetCount(); void GetItemByIndex(); void CopyAllItems();
    // IMFMediaType
    void GetMajorType(); void IsCompressedFormat(); void IsEqual(); void GetRepresentation(); void FreeRepresentation();
}

[ComImport, Guid("c40a00f2-b93a-4d80-ae8c-5a1c634f58e4"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IMFSample
{
    // IMFAttributes
    void GetItem(); void GetItemType(); void CompareItem(); void Compare(); void GetUINT32(); void GetUINT64(); void GetDouble();
    void GetGUID(); void GetStringLength(); void GetString(); void GetAllocatedString(); void GetBlobSize(); void GetBlob();
    void GetAllocatedBlob(); void GetUnknown(); void SetItem(); void DeleteItem(); void DeleteAllItems(); void SetUINT32();
    void SetUINT64(); void SetDouble(); void SetGUID(); void SetString(); void SetBlob(); void SetUnknown(); void LockStore();
    void UnlockStore(); void GetCount(); void GetItemByIndex(); void CopyAllItems();
    // IMFSample
    void GetSampleFlags(); void SetSampleFlags(); void GetSampleTime();
    [PreserveSig] int SetSampleTime(long time);
    void GetSampleDuration();
    [PreserveSig] int SetSampleDuration(long duration);
    void GetBufferCount(); void GetBufferByIndex(); void ConvertToContiguousBuffer();
    [PreserveSig] int AddBuffer(IMFMediaBuffer buffer);
    void RemoveBufferByIndex(); void RemoveAllBuffers(); void GetTotalLength(); void CopyToBuffer();
}

[ComImport, Guid("045FA593-8799-42b8-BC8D-8968C6453507"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IMFMediaBuffer
{
    [PreserveSig] int Lock(out IntPtr buffer, out int maxLength, out int currentLength);
    [PreserveSig] int Unlock();
    void GetCurrentLength();
    [PreserveSig] int SetCurrentLength(int length);
    void GetMaxLength();
}

[ComImport, Guid("3137f1cd-fe5e-4805-a5d8-fb477448cb3d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IMFSinkWriter
{
    [PreserveSig] int AddStream(IMFMediaType type, out int stream);
    [PreserveSig] int SetInputMediaType(int stream, IMFMediaType type, IntPtr encodingParams);
    [PreserveSig] int BeginWriting();
    [PreserveSig] int WriteSample(int stream, IMFSample sample);
    void SendStreamTick(); void PlaceMarker(); void NotifyEndOfSegment(); void Flush();
    [PreserveSig] int Finalize_();
    void GetServiceForStream(); void GetStatistics();
}
