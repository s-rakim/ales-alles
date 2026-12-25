namespace Alles.Core.Speech;

/// <summary>Streams mono audio from any rate down to 16 kHz through a windowed-sinc low-pass filter.</summary>
public sealed class Resampler(int inputRate)
{
    const int HalfWidth = 16;
    readonly double _step = (double)inputRate / SpeechEngine.SampleRate;
    readonly List<float> _input = [.. new float[HalfWidth * 4]];
    double _position = HalfWidth * 4;

    public float[] Process(ReadOnlySpan<float> samples)
    {
        if (inputRate == SpeechEngine.SampleRate) return samples.ToArray();
        _input.AddRange(samples);
        var cutoff = Math.Min(1, 1 / _step) * 0.94;
        var reach = Math.Min(HalfWidth * Math.Max(1, _step), HalfWidth * 4);
        var output = new List<float>((int)(samples.Length / _step) + 2);
        for (; _position + reach < _input.Count; _position += _step)
        {
            double sum = 0, weight = 0;
            for (var i = (int)Math.Ceiling(_position - reach); i <= _position + reach; i++)
            {
                var x = i - _position;
                var sinc = Math.Abs(x) < 1e-9 ? 1 : Math.Sin(Math.PI * x * cutoff) / (Math.PI * x * cutoff);
                var w = sinc * (0.5 + 0.5 * Math.Cos(Math.PI * x / reach));
                if (i >= 0) sum += _input[i] * w;
                weight += w;
            }
            output.Add((float)(sum / weight));
        }
        var drop = Math.Max(0, (int)(_position - reach) - 1);
        _input.RemoveRange(0, drop);
        _position -= drop;
        return [.. output];
    }
}
