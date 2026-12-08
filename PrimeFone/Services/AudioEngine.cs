using NAudio.Codecs;
using NAudio.Wave;

namespace PrimeFone.Services;

/// <summary>
/// Captures the microphone and plays the remote audio, both as 8 kHz / 16-bit / mono PCM,
/// and converts to and from G.711 (PCMU / PCMA).
/// </summary>
public sealed class AudioEngine : IDisposable
{
    public const int SampleRate = 8000;
    public const int FrameSamples = 160;          // 20 ms
    const int FrameBytes = FrameSamples * 2;

    readonly int _inputDevice;
    readonly int _outputDevice;
    WaveInEvent? _in;
    WaveOutEvent? _out;
    BufferedWaveProvider? _playBuffer;
    readonly List<byte> _pending = new();
    readonly object _lock = new();

    public bool Muted { get; set; }

    /// <summary>Raised every 20 ms with 160 PCM samples (silence while muted).</summary>
    public event Action<short[]>? FrameCaptured;

    public AudioEngine(int inputDevice = -1, int outputDevice = -1)
    {
        _inputDevice = inputDevice;
        _outputDevice = outputDevice;
    }

    public void Start()
    {
        var format = new WaveFormat(SampleRate, 16, 1);

        _playBuffer = new BufferedWaveProvider(format)
        {
            BufferDuration = TimeSpan.FromSeconds(1),
            DiscardOnBufferOverflow = true,
        };
        _out = new WaveOutEvent { DeviceNumber = _outputDevice, DesiredLatency = 100, NumberOfBuffers = 3 };
        _out.Init(_playBuffer);
        _out.Play();

        if (WaveInEvent.DeviceCount > 0)
        {
            _in = new WaveInEvent
            {
                DeviceNumber = _inputDevice,
                WaveFormat = format,
                BufferMilliseconds = 20,
                NumberOfBuffers = 4,
            };
            _in.DataAvailable += OnData;
            _in.StartRecording();
        }
    }

    void OnData(object? sender, WaveInEventArgs e)
    {
        lock (_lock)
        {
            for (int i = 0; i < e.BytesRecorded; i++) _pending.Add(e.Buffer[i]);
            while (_pending.Count >= FrameBytes)
            {
                var frame = new short[FrameSamples];
                if (!Muted)
                {
                    for (int s = 0; s < FrameSamples; s++)
                        frame[s] = (short)(_pending[s * 2] | (_pending[s * 2 + 1] << 8));
                }
                _pending.RemoveRange(0, FrameBytes);
                FrameCaptured?.Invoke(frame);
            }
        }
    }

    /// <summary>Queues decoded remote audio for playback.</summary>
    public void Play(short[] samples)
    {
        if (_playBuffer is null) return;
        var bytes = new byte[samples.Length * 2];
        Buffer.BlockCopy(samples, 0, bytes, 0, bytes.Length);
        _playBuffer.AddSamples(bytes, 0, bytes.Length);
    }

    public static byte[] Encode(short[] pcm, bool alaw)
    {
        var o = new byte[pcm.Length];
        for (int i = 0; i < pcm.Length; i++)
            o[i] = alaw ? ALawEncoder.LinearToALawSample(pcm[i]) : MuLawEncoder.LinearToMuLawSample(pcm[i]);
        return o;
    }

    public static short[] Decode(byte[] g711, bool alaw)
    {
        var o = new short[g711.Length];
        for (int i = 0; i < g711.Length; i++)
            o[i] = alaw ? ALawDecoder.ALawToLinearSample(g711[i]) : MuLawDecoder.MuLawToLinearSample(g711[i]);
        return o;
    }

    public static IReadOnlyList<string> InputDevices()
    {
        var list = new List<string>();
        for (int i = 0; i < WaveInEvent.DeviceCount; i++) list.Add(WaveInEvent.GetCapabilities(i).ProductName);
        return list;
    }

    public static IReadOnlyList<string> OutputDevices()
    {
        var list = new List<string>();
        for (int i = 0; i < WaveOut.DeviceCount; i++) list.Add(WaveOut.GetCapabilities(i).ProductName);
        return list;
    }

    public void Dispose()
    {
        try { _in?.StopRecording(); } catch { }
        _in?.Dispose();
        try { _out?.Stop(); } catch { }
        _out?.Dispose();
        _in = null;
        _out = null;
    }
}
