using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.Json;

namespace OmniGraft.Core;

/// <summary>What the omnigraft command asks the window for. Callers are the programs that asked, which an update has to wait for.</summary>
public sealed record AppAsk(string Do, string Name = "", string Value = "")
{
    public const string Set = "set", Update = "update";
    public IReadOnlyList<int> Callers { get; init; } = [];
}

/// <summary>Whether it was done, and what to say about it.</summary>
public sealed record AppAnswer(bool Done, string Say);

/// <summary>The window that runs for a folder of OmniGraft, as the omnigraft command sees it. Only one runs at a time, and whoever has its turn is the only one that may write the settings.</summary>
public static class RunningApp
{
    private const int Version = 1;
    /// How long a caller has to say what it wants, and then to hang up.
    internal static TimeSpan ToSend { get; set; } = TimeSpan.FromSeconds(5);
    private static string OutOfReach => Environment.IsPrivilegedProcess ? Phrase.Of("OmniGraft's window can't be reached from here, so nothing was changed. Change this in its window.") : Phrase.Of("OmniGraft runs as administrator, so a normal terminal can't reach it. Quit it and open it again, or change this in its window.");

    /// A copy with an OMNIGRAFT_HOME of its own must not hand over to the installed one, which shows the real accounts.
    public static string NameOf(string root) => @"Local\OmniGraft.App."
        + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Files.Full(root).ToUpperInvariant())))[..16];
    public static string PipeOf(string root) => NameOf(root)[@"Local\".Length..] + ".Command";

    /// Asks the window, and does it here while none runs. Neither while one is just starting or ending, so it is tried for a while. Null when nobody answered.
    /// The pipe comes first: it is there for every session of this Windows account, such as one over SSH, and the turn of the app only for the one of the window.
    /// <param name="here">Runs with the turn of the app, on this thread. A window that starts meanwhile waits for it.</param>
    public static AppAnswer? AskOrDo(string root, AppAsk ask, Func<AppAnswer> here, TimeSpan patience, TimeSpan answer)
    {
        var waited = Stopwatch.StartNew();
        do
        {
            var its = Listens(root) ? Ask(root, ask, TimeSpan.FromMilliseconds(500), answer) : WithTurn(root, () => Listens(root) ? null : here());
            if (its is not null) return its;
            Thread.Sleep(50);
        }
        while (waited.Elapsed < patience);
        return null;
    }

    /// Also true when it is busy or belongs to somebody else.
    private static bool Listens(string root) => HookCall.WaitNamedPipe(@"\\.\pipe\" + PipeOf(root), 1) || Marshal.GetLastPInvokeError() != 2;

    /// Null when a window runs.
    private static AppAnswer? WithTurn(string root, Func<AppAnswer?> here)
    {
        try
        {
            using var only = new Mutex(false, NameOf(root));
            try { if (!only.WaitOne(0)) return null; }
            // The one before ended without giving it back.
            catch (AbandonedMutexException) { }
            try { return here(); }
            finally { only.ReleaseMutex(); }
        }
        catch (UnauthorizedAccessException) { throw new GraftException(OutOfReach); }
    }

    /// Null when no window listens. Once it was asked, it isn't asked again, as it may have done it.
    public static AppAnswer? Ask(string root, AppAsk ask, TimeSpan wait, TimeSpan answer) => Ask(root, ask, wait, answer, IsOurs);
    internal static AppAnswer? Ask(string root, AppAsk ask, TimeSpan wait, TimeSpan answer, Func<SecurityIdentifier?, bool> isOurs) =>
        Task.Run(() => AskAsync(root, ask, wait, answer, isOurs)).GetAwaiter().GetResult();

    private static bool IsOurs(SecurityIdentifier? owner)
    {
        using var me = WindowsIdentity.GetCurrent();
        return IsOurs(owner, me.User, me.Owner);
    }
    /// What an elevated program makes belongs to the administrators, and what a normal one makes to the person. An elevated terminal can reach both.
    internal static bool IsOurs(SecurityIdentifier? owner, SecurityIdentifier? person, SecurityIdentifier? makesFor) => owner is not null && (owner == person || owner == makesFor);

    private static async Task<AppAnswer?> AskAsync(string root, AppAsk ask, TimeSpan wait, TimeSpan answer, Func<SecurityIdentifier?, bool> isOurs)
    {
        // CurrentUserOnly would refuse the pipe of a normal window in an elevated terminal, so the owner is looked at here. Whoever has the pipe can't act as this program.
        using var pipe = new NamedPipeClientStream(".", PipeOf(root), PipeDirection.InOut, PipeOptions.Asynchronous, TokenImpersonationLevel.Anonymous);
        try { await pipe.ConnectAsync(wait, CancellationToken.None); }
        catch (Exception e) when (e is TimeoutException or IOException) { return null; }
        catch (UnauthorizedAccessException) { throw new GraftException(OutOfReach); }
        // Before anything is sent.
        if (!isOurs(pipe.GetAccessControl().GetOwner(typeof(SecurityIdentifier)) as SecurityIdentifier))
            throw new GraftException(Phrase.Of("Something that doesn't belong to your Windows account answers in place of OmniGraft's window, so nothing was sent to it."));
        using var late = new CancellationTokenSource(answer);
        try
        {
            await HookCall.SendAsync(pipe, HookCall.Json(json =>
            {
                json.WriteNumber("v", Version);
                json.WriteString("do", ask.Do);
                json.WriteString("name", ask.Name);
                json.WriteString("value", ask.Value);
                json.WriteStartArray("callers");
                foreach (var caller in ask.Callers) json.WriteNumberValue(caller);
                json.WriteEndArray();
            }), late.Token);
            if (await HookCall.ReceiveAsync(pipe, late.Token) is { } said)
            {
                using var read = JsonDocument.Parse(said);
                // One that was done can have nothing more to say.
                if (read.RootElement.Field("done") is { ValueKind: JsonValueKind.True or JsonValueKind.False } done)
                    return new(done.ValueKind == JsonValueKind.True, read.RootElement.Field("say").Text() ?? "");
            }
        }
        catch (Exception e) when (e is IOException or OperationCanceledException or JsonException) { }
        return new(false, Phrase.Of("OmniGraft's window didn't answer in time. Look there whether it was done."));
    }

    /// The window listens until stop. Whatever arrives is checked again there, and one that says nothing is hung up on.
    /// <param name="answer">Runs on another thread.</param>
    public static async Task ListenAsync(string root, Func<AppAsk, Task<AppAnswer>> answer, CancellationToken stop)
    {
        NamedPipeServerStream? next = null;
        try
        {
            while (!stop.IsCancellationRequested)
                try
                {
                    next ??= Listener(root);
                    try { await next.WaitForConnectionAsync(stop); }
                    // The caller was gone before it was heard, and this one can't be used again.
                    catch (IOException)
                    {
                        using var gone = next;
                        next = null;
                        next = Listener(root);
                        continue;
                    }
                    using var pipe = next;
                    // The next one is there before this one goes, as without any it looks as if no window ran.
                    next = null;
                    next = Listener(root);
                    await AnswerAsync(pipe, answer, stop);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or OperationCanceledException or JsonException)
                {
                    try { await Task.Delay(200, stop); }
                    catch (OperationCanceledException) { return; }
                }
        }
        finally { next?.Dispose(); }
    }

    private static async Task AnswerAsync(NamedPipeServerStream pipe, Func<AppAsk, Task<AppAnswer>> answer, CancellationToken stop)
    {
        byte[]? asked;
        using (var limit = CancellationTokenSource.CreateLinkedTokenSource(stop))
        {
            limit.CancelAfter(ToSend);
            asked = await HookCall.ReceiveAsync(pipe, limit.Token);
        }
        if (asked is null || Read(asked) is not { } ask) return;
        var its = await answer(ask);
        using var send = CancellationTokenSource.CreateLinkedTokenSource(stop);
        send.CancelAfter(ToSend);
        await HookCall.SendAsync(pipe, HookCall.Json(json => { json.WriteNumber("v", Version); json.WriteBoolean("done", its.Done); json.WriteString("say", its.Say); }), send.Token);
        // Ending the pipe at once could take the answer away before it was read.
        await HookCall.ReceiveAsync(pipe, send.Token);
    }

    private static NamedPipeServerStream Listener(string root) =>
        new(PipeOf(root), PipeDirection.InOut, 2, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);

    private static AppAsk? Read(byte[] bytes)
    {
        using var read = JsonDocument.Parse(bytes);
        var all = read.RootElement;
        if (all.ValueKind != JsonValueKind.Object || all.Field("v").Number() != Version || all.Field("do").Text() is not { } what) return null;
        return new(what, all.Field("name").Text() ?? "", all.Field("value").Text() ?? "")
        {
            Callers = all.Field("callers") is { ValueKind: JsonValueKind.Array } callers ? [.. callers.EnumerateArray().Take(8).Where(c => c.ValueKind == JsonValueKind.Number && c.TryGetInt32(out _)).Select(c => c.GetInt32())] : [],
        };
    }

    /// This program, and the omnigraft that handed on to it: the word in a terminal is a small copy that starts the installed one and waits for it.
    public static IReadOnlyList<int> Callers()
    {
        List<int> all = [Environment.ProcessId];
        if (HookCall.ParentOf(Environment.ProcessId) is { } parent)
            try
            {
                using var its = Process.GetProcessById(parent.Process);
                if (its.ProcessName.Equals(ShortCommands.Itself, StringComparison.OrdinalIgnoreCase)) all.Add(parent.Process);
            }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException) { }
        return all;
    }
}
