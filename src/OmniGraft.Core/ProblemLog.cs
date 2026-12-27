using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace OmniGraft.Core;

/// <summary>How much the log takes in. Each one has everything of those before it.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<LogDetail>))]
public enum LogDetail { Off, Problems, Actions, Everything }

/// <summary>What a line of the log is about. Whoever adds one gives it words and a level below.</summary>
public enum LogEvent
{
    Problem, Crash, UsageFailed, CommandFailed, CheckFailed,
    Started, Ended, Opened, Closed, Added, Removed, Renamed, UpdateFound, UpdateDownloaded, UpdateInstalled, HealthChecked,
    UsageRead, UsageWaits,
}

/// <summary>One line of the log. There is no place in it for a text: what it says comes from the lists here, numbers, and the names in OmniGraft's own code.
/// So a message with a folder, a name or an email in it can't get into the log, whoever writes the line.</summary>
public sealed partial record LogEntry(LogEvent What, Account? Account = null, Exception? Error = null, Provider? App = null, int? Number = null)
{
    public LogDetail Level => What switch
    {
        LogEvent.Problem or LogEvent.Crash or LogEvent.UsageFailed or LogEvent.CommandFailed or LogEvent.CheckFailed => LogDetail.Problems,
        LogEvent.UsageRead or LogEvent.UsageWaits => LogDetail.Everything,
        _ => LogDetail.Actions,
    };

    private string Words => What switch
    {
        LogEvent.Problem => "problem", LogEvent.Crash => "unexpected problem", LogEvent.UsageFailed => "usage check failed", LogEvent.CommandFailed => "command failed", LogEvent.CheckFailed => "health check failed",
        LogEvent.Started => "started", LogEvent.Ended => "ended", LogEvent.Opened => "account opened", LogEvent.Closed => "account closed", LogEvent.Added => "account added", LogEvent.Removed => "account removed",
        LogEvent.Renamed => "account renamed", LogEvent.UpdateFound => "update found", LogEvent.UpdateDownloaded => "update downloaded", LogEvent.UpdateInstalled => "update being installed", LogEvent.HealthChecked => "health checked",
        LogEvent.UsageRead => "usage read", _ => "usage check waits",
    };

    /// Something that fails every few seconds must not push everything else out. Each check that worked is wanted by who chose to see them.
    internal bool CanRepeat => What is not (LogEvent.UsageRead or LogEvent.UsageWaits);

    /// What an account is called where its name doesn't belong. The code tells the accounts of one PC apart, and can't be turned back into the name.
    public static string Called(Account account) => Providers.Label(account.Provider) + (account.IsDefault ? " default account" : " account " + PastNotices.MarkOf(account)[..6].ToLowerInvariant());

    public string Text
    {
        get
        {
            var line = new StringBuilder(Words);
            if (Account is { } its) line.Append(", ").Append(Called(its));
            else if (App is { } app) line.Append(", ").Append(Providers.Label(app));
            if (Number is { } number) line.Append(CultureInfo.InvariantCulture, $", {number}");
            for (var (e, deep) = (Error, 0); e is not null && deep < 3; (e, deep) = (e.InnerException, deep + 1)) line.Append(deep == 0 ? ": " : " from ").Append(Of(e));
            return line.Length > Longest ? line.ToString(0, Longest) : line.ToString();
        }
    }

    internal const int Longest = 400;

    /// Its kind, its numbers and where in OmniGraft it happened. Never its message, which can hold anything.
    private static string Of(Exception e)
    {
        var code = e switch
        {
            SocketException its => $" {its.SocketErrorCode}",
            Win32Exception its => $" {its.NativeErrorCode}",
            HttpRequestException { StatusCode: { } status } => $" {(int)status}",
            HttpRequestException its => $" {its.HttpRequestError}",
            RefusedException { Code: { } its } => $" {Plain(its)}",
            // The codes that .NET gives every exception of a kind say nothing more.
            IOException or UnauthorizedAccessException => $" 0x{e.HResult:x8}",
            _ => "",
        };
        var where = new StackTrace(e).GetFrames().Select(f => f.GetMethod()).Where(m => m?.DeclaringType?.Namespace?.StartsWith("OmniGraft", StringComparison.Ordinal) == true || m?.DeclaringType?.FullName?.StartsWith("Program", StringComparison.Ordinal) == true)
            .Select(m => Place(m!)).Distinct().Take(3).ToList();
        return e.GetType().Name + code + (where.Count == 0 ? "" : " in " + string.Join(" < ", where));
    }

    private static string Place(System.Reflection.MethodBase method)
    {
        // What the compiler makes of an async method or a lambda: Type+<Method>d__3.MoveNext, <Method>b__0 or <<Main>$>g__Method|0_1.
        var type = method.DeclaringType!;
        var name = Inner().Match(method.Name) is { Success: true } made ? made.Groups[1].Value : Inner().Match(type.Name) is { Success: true } inType ? inType.Groups[1].Value : method.Name;
        while (type.DeclaringType is { } outer && type.Name.StartsWith('<')) type = outer;
        return $"{Plain(type.Name)}.{Plain(name)}";
    }

