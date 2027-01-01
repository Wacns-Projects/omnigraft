using System.ComponentModel;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace OmniGraft.Core;

/// <summary>A limit that the person entered because the app tells none. Tokens in the last Hours hours. It is a guess wherever it is shown.</summary>
public sealed record GuessedLimit(long Tokens, int Hours)
{
    public static readonly IReadOnlyList<int> Windows = [5, 24, 7 * 24, 30 * 24];
    public const long Most = 1_000_000_000_000;
    internal bool IsUsable => Tokens is > 0 and <= Most && Windows.Contains(Hours);

    /// How much of it is left, from 0 to 1, by what was counted on this PC.
    public double LeftOf(IEnumerable<TokenUse> uses, DateTimeOffset now) => Math.Max(0, 1 - (double)UsedOf(uses, now) / Tokens);
    public long UsedOf(IEnumerable<TokenUse> uses, DateTimeOffset now) => uses.Where(u => u.At > now.AddHours(-Hours) && u.At <= now).Sum(u => u.Total);
}

/// <summary>What the person added to an account. Command is a line that prints a few figures, and Allowed the proof that the person let it run on this PC.</summary>
public sealed record OwnFigure(string Account, GuessedLimit? Guess, string Command, string Allowed);

/// <summary>A figure that a command printed.</summary>
public sealed record SaidFigure(string Name, string Value);

/// <summary>What came of running one. Problem is why there are no figures, or null.</summary>
public sealed record FigureAnswer(IReadOnlyList<SaidFigure> Figures, string? Problem);

/// <summary>Limits that the person guessed, and figures from commands of their own. They stay on this PC: no backup, sync or link has this file.</summary>
public sealed partial class OwnFigures(string root)
{
    public const string FileName = "own-figures.json";
    public const int MostFigures = 4, LongestCommand = 1000;
    private const int MostText = 16_000;
    public static readonly TimeSpan TimeLimit = TimeSpan.FromSeconds(10);
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    private string Place => Path.Combine(root, FileName);

    public IReadOnlyList<OwnFigure> Load()
    {
        try
        {
            if (Files.ReadIfThere(Place, new UTF8Encoding(false, throwOnInvalidBytes: true)) is not { } text) return [];
            var all = JsonSerializer.Deserialize<List<OwnFigure>>(text, Json) ?? throw new JsonException();
            return all.All(f => f is { Account: not null, Command: { Length: <= LongestCommand }, Allowed: not null } && f.Guess is null or { IsUsable: true }) ? all : throw new JsonException();
        }
        catch (Exception e) when (e is JsonException or DecoderFallbackException or IOException or UnauthorizedAccessException)
        {
            throw new GraftException(Phrase.Of($"{Place} can’t be read. It has the limits and commands you added to accounts, so fix it or move it aside."));
        }
    }

    public OwnFigure Of(Account account) => Load().FirstOrDefault(f => f.Account == Figures.KeyOf(account)) ?? new(Figures.KeyOf(account), null, "", "");

    /// The command may run from now on, as the person was just asked. An empty one takes it away.
    public void Save(Account account, GuessedLimit? guess, string command)
    {
        command = command.Trim();
        if (ProblemOf(command) is { } wrong) throw new GraftException(wrong);
        var key = Figures.KeyOf(account);
        // Never written over one that can't be read.
        var all = Load().Where(f => f.Account != key).ToList();
        if (guess is not null || command.Length > 0) all.Add(new(key, guess, command, command.Length > 0 ? MarkOf(key, command) : ""));
        Files.WriteAtomic(Place, JsonSerializer.Serialize(all, Json));
    }

    /// The account left the list. A new one in the same folder doesn't get its command.
    internal void Forget(Account account)
    {
        try { if (Load() is var all && all.Any(f => f.Account == Figures.KeyOf(account))) Files.WriteAtomic(Place, JsonSerializer.Serialize(all.Where(f => f.Account != Figures.KeyOf(account)), Json)); }
        catch (Exception e) when (e is GraftException or IOException or UnauthorizedAccessException) { }
    }

