using System.Formats.Tar;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using ICSharpCode.SharpZipLib.BZip2;

namespace Alles.Core.Speech;

public enum ModelKind { Parakeet, Moonshine }
public sealed record ModelFile(string Name, long Bytes, string Sha256);

public sealed record SpeechModel(string Id, string Name, string Summary, string Languages, ModelKind Kind, string Repository, string Revision, ModelFile[] Files)
{
    /// <summary>Set when the files come packed in one .tar.bz2 instead of separately.</summary>
    public string? Archive { get; init; }
    public long ArchiveBytes { get; init; }
    /// <summary>No longer offered, but still works for anyone who has it.</summary>
    public bool Retired { get; init; }
    public long DownloadBytes => Archive is null ? Files.Sum(f => f.Bytes) : ArchiveBytes;
    public string Url(ModelFile file) => $"https://huggingface.co/{Repository}/resolve/{Revision}/{file.Name}";
}

/// <summary>Speech models that can be downloaded. Every file is checked against a known fingerprint.</summary>
public static class ModelCatalog
{
    public static readonly SpeechModel[] All =
    [
        new("parakeet-en", "English, most accurate", "Best for daily use. Uses about 1\u00a0GB of memory.", "English", ModelKind.Parakeet,
            "csukuangfj/sherpa-onnx-nemo-parakeet-tdt-0.6b-v2-int8", "c71fb9dd741f3f98f5149db796c59affd29341f3",
            [
                new("encoder.int8.onnx", 652282309, "928beda4b0aeebed5f577a60d7047a798228073fc3d32782ed3e7526f5760353"),
                new("decoder.int8.onnx", 7257753, "4d097bae3bac5c96018d5293ba39f1b657296102b142affda40378f38b020f41"),
                new("joiner.int8.onnx", 1739080, "77a29f3e5ac7d37074e0af465391b80f314015d5b97f0f90c6c7767f1d56f428"),
                new("tokens.txt", 9384, "ec182b70dd42113aff6c5372c75cac58c952443eb22322f57bbd7f53977d497d"),
            ]),
        new("fast-en", "English, fast", "About three times quicker, but makes more mistakes. Best for older PCs.", "English", ModelKind.Parakeet, "", "",
            [
                new("encoder.int8.onnx", 131113202, "0f35509ddeb9b39002fb077d979a9fe74f06eb0bc4dd5c34f512f82e5111d657"),
                new("decoder.int8.onnx", 3955863, "f7c331c5504c2e593c76ed22b728e3f554af6c4a383dde862e719ced08b1da19"),
                new("joiner.int8.onnx", 1411403, "bf7dff69e9f2cdbe9943d70da358f38b361c115ba0105bae7e908e0d6ec782f6"),
                new("tokens.txt", 9953, "450e56bd2f036fe5b6aa821865838cc5aa9d8b0106134ce9a9ba0664abe6cd10"),
            ])
        {
            Archive = "https://github.com/k2-fsa/sherpa-onnx/releases/download/asr-models/sherpa-onnx-nemo-parakeet_tdt_transducer_110m-en-36000-int8.tar.bz2",
            ArchiveBytes = 108035095,
        },
        new("parakeet-multi", "25 European languages", "Detects the language as you speak. Voice commands are in English.",
            "English, Spanish, French, German, Italian, Portuguese, Dutch, Polish, Ukrainian and 16 more", ModelKind.Parakeet,
            "csukuangfj/sherpa-onnx-nemo-parakeet-tdt-0.6b-v3-int8", "1b9656b62082e659d631466eedad15e7fa75b2e0",
            [
                new("encoder.int8.onnx", 653312901, "75746d7d8c3c386eb12e4a853f97bc821c577f2635aba078777ed3466c5dfd2f"),
                new("decoder.int8.onnx", 11845274, "0222a86147299d4dee90edf95b6d13827edb42ad8b7c9cf0b2582f030937c0b5"),
                new("joiner.int8.onnx", 6355277, "cbd02f3696e9944970111fb439d9c3fd365a80374565f13f2b9c7007d253fc98"),
                new("tokens.txt", 93939, "d58544679ea4bc6ac563d1f545eb7d474bd6cfa467f0a6e2c1dc1c7d37e3c35d"),
            ]),
        new("moonshine-en", "English, old light model", "“English, fast” is quicker and makes far fewer mistakes.", "English", ModelKind.Moonshine,
            "csukuangfj/sherpa-onnx-moonshine-base-en-int8", "052b0798ad1bf046a140fdd4efcd9426530fa3f5",
            [
                new("preprocess.onnx", 14077290, "ffa630d395c5ccf76f5d4954be5b882df76aaf6491519ec01fd82ea7a3819fb2"),
                new("encode.int8.onnx", 50311494, "7e38770f776f2e5583a53b052936005df2ba5c833d7e09c2a5fd796b94bf73e2"),
                new("uncached_decode.int8.onnx", 122120451, "c01f4b35093bcac20d352d23a75a539e772964579f9d024a90e5e6f09cae9987"),
                new("cached_decode.int8.onnx", 99983837, "2db74e51cedf64a8b1be3c8192e0bb5e4923af0e90bd9e87f8e8771873f8ea03"),
                new("tokens.txt", 436688, "1165c2aeb9f72f457a83be2d459a09054f27490acd9b41bd43794dfd25e296ea"),
            ]) { Retired = true },
    ];

