using System.Numerics;

namespace Alles.Core.Speech;

/// <summary>Streams mono audio from any whole-number rate to 16 kHz through a windowed-sinc low-pass filter.</summary>
public sealed class Resampler
{
    const int Lobes = 24;
    const double PassBand = 0.96;

    readonly int _up, _down, _taps;
    readonly float[][] _filters;
    float[] _input;
    int _count, _start, _phase;

    public Resampler(int inputRate)
    {
        var common = (int)BigInteger.GreatestCommonDivisor(inputRate, SpeechEngine.SampleRate);
        (_up, _down) = (SpeechEngine.SampleRate / common, inputRate / common);
        var stretch = Math.Max(1, (double)_down / _up);
        var reach = Lobes * stretch;
        _taps = 2 * (int)Math.Ceiling(reach);
        // An output sample can fall at only a few positions between input samples, so each gets a ready-made filter.
        _filters = [.. Enumerable.Range(0, _up).Select(phase =>
        {
            var filter = new double[_taps];
            for (var i = 0; i < _taps; i++)
            {
                var x = i - (_taps / 2 - 1) - (double)phase / _up;
                if (Math.Abs(x) >= reach) continue;
                var angle = Math.PI * x * PassBand / stretch;
                filter[i] = (Math.Abs(angle) < 1e-9 ? 1 : Math.Sin(angle) / angle) * (0.5 + 0.5 * Math.Cos(Math.PI * x / reach));
            }
            var sum = filter.Sum();
            return filter.Select(f => (float)(f / sum)).ToArray();
        })];
        _input = new float[_taps * 8];
        _count = _taps / 2;
    }

    public float[] Process(ReadOnlySpan<float> samples)
    {
        if (_up == _down) return samples.ToArray();
        if (_count + samples.Length > _input.Length)
        {
            var kept = _input.AsSpan(_start, _count - _start);
            var room = kept.Length + samples.Length <= _input.Length ? _input : new float[(kept.Length + samples.Length) * 2];
            kept.CopyTo(room);
            (_input, _count, _start) = (room, kept.Length, 0);
        }
        samples.CopyTo(_input.AsSpan(_count));
        _count += samples.Length;

        var output = new List<float>(samples.Length * _up / _down + 2);
        while (_start + _taps <= _count)
        {
            output.Add(Dot(_input.AsSpan(_start, _taps), _filters[_phase]));
            _phase += _down;
            _start += _phase / _up;
            _phase %= _up;
        }
        return [.. output];
    }

    static float Dot(ReadOnlySpan<float> a, ReadOnlySpan<float> b)
    {
        var sum = Vector<float>.Zero;
        var i = 0;
        for (; i + Vector<float>.Count <= a.Length; i += Vector<float>.Count) sum += new Vector<float>(a[i..]) * new Vector<float>(b[i..]);
        var total = Vector.Sum(sum);
        for (; i < a.Length; i++) total += a[i] * b[i];
        return total;
    }
}