    public static string? ProblemOf(string command) => command.Length > LongestCommand || command.Any(char.IsControl) ? Phrase.Of($"The command has to be one line of at most {MessageNumbers.Count(LongestCommand)} characters.") : null;

    /// Whether the person let just this command run, on just this PC. A file that came from elsewhere, or was changed by hand, has another mark.
    public static bool MayRun(OwnFigure its) => its.Command.Length > 0 && its.Allowed == MarkOf(its.Account, its.Command);

    internal static Func<string> PcMark { get; set; } = () =>
        Microsoft.Win32.Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Cryptography", "MachineGuid", null) as string ?? Environment.MachineName;

    private static string MarkOf(string account, string command) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{PcMark()}\n{Environment.UserDomainName}\\{Environment.UserName}\n{account}\n{command}")));

    /// Runs it without a window. One that takes too long is ended with all that it started.
    public static async Task<FigureAnswer> RunAsync(OwnFigure its, CancellationToken cancel, TimeSpan? limit = null)
    {
        if (!MayRun(its)) return new([], Phrase.Of("This command isn’t allowed on this PC yet."));
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"))
        {
            // As cmd wants it: everything between the outer quotes is the line that was typed.
            Arguments = $"/d /s /c \"{its.Command}\"", CreateNoWindow = true, UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8, WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        };
        using var late = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        late.CancelAfter(limit ?? TimeLimit);
        try
        {
            using var process = Process.Start(start)!;
            using var together = OneProgram.EndsWithUs(process);
            try
            {
                process.StandardInput.Close();
                // What it complains about isn't shown, as anything could be in it, but a full pipe would hold it up.
                var (said, complained) = (ReadAsync(process.StandardOutput, late.Token), ReadAsync(process.StandardError, late.Token));
                await process.WaitForExitAsync(late.Token);
                // Something it started can keep the pipes open, and reading one doesn't always stop when told to.
                var text = await said.WaitAsync(late.Token);
                await complained.WaitAsync(late.Token);
                return process.ExitCode != 0 ? new([], Phrase.Of($"The command ended with the error {process.ExitCode}.")) : FiguresIn(text);
            }
            catch (OperationCanceledException)
            {
                try { process.Kill(entireProcessTree: true); }
                catch (Exception e) when (e is InvalidOperationException or Win32Exception or AggregateException) { }
                cancel.ThrowIfCancellationRequested();
                return new([], Phrase.Of("The command took too long and was ended."));
            }
        }
        catch (Exception e) when (e is Win32Exception or IOException or InvalidOperationException) { return new([], Phrase.Of("The command couldn’t be started.")); }
    }

    /// Reads to the end, and keeps only the beginning.
    private static async Task<string> ReadAsync(StreamReader from, CancellationToken cancel)
    {
        var (kept, part) = (new StringBuilder(), new char[4096]);
        while (await from.ReadAsync(part, cancel) is > 0 and var got) if (kept.Length < MostText) kept.Append(part, 0, got);
        return kept.ToString();
    }

    /// Lines such as “Credits: 42 %”. Everything else it prints is passed over.
    internal static FigureAnswer FiguresIn(string text)
    {
        var found = text.Split('\n').Select(l => Line().Match(l.Trim())).Where(m => m.Success).Take(MostFigures)
            .Select(m => new SaidFigure(McpAnswers.Plain(m.Groups[1].Value.Trim(), ""), McpAnswers.Plain(m.Groups[2].Value.Trim(), ""))).Where(f => f.Name.Length > 0 && f.Value.Length > 0).ToList();
        return found.Count > 0 ? new(found, null) : new([], Phrase.Of("The command printed no line with a figure. Each has to look like Credits: 42 %."));
    }

    [GeneratedRegex(@"^([^:=]{1,40})[:=]\s*([^\d\s]{0,3}[+-]?\d[\d.,\u00A0\u202F ]{0,20}\s*[^\d:]{0,12})$")]
    private static partial Regex Line();
}
