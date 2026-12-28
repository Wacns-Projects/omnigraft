using System.Net.Http;
using System.Security.Cryptography;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>A file that turns speech into text: Whisper, made by OpenAI, in the form of whisper.cpp. One fixed version of it, known by its checksum.</summary>
internal sealed record SpeechModel(string Id, long Bytes, string Sha256)
{
    private const string Source = "https://huggingface.co/ggerganov/whisper.cpp/resolve/5359861c739e955e79d9a303bcbc70fb988958b1/";
    public static readonly IReadOnlyList<SpeechModel> All =
    [
        new("base-q5_1", 59_707_625, "422f1ae452ade6f30a004d7e5c6a43195e4433bc370bf23fac9cc591f01a8898"),
        new("small-q5_1", 190_085_487, "ae85e4a935d7a567bd102fe55afc16bb595bdb618e11b2fc7591bc08120411bb"),
    ];

    public string Name => Id == All[0].Id ? Phrase.Of("Fast", "a speech model") : Phrase.Of("Accurate, slower", "a speech model");
    public string File => $"ggml-{Id}.bin";
    public string Address => Source + File;
    public string Size => Phrase.Of($"{Bytes / 1e6:0} MB");
    public string Label => $"{Name} ({Size})";
}

/// <summary>The speech models on this PC. One is downloaded only when the person asks for it.</summary>
internal sealed class SpeechModels(string folder, HttpMessageHandler? web = null)
{
    private const string Part = ".part";
    /// A download that brings nothing for this long has stopped.
    internal TimeSpan Silence { get; init; } = TimeSpan.FromSeconds(30);
    internal Func<bool> Metered { get; init; } = Updates.IsMetered;
    /// Replaced by tests.
    internal Action<FileStream> ToDisk { get; init; } = file => file.Flush(flushToDisk: true);
    internal Func<string, long, bool> HasRoom { get; init; } = Files.HasRoom;

    public string PathOf(SpeechModel model) => Path.Combine(folder, model.File);
    /// Only a checked file ever gets this name.
    public bool IsThere(SpeechModel model) => new FileInfo(PathOf(model)) is { Exists: true } file && file.Length == model.Bytes;
    public void Remove(SpeechModel model)
    {
        File.Delete(PathOf(model) + Part);
        File.Delete(PathOf(model));
    }

    /// Removes what is left of downloads that ended together with OmniGraft.
    public void RemoveParts()
    {
        if (!Directory.Exists(folder)) return;
        foreach (var part in Directory.GetFiles(folder, "*" + Part))
            try { File.Delete(part); }
            // One that is in use is being downloaded.
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    public async Task DownloadAsync(SpeechModel model, IProgress<int> progress, CancellationToken cancel)
    {
        const long spare = 100_000_000;
        if (!HasRoom(folder, model.Bytes + spare)) throw new GraftException($"{Phrase.Of("There isn’t enough room on the disk.")} {Phrase.Of($"{(model.Bytes + spare) / 1e6:0} MB have to be free.")}");
        Directory.CreateDirectory(folder);
        var part = PathOf(model) + Part;
        using var quiet = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        try
        {
            using var client = new HttpClient(web ?? Internet.Handler(InternetUse.Speech, redirects: true), disposeHandler: web is null) { Timeout = Timeout.InfiniteTimeSpan, DefaultRequestHeaders = { { "User-Agent", "OmniGraft" } } };
            quiet.CancelAfter(Silence);
            using var answer = await client.GetAsync(model.Address, HttpCompletionOption.ResponseHeadersRead, quiet.Token);
            answer.EnsureSuccessStatusCode();
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            await using (var from = await answer.Content.ReadAsStreamAsync(quiet.Token))
            await using (var to = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                var buffer = new byte[1 << 17];
                long done = 0;
                for (int read; (read = await from.ReadAsync(buffer, quiet.Token)) > 0;)
                {
                    quiet.CancelAfter(Silence);
                    if ((done += read) > model.Bytes) throw Wrong();
                    hash.AppendData(buffer, 0, read);
                    await to.WriteAsync(buffer.AsMemory(0, read), cancel);
                    progress.Report((int)(done * 100 / model.Bytes));
                }
                // On a slow disk this can take seconds, and the window would stand still.
                await Task.Run(() => ToDisk(to), CancellationToken.None);
                if (done < model.Bytes) throw Lost();
            }
            if (!Convert.ToHexString(hash.GetHashAndReset()).Equals(model.Sha256, StringComparison.OrdinalIgnoreCase)) throw Wrong();
            cancel.ThrowIfCancellationRequested();
            File.Move(part, PathOf(model), overwrite: true);
        }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested) { throw Lost(); }
        catch (HttpRequestException e) when (e.StatusCode is { } code) { throw new GraftException(Phrase.Of($"huggingface.co answered with error {(int)code}. Try again later.")); }
        catch (Exception e) when (e is HttpRequestException or HttpIOException or IOException { InnerException: System.Net.Sockets.SocketException }) { throw Lost(); }
        finally
        {
            try { File.Delete(part); }
            // The next download writes over it.
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }

        static GraftException Lost() => new(Phrase.Of("The download stopped. Check your connection, then try again."));
        static GraftException Wrong() => new(Phrase.Of("This wasn’t the file that OmniGraft expects, so it was deleted. Try again later."));
    }
}
