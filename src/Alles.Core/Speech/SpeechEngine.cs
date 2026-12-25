using System.Collections.Concurrent;
using System.Diagnostics;
using SherpaOnnx;

namespace Alles.Core.Speech;

/// <summary>How long a phrase took to recognise.</summary>
public readonly record struct Timing(double SpeechSeconds, double WorkSeconds);

/// <summary>
/// Listens to 16 kHz mono audio, splits it at pauses and recognises each phrase on this PC.
/// One thread follows the audio. Another recognises, and raises <see cref="Heard"/> in the order things were said.
/// </summary>
/// <remarks>
/// A short breather after speech is enough to start recognising. If the pause then lasts long enough to end the phrase,
/// the text is usually ready. If the speaker carries on, that draft is thrown away and the phrase grows.
/// </remarks>
public sealed class SpeechEngine : IDisposable
{
    public const int SampleRate = 16000;
    const int Window = 512;
    // The detector marks speech tightly. Without audio on either side, soft first and last sounds get cut off.
    const int Lead = SampleRate * 40 / 100, Tail = SampleRate * 25 / 100;
    const float Breather = 0.2f, LongestStretch = 18;
    /// <summary>A phrase this long ends at the next breather instead of waiting for a full pause.</summary>
    const int LongPhrase = SampleRate * 8;
    /// <summary>On a slow PC a draft that gets thrown away would hold up the real one, so skip drafts expected to take longer.</summary>
    const double LongestDraft = 3;

    sealed class Draft(float[] audio)
    {
        public float[] Audio => audio;
        public volatile bool Dropped;
        public string? Text;
    }

    readonly OfflineRecognizer _recognizer;
    readonly VoiceActivityDetector _detector;
    readonly BlockingCollection<Action> _listening = [], _recognizing = [];
    readonly Thread[] _threads;

    // Positions count samples since the engine started.
    readonly List<float> _pending = new(Window * 4);
    readonly List<float> _audio = [];
    long _audioStart, _heard, _detectorStart, _phraseStart = -1, _speechEnd, _used;
    Draft? _draft;
    double _workPerSecond;

    public event Action<string, double>? Heard;
    /// <summary>Raised after <see cref="Finish"/> once everything said has been recognised.</summary>
    public event Action? Finished;
    public event Action<Exception>? Failed;

    /// <summary>Silence that ends a phrase. Can be changed while listening.</summary>
    public double PauseSeconds { get; set; }
    public Timing? LastPhrase { get; private set; }

    /// <summary>Loads the model, which takes a few seconds. Call from a background thread.</summary>
    public SpeechEngine(SpeechModel model, string folder, string detectorPath, double pauseSeconds, int threads)
    {
        PauseSeconds = pauseSeconds;
        _recognizer = Load(model, folder, threads);

        var vad = new VadModelConfig { SampleRate = SampleRate, NumThreads = 1 };
        vad.SileroVad.Model = detectorPath;
        vad.SileroVad.WindowSize = Window;
        vad.SileroVad.MinSilenceDuration = Breather;
        vad.SileroVad.MinSpeechDuration = 0.1f;
        vad.SileroVad.MaxSpeechDuration = LongestStretch;
        _detector = new VoiceActivityDetector(vad, 60);

        // The first run is always slow, so get it over with. The second shows how fast this PC is.
        Recognize(new float[SampleRate]);
        Recognize(new float[SampleRate * 3]);
        LastPhrase = null;

        _threads = [Work("Listening", _listening), Work("Recognising", _recognizing)];
    }

    /// <summary>
    /// Tries a few thread counts and returns the quickest. More is not always better: slow efficiency cores can hold up
    /// the fast ones, and no rule of thumb gets that right for every processor. Takes a few seconds.
    /// </summary>
    public static int FindBestThreads(SpeechModel model, string folder)
    {
        var (best, bestTime) = (2, double.MaxValue);
        foreach (var threads in new[] { 2, 4, 6, 8 }.Where(t => t <= Math.Max(2, Environment.ProcessorCount)))
        {
            using var recognizer = Load(model, folder, threads);
            Decode(recognizer, new float[SampleRate]);
            var time = Enumerable.Range(0, 3).Min(_ =>
            {
                var clock = Stopwatch.StartNew();
                Decode(recognizer, new float[SampleRate * 4]);
                return clock.Elapsed.TotalSeconds;
            });
            // Extra threads must earn their keep, since they take power away from other apps.
            if (time > bestTime * 0.92) break;
            (best, bestTime) = (threads, time);
        }
        return best;
    }

