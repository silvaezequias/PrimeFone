using NAudio.Wave;

namespace PrimeFone.Services;

/// <summary>Plays the incoming-call ringtone and the outgoing ringback tone.</summary>
public sealed class Tones : IDisposable
{
    WaveOutEvent? _out;
    readonly object _lock = new();

    public void PlayRingtone(int device = -1) => Start(new PatternProvider(
        new[] { 660.0, 880.0 }, onMs: 400, offMs: 200, cycles: 2, restMs: 2000, volume: 0.25f), device);

    /// <summary>Brazilian ringback: 425 Hz, 1 s on, 4 s off.</summary>
    public void PlayRingback(int device = -1) => Start(new PatternProvider(
        new[] { 425.0 }, onMs: 1000, offMs: 0, cycles: 1, restMs: 4000, volume: 0.12f), device);

    void Start(ISampleProvider provider, int device)
    {
        lock (_lock)
        {
            StopInternal();
            try
            {
                _out = new WaveOutEvent { DeviceNumber = device, DesiredLatency = 150 };
                _out.Init(provider);
                _out.Play();
            }
            catch
            {
                StopInternal();
            }
        }
    }

    public void Stop()
    {
        lock (_lock) StopInternal();
    }

    void StopInternal()
    {
        try { _out?.Stop(); } catch { }
        _out?.Dispose();
        _out = null;
    }

    public void Dispose() => Stop();

    sealed class PatternProvider : ISampleProvider
    {
        readonly double[] _freqs;
        readonly int _on, _off, _cycles, _rest;
        readonly float _vol;
        readonly int _period;
        long _n;

        public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(16000, 1);

        public PatternProvider(double[] freqs, int onMs, int offMs, int cycles, int restMs, float volume)
        {
            int sr = WaveFormat.SampleRate;
            _freqs = freqs;
            _on = onMs * sr / 1000;
            _off = offMs * sr / 1000;
            _cycles = cycles;
            _rest = restMs * sr / 1000;
            _vol = volume;
            _period = (_on + _off) * _cycles - _off + _rest;
        }

        public int Read(float[] buffer, int offset, int count)
        {
            int sr = WaveFormat.SampleRate;
            for (int i = 0; i < count; i++, _n++)
            {
                long p = _n % _period;
                float v = 0;
                int burst = _on + _off;
                long cyc = p / burst, pos = p % burst;
                if (cyc < _cycles && pos < _on)
                {
                    int freq = (int)((p / burst) % _freqs.Length);
                    double env = Math.Min(1.0, Math.Min(pos, _on - pos) / (sr * 0.01)); // 10 ms fade
                    v = (float)(Math.Sin(2 * Math.PI * _freqs[freq] * _n / sr) * env * _vol);
                }
                buffer[offset + i] = v;
            }
            return count;
        }
    }
}
