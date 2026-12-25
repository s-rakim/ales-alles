using System.Formats.Tar;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using Alles.Core.Speech;
using ICSharpCode.SharpZipLib.BZip2;

namespace Alles.Tests;

public class ResamplerTests
{
    /// <summary>Loudness of a pure tone after conversion, fed in 10 ms pieces as a microphone would.</summary>
    static double Convert(int rate, double hz)
    {
        var resampler = new Resampler(rate);
        var output = new List<float>();
        var piece = rate / 100;
        for (var c = 0; c < 100; c++)
            output.AddRange(resampler.Process([.. Enumerable.Range(c * piece, piece).Select(i => (float)Math.Sin(2 * Math.PI * hz * i / rate))]));
        Assert.InRange(output.Count, SpeechEngine.SampleRate - 60, SpeechEngine.SampleRate);
        return Math.Sqrt(2 * output.Skip(2000).Take(12000).Average(s => (double)s * s));
    }

    [Theory, InlineData(48000), InlineData(44100), InlineData(96000), InlineData(32000)]
    public void Speech_passes_unchanged_and_anything_higher_is_removed(int rate)
    {
        foreach (var hz in new[] { 150, 1000, 4000, 7000 }) Assert.Equal(1, Convert(rate, hz), 0.02);
        Assert.Equal(0, Convert(rate, 9000), 0.01);
    }

    [Fact]
    public void Slow_headset_microphones_are_stretched() => Assert.Equal(1, Convert(8000, 1000), 0.02);
}

public sealed class InstallerTests : IDisposable
{
    readonly string _folder = Directory.CreateTempSubdirectory("alles-models").FullName;
    public void Dispose() => Directory.Delete(_folder, true);

    sealed class Server(byte[] body) : HttpMessageHandler
    {
        public List<string?> Ranges { get; } = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            Ranges.Add(request.Headers.Range?.ToString());
            var from = (int?)request.Headers.Range?.Ranges.First().From;
            return Task.FromResult(new HttpResponseMessage(from is null ? HttpStatusCode.OK : HttpStatusCode.PartialContent) { Content = new ByteArrayContent(body[(from ?? 0)..]) });
        }
    }

    static byte[] Pack(params (string Name, string Text)[] files)
    {
        using var memory = new MemoryStream();
        using (var zip = new BZip2OutputStream(memory) { IsStreamOwner = false })
        using (var tar = new TarWriter(zip))
            foreach (var (name, text) in files)
                tar.WriteEntry(new PaxTarEntry(TarEntryType.RegularFile, name) { DataStream = new MemoryStream(Encoding.UTF8.GetBytes(text)) });
        return memory.ToArray();
    }

    static SpeechModel Model(byte[] archive, string expected) => new("test", "", "", "", ModelKind.Parakeet, "", "",
        [new("tokens.txt", expected.Length, System.Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(expected))))])
    { Archive = "https://example.com/model.tar.bz2", ArchiveBytes = archive.Length };

    [Fact]
    public async Task A_packed_model_is_unpacked_and_nothing_else_is_written()
    {
        var archive = Pack(("model/readme.md", "hello"), ("../../escape.txt", "bad"), ("model/tokens.txt", "right"));
        var model = Model(archive, "right");
        var installer = new ModelInstaller(_folder, new HttpClient(new Server(archive)));
        await installer.InstallAsync(model, new Progress<double>(), default);
        Assert.True(installer.IsInstalled(model));
        Assert.Equal(["tokens.txt"], Directory.GetFiles(_folder, "*", SearchOption.AllDirectories).Select(Path.GetFileName));
    }

    [Fact]
    public async Task An_interrupted_download_continues_where_it_stopped()
    {
        var archive = Pack(("model/tokens.txt", "right"));
        var model = Model(archive, "right");
        var server = new Server(archive);
        var installer = new ModelInstaller(_folder, new HttpClient(server));
        Directory.CreateDirectory(installer.FolderOf(model));
        File.WriteAllBytes(Path.Combine(installer.FolderOf(model), "download.part"), archive[..20]);
        await installer.InstallAsync(model, new Progress<double>(), default);
        Assert.Equal(["bytes=20-"], server.Ranges);
        Assert.True(installer.IsInstalled(model));
    }

    [Fact]
    public async Task A_damaged_model_is_refused()
    {
        var archive = Pack(("model/tokens.txt", "wrong"));
        var installer = new ModelInstaller(_folder, new HttpClient(new Server(archive)));
        await Assert.ThrowsAsync<InvalidDataException>(() => installer.InstallAsync(Model(archive, "right"), new Progress<double>(), default));
        Assert.Empty(Directory.GetFiles(_folder, "*", SearchOption.AllDirectories));
    }
}
