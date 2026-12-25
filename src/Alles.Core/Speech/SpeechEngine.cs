using System.Collections.Concurrent;
using SherpaOnnx;

namespace Alles.Core.Speech;

/// <summary>
/// Listens to 16 kHz mono audio, splits it at pauses and recognises each piece on this PC. All model work happens on
/// one background thread, which also raises <see cref="Heard"/>.
/// </summary>
public sealed class SpeechEngine : IDisposable
{
    public const int SampleRate = 16000;
    const int Window = 512;
    const float LongestBreath = 18;

    readonly OfflineRecognizer _recognizer;
    readonly VoiceActivityDetector _detector;
    readonly BlockingCollection<Action> _work = [];
    readonly Thread _thread;
    readonly List<float> _buffer = new(Window * 4);
    bool _speaking;

    public event Action<string, double>? Heard;
    public event Action<bool>? SpeakingChanged;
    /// <summary>Raised after <see cref="Finish"/> once everything said has been recognised.</summary>
    public event Action? Finished;
    public event Action<Exception>? Failed;

    /// <summary>Loads the model, which takes a few seconds. Call from a background thread.</summary>
    public SpeechEngine(SpeechModel model, string folder, string detectorPath, double pauseSeconds)
    {
        string At(string name) => Path.Combine(folder, name);
        var config = new OfflineRecognizerConfig();
        config.ModelConfig.Tokens = At("tokens.txt");
        config.ModelConfig.NumThreads = Math.Clamp(Environment.ProcessorCount / 2, 1, 6);
        if (model.Kind == ModelKind.Parakeet)
        {
            config.ModelConfig.Transducer.Encoder = At("encoder.int8.onnx");
            config.ModelConfig.Transducer.Decoder = At("decoder.int8.onnx");
            config.ModelConfig.Transducer.Joiner = At("joiner.int8.onnx");
            config.ModelConfig.ModelType = "nemo_transducer";
        }
        else
        {
            config.ModelConfig.Moonshine.Preprocessor = At("preprocess.onnx");
            config.ModelConfig.Moonshine.Encoder = At("encode.int8.onnx");
            config.ModelConfig.Moonshine.UncachedDecoder = At("uncached_decode.int8.onnx");
            config.ModelConfig.Moonshine.CachedDecoder = At("cached_decode.int8.onnx");
        }
        _recognizer = new OfflineRecognizer(config);

        var vad = new VadModelConfig { SampleRate = SampleRate, NumThreads = 1 };
        vad.SileroVad.Model = detectorPath;
        vad.SileroVad.WindowSize = Window;
        vad.SileroVad.MinSilenceDuration = (float)Math.Clamp(pauseSeconds, 0.2, 3);
        vad.SileroVad.MinSpeechDuration = 0.15f;
        vad.SileroVad.MaxSpeechDuration = LongestBreath;
        _detector = new VoiceActivityDetector(vad, 60);

        _thread = new Thread(Loop) { IsBackground = true, Name = "Speech" };
        _thread.Start();
    }

    void Loop()
    {
        foreach (var job in _work.GetConsumingEnumerable())
        {
            try { job(); }
            catch (Exception e) { Failed?.Invoke(e); }
        }
    }

    public void Push(float[] samples) { if (!_work.IsAddingCompleted) _work.Add(() => Accept(samples)); }

    /// <summary>Recognises whatever is left without waiting for a pause.</summary>
    public void Finish() => _work.Add(() =>
    {
        if (_buffer.Count > 0)
        {
            while (_buffer.Count < Window) _buffer.Add(0);
            _detector.AcceptWaveform([.. _buffer]);
            _buffer.Clear();
        }
        _detector.Flush();
        Drain();
        _detector.Reset();
        SetSpeaking(false);
        Finished?.Invoke();
    });

    void Accept(float[] samples)
    {
        _buffer.AddRange(samples);
        var at = 0;
        for (; at + Window <= _buffer.Count; at += Window) _detector.AcceptWaveform([.. _buffer.GetRange(at, Window)]);
        _buffer.RemoveRange(0, at);
        SetSpeaking(_detector.IsSpeechDetected());
        Drain();
    }

    void SetSpeaking(bool speaking)
    {
        if (_speaking == speaking) return;
        _speaking = speaking;
        SpeakingChanged?.Invoke(speaking);
    }

    void Drain()
    {
        while (!_detector.IsEmpty())
        {
            var samples = _detector.Front().Samples;
            _detector.Pop();
            var text = Recognize(samples);
            if (text.Length > 0) Heard?.Invoke(text, (double)samples.Length / SampleRate);
        }
    }

    string Recognize(float[] samples)
    {
        using var stream = _recognizer.CreateStream();
        stream.AcceptWaveform(SampleRate, samples);
        _recognizer.Decode(stream);
        return stream.Result.Text.Trim();
    }

    public void Dispose()
    {
        _work.CompleteAdding();
        if (Thread.CurrentThread != _thread) _thread.Join(TimeSpan.FromSeconds(5));
        _detector.Dispose();
        _recognizer.Dispose();
    }
}