    private static string Plain(string name) => new([.. name.Where(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '.')]);

    [GeneratedRegex(@"^<+(?:<?\w*>?\$?>g__)?(\w+)")] private static partial Regex Inner();
}

/// <summary>The log for problems, in OmniGraft's folder. Writing it waits for nothing and never fails for the caller: what can't be written is left out.
/// Several copies of the app and the command can write at once, as each holds the file only while it adds its lines.</summary>
public sealed partial class ProblemLog
{
    public const string FileName = "log.txt", OldName = "log.old.txt";
    internal const long MostBytes = 500_000;
    private const int MostWaiting = 500;

    private readonly Func<string, FileMode, FileStream> open;
    private readonly Func<DateTimeOffset> now;
    private readonly string root, from;
    private readonly long most;
    private readonly Lock gate = new();
    private readonly Queue<string> waiting = [];
    private Task writing = Task.CompletedTask;
    // What is the same as the line before is only counted, until something else comes, the program ends or somebody looks.
    private string last = "";
    private int again;
    private DateTimeOffset firstAgain, lastAgain;
    private int round;
    private bool isWritten;
    // The file after the last line of this one, to notice another in its place.
    private (long, long)? writtenIn;
    private long writtenTo;

    public ProblemLog(string root, string from) : this(root, from, MostBytes) { }

    internal ProblemLog(string root, string from, long most, Func<DateTimeOffset>? now = null, Func<string, FileMode, FileStream>? open = null)
    {
        (this.root, this.from, this.most, this.now) = (root, from, most, now ?? (() => DateTimeOffset.Now));
        // Others may read it meanwhile, but not write.
        this.open = open ?? ((file, mode) => new(file, mode, FileAccess.ReadWrite, FileShare.Read | FileShare.Delete));
    }

    public string Place => Path.Combine(root, FileName);

    /// What the person chose in the window, for the command. Problems are kept until they choose. Settings that are there but can't be read may say Off.
    public static LogDetail DetailIn(string root) => SavedDetailIn(root) ?? LogDetail.Off;

    /// Null for as long as the settings are there but can't be read.
    public static LogDetail? SavedDetailIn(string root)
    {
        try
        {
            var all = StrictJson.Read(Path.Combine(root, "settings.json"), 1 << 22, waits: false);
            return all.ValueKind != JsonValueKind.Object ? null : Read(all.Field("LogDetail").Text(), all.Field("KeepUsageLog") is { ValueKind: JsonValueKind.True });
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return LogDetail.Problems; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException || StrictJson.IsDamage(e)) { return null; }
    }

    /// Before there was a level, only usage checks were written down, and only when asked for.
    public static LogDetail Read(string? saved, bool keptUsage) =>
        Enum.TryParse<LogDetail>(saved, out var detail) && Enum.IsDefined(detail) ? detail : keptUsage ? LogDetail.Everything : LogDetail.Problems;

    public void Add(LogEntry entry)
    {
        try
        {
            var text = entry.Text;
            lock (gate)
            {
                if (text == last)
                {
                    lastAgain = now();
                    if (again++ == 0) firstAgain = lastAgain;
                }
                else
                {
                    TellRepeats();
                    last = Queue(text, now()) && entry.CanRepeat ? text : "";
                }
                // Also for a repeat, to see whether the line it repeats is still there.
                if (writing.IsCompleted) writing = Task.Run(WriteAll);
            }
        }
        catch (Exception e) when (e is not OutOfMemoryException) { }
    }

    private void TellRepeats()
    {
        // It stands for itself, as the line it repeats can be gone by then.
        if (again > 0) Queue(again == 1 ? last : string.Create(CultureInfo.InvariantCulture, $"{last}, {again} times since {firstAgain:yyyy-MM-dd HH:mm:ss}"), lastAgain);
        again = 0;
    }

    private bool Queue(string text, DateTimeOffset at)
    {
        if (waiting.Count >= MostWaiting) return false;
        waiting.Enqueue(string.Create(CultureInfo.InvariantCulture, $"{at:yyyy-MM-dd HH:mm:ss}  {from}  {text}{Environment.NewLine}"));
        return true;
    }

    /// The line it would repeat isn't in the log, so the next one is written like any other. Also for whoever deletes the log.
    public void Forget()
    {
        lock (gate) { TellRepeats(); last = ""; isWritten = false; round++; }
    }

