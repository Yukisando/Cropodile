using System.Runtime.InteropServices;

namespace Cropodile.Capture;

// Records what the PC plays (WASAPI loopback on the default output device), never the microphone. Delivers 16-bit
// PCM with a timestamp on the recording clock. Windows sends nothing while nothing plays, so gaps are filled with
// silence to keep sound and picture in sync.
public sealed class LoopbackAudio : IDisposable
{
    public Mp4Writer.AudioFormat Format { get; }

    readonly IAudioClient _client;
    readonly IAudioCaptureClient _capture;
    readonly bool _float;
    readonly int _channels, _bits;
    Thread? _thread;
    volatile bool _stop;
    long _framesOut;

    // Returns null when there is no output device or its format cannot be used (then the clip is silent).
    public static LoopbackAudio? TryOpen()
    {
        try { LastError = null; return new LoopbackAudio(); }
        catch (Exception e) { LastError = e.Message; return null; }
    }

    public static string? LastError { get; private set; }

    LoopbackAudio()
    {
        var enumerator = (IMMDeviceEnumerator)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E"))!)!;
        Check(enumerator.GetDefaultAudioEndpoint(0 /* eRender */, 0 /* eConsole */, out var dev));
        var device = (IMMDevice)dev;
        var iid = typeof(IAudioClient).GUID;
        Check(device.Activate(ref iid, 1 /* CLSCTX_INPROC_SERVER */, IntPtr.Zero, out var obj));
        _client = (IAudioClient)obj;
        Check(_client.GetMixFormat(out var fmt));
        try
        {
            ushort tag = (ushort)Marshal.ReadInt16(fmt, 0);
            _channels = Marshal.ReadInt16(fmt, 2);
            int rate = Marshal.ReadInt32(fmt, 4);
            _bits = Marshal.ReadInt16(fmt, 14);
            // WAVE_FORMAT_IEEE_FLOAT, or EXTENSIBLE whose sub-format starts with 3 (float) / 1 (PCM)
            _float = tag == 3 || (tag == 0xFFFE && Marshal.ReadInt16(fmt, 24) == 3);
            if (rate is not (44100 or 48000) || _channels is < 1 or > 8 || (!_float && _bits != 16) || (_float && _bits != 32))
                throw new NotSupportedException("Audio format not supported.");
            Format = new Mp4Writer.AudioFormat(rate, Math.Min(_channels, 2));
            Check(_client.Initialize(0 /* shared */, 0x00020000 /* LOOPBACK */, 2_000_000 /* 200 ms */, 0, fmt, IntPtr.Zero));
        }
        finally { Marshal.FreeCoTaskMem(fmt); }
        var cid = typeof(IAudioCaptureClient).GUID;
        Check(_client.GetService(ref cid, out var cap));
        _capture = (IAudioCaptureClient)cap;
    }

    // Starts delivering audio; startTicks is the recording clock's zero (Stopwatch ticks).
    public void Start(Action<short[], long> deliver, Func<long> elapsed100ns)
    {
        Check(_client.Start());
        _thread = new Thread(() => Loop(deliver, elapsed100ns)) { IsBackground = true, Name = "Cropodile audio" };
        _thread.SetApartmentState(ApartmentState.MTA);
        _thread.Start();
    }

    void Loop(Action<short[], long> deliver, Func<long> elapsed)
    {
        int outCh = Format.Channels, rate = Format.SampleRate;
        while (!_stop)
        {
            Thread.Sleep(10);
            while (_capture.GetNextPacketSize(out uint packet) >= 0 && packet > 0)
            {
                if (_capture.GetBuffer(out var data, out uint frames, out uint flags, out _, out _) < 0) break;
                var pcm = new short[frames * outCh];
                if ((flags & 2) == 0) // not AUDCLNT_BUFFERFLAGS_SILENT
                    unsafe
                    {
                        for (int f = 0; f < frames; f++)
                            for (int c = 0; c < outCh; c++)
                            {
                                int src = f * _channels + c;
                                pcm[f * outCh + c] = _float
                                    ? (short)Math.Clamp(((float*)data)[src] * 32767f, -32768f, 32767f)
                                    : ((short*)data)[src];
                            }
                    }
                _capture.ReleaseBuffer(frames);
                Emit(pcm, frames, deliver);
            }
            // nothing playing: pad with silence up to "now" (minus a little slack for packets in flight)
            long due = (elapsed() - 600_000) * rate / 10_000_000;
            if (due - _framesOut > rate / 50)
            {
                long gap = due - _framesOut;
                Emit(new short[gap * outCh], (uint)gap, deliver);
            }
        }
    }

    void Emit(short[] pcm, uint frames, Action<short[], long> deliver)
    {
        long time = _framesOut * 10_000_000 / Format.SampleRate;
        _framesOut += frames;
        deliver(pcm, time);
    }

    public void Stop()
    {
        _stop = true;
        _thread?.Join(1000);
        try { _client.Stop(); } catch { }
    }

    public void Dispose()
    {
        Stop();
        try { Marshal.ReleaseComObject(_capture); } catch { }
        try { Marshal.ReleaseComObject(_client); } catch { }
    }

    static void Check(int hr)
    {
        if (hr < 0) Marshal.ThrowExceptionForHR(hr);
    }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceEnumerator
    {
        void EnumAudioEndpoints();
        [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, [MarshalAs(UnmanagedType.IUnknown)] out object device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object iface);
    }

    [ComImport, Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioClient
    {
        [PreserveSig] int Initialize(int shareMode, int streamFlags, long bufferDuration, long periodicity, IntPtr format, IntPtr sessionGuid);
        void GetBufferSize(); void GetStreamLatency(); void GetCurrentPadding(); void IsFormatSupported();
        [PreserveSig] int GetMixFormat(out IntPtr format);
        void GetDevicePeriod();
        [PreserveSig] int Start();
        [PreserveSig] int Stop();
        void Reset(); void SetEventHandle();
        [PreserveSig] int GetService(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object service);
    }

    [ComImport, Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioCaptureClient
    {
        [PreserveSig] int GetBuffer(out IntPtr data, out uint frames, out uint flags, out ulong devicePosition, out ulong qpcPosition);
        [PreserveSig] int ReleaseBuffer(uint frames);
        [PreserveSig] int GetNextPacketSize(out uint frames);
    }
}
