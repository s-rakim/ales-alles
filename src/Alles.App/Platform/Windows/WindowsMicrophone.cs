using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Alles.Core.Speech;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace Alles.App.Platform.Windows;

[SupportedOSPlatform("windows")]
sealed class WindowsMicrophone : IMicrophoneStream
{
    const int AccessDenied = unchecked((int)0x80070005);
    readonly WasapiRecorder _capture;
    readonly Resampler _resampler;
    volatile bool _closing;

    public event Action<float[]>? Samples;
    public event Action? Lost;

    public static IReadOnlyList<Microphone> List()
    {
        var found = new List<Microphone> { new(null, "Windows default") };
        try
        {
            using var devices = new MMDeviceEnumerator();
            foreach (var d in devices.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active))
                found.Add(new Microphone(d.ID, d.FriendlyName));
        }
        catch (COMException) { /* no audio service: the default entry explains itself when used */ }
        return found;
    }

    public WindowsMicrophone(string? id)
    {
        try
        {
            using var devices = new MMDeviceEnumerator();
            MMDevice? device = null;
            // A chosen microphone that is unplugged falls back to the default one.
            if (id is not null) try { device = devices.GetDevice(id) is { State: DeviceState.Active } d ? d : null; } catch (COMException) { }
            device ??= devices.HasDefaultAudioEndpoint(DataFlow.Capture, Role.Communications)
                ? devices.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Communications)
                : throw new UserProblem("No microphone found. Plug one in and try again");
            _capture = new WasapiRecorderBuilder().WithDevice(device).WithSharedMode().WithEventSync().WithBufferLength(40).Build();
            _resampler = new Resampler(_capture.WaveFormat.SampleRate);
            _capture.DataAvailable += OnData;
            _capture.RecordingStopped += (_, _) => { if (!_closing) Lost?.Invoke(); };
            _capture.StartRecording();
        }
        catch (Exception e) when (e is UnauthorizedAccessException || e.HResult == AccessDenied)
        {
            throw new UserProblem("Microphone access is off. Turn it on in Windows Settings, Privacy");
        }
        catch (COMException)
        {
            throw new UserProblem("The microphone is busy in another app");
        }
    }

    void OnData(ReadOnlySpan<byte> bytes, AudioClientBufferFlags flags, long position, long time)
    {
        var format = _capture.WaveFormat;
        var channels = format.Channels;
        float[] mono;
        if (format.BitsPerSample == 32)
        {
            var data = MemoryMarshal.Cast<byte, float>(bytes);
            mono = new float[data.Length / channels];
            for (var i = 0; i < mono.Length; i++)
            {
                for (var c = 0; c < channels; c++) mono[i] += data[i * channels + c];
                mono[i] /= channels;
            }
        }
        else
        {
            var data = MemoryMarshal.Cast<byte, short>(bytes);
            mono = new float[data.Length / channels];
            for (var i = 0; i < mono.Length; i++)
            {
                for (var c = 0; c < channels; c++) mono[i] += data[i * channels + c] / 32768f;
                mono[i] /= channels;
            }
        }
        if (_resampler.Process(mono) is { Length: > 0 } ready) Samples?.Invoke(ready);
    }

    public void Dispose()
    {
        _closing = true;
        _capture.DataAvailable -= OnData;
        _capture.StopRecording();
        _capture.Dispose();
    }
}