    static string Decode(OfflineRecognizer recognizer, float[] samples)
    {
        using var stream = recognizer.CreateStream();
        stream.AcceptWaveform(SampleRate, samples);
        recognizer.Decode(stream);
        return stream.Result.Text.Trim();
    }

    static OfflineRecognizer Load(SpeechModel model, string folder, int threads)
    {
        string At(string name) => Path.Combine(folder, name);
        var config = new OfflineRecognizerConfig();
        config.ModelConfig.Tokens = At("tokens.txt");
        config.ModelConfig.NumThreads = threads;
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
        return new OfflineRecognizer(config);
    }

    Thread Work(string name, BlockingCollection<Action> jobs)
    {
        var thread = new Thread(() =>
        {
            foreach (var job in jobs.GetConsumingEnumerable())
            {
                try { job(); }
                catch (Exception e) { Failed?.Invoke(e); }
            }
        }) { IsBackground = true, Name = name };
        thread.Start();
        return thread;
    }

    public void Push(float[] samples) { if (!_listening.IsAddingCompleted) _listening.Add(() => Accept(samples)); }

    /// <summary>Recognises whatever is left without waiting for a pause.</summary>
    public void Finish() => _listening.Add(() =>
    {
        if (_pending.Count > 0) Accept(new float[Window - _pending.Count % Window]);
        _detector.Flush();
        TakeStretches();
        if (_phraseStart >= 0) EndPhrase();
        _detector.Reset();
        _detectorStart = _heard;
        _recognizing.Add(() => Finished?.Invoke());
    });

    void Accept(float[] samples)
    {
        _pending.AddRange(samples);
        var at = 0;
        for (; at + Window <= _pending.Count; at += Window) Step([.. _pending.GetRange(at, Window)]);
        _pending.RemoveRange(0, at);
    }

    void Step(float[] window)
    {
        _audio.AddRange(window);
        _heard += window.Length;
        _detector.AcceptWaveform(window);
        TakeStretches();

        if (_detector.IsSpeechDetected())
        {
            DropDraft();
            return;
        }
        if (_phraseStart < 0)
        {
            // Nothing being said: keep only enough to reach back to a soft start.
            Forget(_heard - SampleRate * 2);
            return;
        }
        var silence = _heard - _speechEnd;
        if (silence >= PauseSeconds * SampleRate || silence >= Tail && _speechEnd - _phraseStart >= LongPhrase) EndPhrase();
        else if (silence >= Tail && _draft is null && (_speechEnd - _phraseStart) / (double)SampleRate * _workPerSecond <= LongestDraft) StartDraft();
    }

    void TakeStretches()
    {
        while (!_detector.IsEmpty())
        {
            var stretch = _detector.Front();
            _detector.Pop();
            var start = _detectorStart + stretch.Start;
            if (_phraseStart < 0) _phraseStart = Math.Max(Math.Max(_used, _audioStart), start - Lead);
            _speechEnd = start + stretch.Samples.Length;
            DropDraft();
        }
    }

    void StartDraft()
    {
        var end = Math.Min(_heard, _speechEnd + Tail);
        var draft = _draft = new Draft([.. _audio.GetRange((int)(_phraseStart - _audioStart), (int)(end - _phraseStart))]);
        _used = end;
        _recognizing.Add(() => { if (!draft.Dropped) draft.Text = Recognize(draft.Audio); });
    }

    void DropDraft()
    {
        if (_draft is null) return;
        _draft.Dropped = true;
        _draft = null;
    }

    void EndPhrase()
    {
        if (_draft is null) StartDraft();
        var draft = _draft!;
        _draft = null;
        _phraseStart = -1;
        Forget(_used);
        _recognizing.Add(() => { if (draft.Text is { Length: > 0 } text) Heard?.Invoke(text, (double)draft.Audio.Length / SampleRate); });
    }

    void Forget(long before)
    {
        var count = (int)Math.Clamp(before - _audioStart, 0, _audio.Count);
        _audio.RemoveRange(0, count);
        _audioStart += count;
    }

    string Recognize(float[] samples)
    {
        var clock = Stopwatch.StartNew();
        var text = Decode(_recognizer, samples);
        LastPhrase = new Timing((double)samples.Length / SampleRate, clock.Elapsed.TotalSeconds);
        _workPerSecond = clock.Elapsed.TotalSeconds / Math.Max(1, LastPhrase.Value.SpeechSeconds);
        return text;
    }

    public void Dispose()
    {
        _listening.CompleteAdding();
        if (_threads[0].Join(TimeSpan.FromSeconds(5))) _recognizing.CompleteAdding();
        if (Thread.CurrentThread != _threads[1]) _threads[1].Join(TimeSpan.FromSeconds(5));
        _detector.Dispose();
        _recognizer.Dispose();
    }
}