    /// Deleted, or deleted and begun anew by another copy of the program. One that is held is taken for the same.
    private bool IsGone
    {
        get
        {
            try
            {
                using var file = new FileStream(Place, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                return IsAnother(file);
            }
            catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return true; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
        }
    }

    // Not by when it was made: Windows gives a new file the time of one that had its name a moment ago.
    private bool IsAnother(FileStream file) => file.Length < writtenTo || writtenIn is { } its && Files.IdOf(file.SafeFileHandle) is { } now && its != now;

    /// Another number than before means that a line added since then may be gone, or was never written.
    public int Round
    {
        get
        {
            lock (gate)
            {
                if (isWritten && IsGone) { isWritten = false; round++; }
                return round;
            }
        }
    }

    /// For the end of the program. Hands back whether everything is written, and waits no longer than this.
    public bool Flush(TimeSpan atMost)
    {
        Task its;
        lock (gate)
        {
            TellRepeats();
            if (waiting.Count > 0 && writing.IsCompleted) writing = Task.Run(WriteAll);
            its = writing;
        }
        return its.Wait(atMost);
    }

    private void WriteAll()
    {
        var looked = 0;
        while (true)
        {
            string lines;
            lock (gate)
            {
                if (waiting.Count == 0 && again == looked) { writing = Task.CompletedTask; return; }
                looked = again;
                lines = string.Concat(waiting);
                waiting.Clear();
            }
            try
            {
                if (lines.Length > 0) Write(Encoding.UTF8.GetBytes(lines));
                // Deleted under Storage, for example.
                else { lock (gate) if (!isWritten || IsGone) Forget(); }
            }
            // A full disk, a folder that is gone, another program that holds the file. The log is not worth a message.
            catch (Exception e) when (e is not OutOfMemoryException) { Forget(); }
        }
    }

    private void Write(byte[] lines)
    {
        Directory.CreateDirectory(root);
        using var file = OpenSoon(Place, FileMode.OpenOrCreate, 40);
        // This line would hide that the one before is gone.
        lock (gate) { if (isWritten && IsAnother(file)) round++; }
        if (file.Length > most)
        {
            // Copied and not moved, as another copy of the program may be waiting for this very file.
            var isKept = false;
            try
            {
                using var old = OpenSoon(Path.Combine(root, OldName), FileMode.Create, 15);
                file.Position = 0;
                try { file.CopyTo(old); old.Flush(); isKept = true; }
                // What came through would be there twice.
                finally { if (!isKept) old.SetLength(0); }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            if (isKept) file.SetLength(0);
            else KeepNewest(file, (int)(most / 2));
        }
        var before = file.Length;
        // After a power cut the last line can be a broken one, and must not take the next with it.
        if (before > 0)
        {
            file.Position = before - 1;
            if (file.ReadByte() != '\n') lines = [.. Encoding.UTF8.GetBytes(Environment.NewLine), .. lines];
        }
        file.Position = before;
        try { file.Write(lines); file.Flush(); }
        // Half a line would look like a whole one.
        catch (IOException) { file.SetLength(before); throw; }
        lock (gate) (isWritten, writtenIn, writtenTo) = (true, Files.IdOf(file.SafeFileHandle), file.Length);
    }

    /// In the file itself, as this needs no more space. From the start of a line.
    private static void KeepNewest(FileStream file, int bytes)
    {
        var part = new byte[bytes];
        file.Position = file.Length - bytes;
        file.ReadExactly(part);
        var start = Array.IndexOf(part, (byte)'\n') + 1;
        file.Position = 0;
        if (start > 0) file.Write(part, start, bytes - start);
        file.SetLength(start > 0 ? bytes - start : 0);
    }

    private FileStream OpenSoon(string place, FileMode mode, int tries)
    {
        for (var i = 0; ; i++)
            try { return open(place, mode); }
            catch (IOException e) when (i < tries && Files.IsInUse(e)) { Thread.Sleep(10 + Random.Shared.Next(20)); }
    }

    /// The newest lines, the oldest of them first. Without the older part if only that can't be read. Only those that look like OmniGraft's own, as anybody can write into the file.
    public IReadOnlyList<string> Last(int count)
    {
        var lines = new List<string>();
        Exception? why = null;
        foreach (var name in new[] { OldName, FileName })
            try
            {
                using var file = new FileStream(Path.Combine(root, name), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                file.Position = Math.Max(0, file.Length - 100_000);
                using var reader = new StreamReader(file);
                while (reader.ReadLine() is { } line) if (Own().IsMatch(line) && line.Length <= LogEntry.Longest + 100) lines.Add(line);
            }
            catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { }
            catch (Exception e) when (name == OldName && e is IOException or UnauthorizedAccessException) { why = e; }
        // Nothing to show isn't the same as nothing written.
        if (lines.Count == 0 && why is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(why);
        return lines.TakeLast(count).ToList();
    }

    [GeneratedRegex(@"^\d{4}-\d\d-\d\d \d\d:\d\d:\d\d  (app|command)  [A-Za-z0-9 ,.:<_]+( since \d{4}-\d\d-\d\d \d\d:\d\d:\d\d)?\z")] private static partial Regex Own();
}
