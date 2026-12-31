using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace OmniGraft.Core;

/// <summary>Where the person's other computers are: in a folder that all of them can reach, and those that ssh can.</summary>
public sealed record PcPlaces(string Folder, IReadOnlyList<string> Hosts)
{
    public bool IsEmpty => Folder.Length == 0 && Hosts.Count == 0;
}

/// <summary>What came of one of them. Where is the file or the ssh address, Problem what kept it from being read.</summary>
public sealed record PcAnswer(string Where, PcUsage? Usage, string? Problem);

/// <summary>The usage of the person's other computers. Each writes its own file into the shared folder and reads those of the others, or is asked through ssh.</summary>
public sealed partial class OtherPcs(string root, Func<DateTimeOffset>? clock = null)
{
    public const string FileName = "computers.json";
    public const int MostHosts = 20;
    private const string Start = "omnigraft-usage-", End = ".json";
    private const int MostFiles = 50;
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    private DateTimeOffset Now => (clock ?? (() => DateTimeOffset.Now))();
    private string Place => Path.Combine(root, FileName);

    public PcPlaces Load()
    {
        try
        {
            if (Files.ReadIfThere(Place, new UTF8Encoding(false, throwOnInvalidBytes: true)) is not { } text) return new("", []);
            return JsonSerializer.Deserialize<PcPlaces>(text, Json) is { Folder: not null, Hosts: not null } its && its.Hosts.All(h => h is not null && ProblemOfHost(h) is null) ? its : throw new JsonException();
        }
        catch (Exception e) when (e is JsonException or DecoderFallbackException or IOException or UnauthorizedAccessException)
        {
            throw new GraftException(Phrase.Of($"{Place} can’t be read. It says where your other computers are, so fix it or move it aside."));
        }
    }

