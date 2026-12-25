using System.Buffers.Binary;

namespace Alles.Core.Speech;

/// <summary>Reads 16-bit PCM mono WAV files, used to test dictation without a microphone.</summary>
public static class WavFile
{
    public static float[] Read(string path)
    {
        var bytes = File.ReadAllBytes(path);
        for (var at = 12; at + 8 <= bytes.Length;)
        {
            var size = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(at + 4));
            if (bytes.AsSpan(at, 4).SequenceEqual("fmt "u8))
            {
                var format = bytes.AsSpan(at + 8);
                if (BinaryPrimitives.ReadInt16LittleEndian(format[2..]) != 1 || BinaryPrimitives.ReadInt32LittleEndian(format[4..]) != SpeechEngine.SampleRate
                    || BinaryPrimitives.ReadInt16LittleEndian(format[14..]) != 16)
                    throw new InvalidDataException("Expected 16 kHz, 16-bit, mono audio.");
            }
            else if (bytes.AsSpan(at, 4).SequenceEqual("data"u8))
            {
                var samples = new float[Math.Min(size, bytes.Length - at - 8) / 2];
                for (var i = 0; i < samples.Length; i++)
                    samples[i] = BinaryPrimitives.ReadInt16LittleEndian(bytes.AsSpan(at + 8 + i * 2)) / 32768f;
                return samples;
            }
            at += 8 + size + (size & 1);
        }
        throw new InvalidDataException("No audio found in this file.");
    }
}