    public static SpeechModel Find(string id) => All.FirstOrDefault(m => m.Id == id) ?? All[0];
}

public sealed class ModelInstaller(string root, HttpClient? client = null)
{
    // No overall timeout: these are large files and slow connections are fine.
    readonly HttpClient _http = client ?? new HttpClient { Timeout = Timeout.InfiniteTimeSpan };

    public string FolderOf(SpeechModel model) => Path.Combine(root, model.Id);

    public bool IsInstalled(SpeechModel model) =>
        model.Files.All(f => new FileInfo(Path.Combine(FolderOf(model), f.Name)) is { Exists: true } i && i.Length == f.Bytes);

    public void Remove(SpeechModel model)
    {
        if (Directory.Exists(FolderOf(model))) Directory.Delete(FolderOf(model), true);
    }

    /// <summary>Downloads what is missing, continuing a partial download. Files appear only once their checksum matches.</summary>
    public async Task InstallAsync(SpeechModel model, IProgress<double> progress, CancellationToken cancel)
    {
        var folder = Directory.CreateDirectory(FolderOf(model)).FullName;
        if (model.Archive is { } archive)
        {
            var packed = Path.Combine(folder, "download.part");
            await DownloadAsync(archive, packed, model.ArchiveBytes, n => progress.Report(0.95 * n / model.ArchiveBytes), cancel);
            try { await Task.Run(() => Unpack(packed, model, folder, cancel), cancel); }
            finally { if (!cancel.IsCancellationRequested) File.Delete(packed); }
            progress.Report(1);
            return;
        }
        long finished = 0;
        foreach (var file in model.Files)
        {
            var path = Path.Combine(folder, file.Name);
            if (!(File.Exists(path) && new FileInfo(path).Length == file.Bytes))
            {
                var part = path + ".part";
                await DownloadAsync(model.Url(file), part, file.Bytes, n => progress.Report((double)(finished + n) / model.DownloadBytes), cancel);
                await Task.Run(() => Accept(part, file, path), cancel);
            }
            finished += file.Bytes;
            progress.Report((double)finished / model.DownloadBytes);
        }
    }

    static void Unpack(string packed, SpeechModel model, string folder, CancellationToken cancel)
    {
        using var source = new BZip2InputStream(File.OpenRead(packed));
        using var tar = new TarReader(source);
        while (tar.GetNextEntry() is { } entry)
        {
            cancel.ThrowIfCancellationRequested();
            // Only files we expect, by bare name, so an archive cannot write anywhere else.
            var name = Path.GetFileName(entry.Name);
            if (entry.DataStream is null || model.Files.FirstOrDefault(f => f.Name == name) is not { } file) continue;
            var part = Path.Combine(folder, name + ".part");
            using (var target = File.Create(part)) entry.DataStream.CopyTo(target);
            Accept(part, file, Path.Combine(folder, name));
        }
        if (!model.Files.All(f => File.Exists(Path.Combine(folder, f.Name)))) throw new InvalidDataException("The download was incomplete. Try it again.");
    }

    /// <summary>Puts a downloaded file in place once its fingerprint matches.</summary>
    static void Accept(string part, ModelFile file, string path)
    {
        string hash;
        using (var stream = File.OpenRead(part)) hash = Convert.ToHexStringLower(SHA256.HashData(stream));
        if (hash != file.Sha256)
        {
            File.Delete(part);
            throw new InvalidDataException($"{file.Name} arrived damaged. Try the download again.");
        }
        File.Move(part, path, true);
    }

    async Task DownloadAsync(string url, string part, long size, Action<long> report, CancellationToken cancel)
    {
        var have = File.Exists(part) ? new FileInfo(part).Length : 0;
        if (have > size) { File.Delete(part); have = 0; }
        if (have == size) return;
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        if (have > 0) request.Headers.Range = new RangeHeaderValue(have, null);
        using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancel);
        response.EnsureSuccessStatusCode();
        if (response.StatusCode != HttpStatusCode.PartialContent) have = 0;
        await using var source = await response.Content.ReadAsStreamAsync(cancel);
        await using var target = new FileStream(part, have > 0 ? FileMode.Append : FileMode.Create);
        var buffer = new byte[1 << 17];
        int read;
        while ((read = await source.ReadAsync(buffer, cancel)) > 0)
        {
            await target.WriteAsync(buffer.AsMemory(0, read), cancel);
            report(have += read);
        }
    }
}