    public void Save(PcPlaces its)
    {
        // Never written over one that can't be read.
        var before = Load();
        if (its.Folder.Length > 0 && its.Folder != before.Folder && StartFolder.Problem(its.Folder) is { } wrong) throw new GraftException(wrong);
        if (its.Hosts.Select(ProblemOfHost).FirstOrDefault(p => p is not null) is { } odd) throw new GraftException(odd);
        if (its.Hosts.Count > MostHosts) throw new GraftException(Phrase.Count(MostHosts, $"At most 1 computer fits.", $"At most {MostHosts:count} computers fit."));
        try { Files.WriteAtomic(Place, JsonSerializer.Serialize(its, Json)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new GraftException(Phrase.Of("Your other computers couldn’t be saved.") + " " + e.Message); }
        // The others shouldn't go on showing what is no longer kept up to date.
        if (before.Folder.Length > 0 && before.Folder != its.Folder)
            try { File.Delete(Own(before.Folder)); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// An address for ssh: a name, with a user before it if needed. Never an option of ssh.
    public static string? ProblemOfHost(string typed) => HostShape().IsMatch(typed) ? null : Phrase.Of("Type a name that ssh knows, such as laptop or me@laptop.");
    [GeneratedRegex(@"^(?:[A-Za-z0-9_][A-Za-z0-9._-]{0,63}@)?[A-Za-z0-9][A-Za-z0-9._-]{0,252}\z")] private static partial Regex HostShape();

    private static string Own(string folder) => Path.Combine(folder, $"{Start}{Environment.MachineName}{End}");

    /// Writes the file of this PC. Nothing happens without a folder.
    public void Share()
    {
        if (Load().Folder is not { Length: > 0 } folder) return;
        if (StartFolder.Problem(folder) is { } wrong) throw new GraftException(wrong);
        try { Files.WriteAtomic(Own(folder), PcUsage.Of(root, Now).Written()); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new GraftException(Phrase.Of("The file for your other computers couldn’t be written.") + " " + e.Message); }
    }

    /// All others, each once: what is newest counts when one is in the folder and answers too.
    public async Task<IReadOnlyList<PcAnswer>> ReadAsync(CancellationToken cancel)
    {
        var places = Load();
        var asked = Task.WhenAll(places.Hosts.Select(h => AskAsync(h, cancel)));
        var all = InFolder(places.Folder).Concat(await asked).ToList();
        return [.. all.Where(a => a.Usage is null).Concat(all.Where(a => a.Usage is { } u && !u.Pc.Equals(Environment.MachineName, StringComparison.OrdinalIgnoreCase))
            .GroupBy(a => a.Usage!.Pc, StringComparer.OrdinalIgnoreCase).Select(g => g.MaxBy(a => a.Usage!.At)!)).OrderBy(a => a.Usage?.Pc ?? a.Where, StringComparer.CurrentCultureIgnoreCase)];
    }

    private static IReadOnlyList<PcAnswer> InFolder(string folder)
    {
        if (folder.Length == 0) return [];
        if (StartFolder.Problem(folder) is { } wrong) return [new(folder, null, wrong)];
        try { return [.. Directory.EnumerateFiles(folder, $"{Start}*{End}").Where(f => !Files.Same(f, Own(folder))).Take(MostFiles).Select(ReadFile)]; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return [new(folder, null, Phrase.Of("The folder couldn’t be read."))]; }
    }

    private static PcAnswer ReadFile(string file)
    {
        var name = Path.GetFileName(file);
        try
        {
            if (new FileInfo(file).Length > 1 << 20) return new(name, null, Phrase.Of("This file isn’t from OmniGraft, or a newer version wrote it."));
            return PcUsage.Read(Files.ReadIfThere(file) ?? "") is { } its ? new(name, its, null) : new(name, null, Phrase.Of("This file isn’t from OmniGraft, or a newer version wrote it."));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return new(name, null, Phrase.Of("This file couldn’t be read.")); }
    }

    /// With the keys and the known computers that ssh has already. It never asks for a password or whether to trust a computer.
    internal static IReadOnlyList<string> Arguments(string host) => ["-T", "-o", "BatchMode=yes", "-o", "ConnectTimeout=10", "-o", "StrictHostKeyChecking=yes", "--", host, "omnigraft pc --json"];

    private async Task<PcAnswer> AskAsync(string host, CancellationToken cancel)
    {
        if (InternetChoice.In(root).Refusal is { } offline) return new(host, null, InternetChoice.Said(offline));
        var its = Path.Combine(Environment.SystemDirectory, "OpenSSH", "ssh.exe");
        if (!File.Exists(its)) return new(host, null, Phrase.Of("Windows’ OpenSSH client isn’t installed. You find it in Windows’ settings, under Optional features."));
        return await AskAsync(new(its, Arguments(host)), host, TimeSpan.FromSeconds(30), cancel);
    }

    internal static async Task<PcAnswer> AskAsync(ProcessStartInfo start, string host, TimeSpan timeout, CancellationToken cancel)
    {
        (start.CreateNoWindow, start.UseShellExecute, start.RedirectStandardInput, start.RedirectStandardOutput, start.RedirectStandardError) = (true, false, true, true, true);
        start.StandardOutputEncoding = Encoding.UTF8;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(timeout);
        Process process;
        try { process = Process.Start(start)!; }
        catch (Win32Exception e) { return new(host, null, Files.Reason(e)); }
        using (process)
            try
            {
                process.StandardInput.Close();
                var (output, errors) = (UpToAsync(process.StandardOutput, limit.Token), UpToAsync(process.StandardError, limit.Token));
                await process.WaitForExitAsync(limit.Token);
                if (PcUsage.Read(await output) is { } its) return new(host, its, null);
                // 255 is that of ssh itself.
                return new(host, null, process.ExitCode != 255 ? Phrase.Of("It was reached, but “omnigraft pc --json” gave no usage there. It needs OmniGraft 0.9 or later, with the omnigraft command in its PATH.")
                    : (await errors).Contains("Host key verification failed", StringComparison.Ordinal) ? Phrase.Of("ssh doesn’t know this computer yet. Connect to it once in a terminal, and check what it shows.")
                    : Phrase.Of("ssh couldn’t connect. It has to work in a terminal without a password, with a key."));
            }
            catch (OperationCanceledException) when (!cancel.IsCancellationRequested) { return new(host, null, Phrase.Of("It didn’t answer in time.")); }
            finally
            {
                try { process.Kill(entireProcessTree: true); }
                catch (Exception e) when (e is Win32Exception or InvalidOperationException or AggregateException) { }
            }
    }

    private static async Task<string> UpToAsync(StreamReader from, CancellationToken cancel)
    {
        var (all, part) = (new StringBuilder(), new char[16_384]);
        while (await from.ReadAsync(part, cancel) is > 0 and var count) if (all.Length <= 1 << 20) all.Append(part, 0, count);
        return all.ToString();
    }
}
