using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Unicode;

namespace OmniGraft.Core;

/// <summary>Ask: Claude Code asks OmniGraft when it waits for a permission. Say: it starts a small program of ours with each session, which
/// hands over the messages a person writes in OmniGraft.</summary>
public enum HookKind { Ask, Say }

/// <summary>Elsewhere means that our entry starts a program in another place, or isn't written as it is now.</summary>
public enum HookState { Off, On, Elsewhere, Unreadable }

/// <summary>Problem says why the file is Unreadable. AllOff means that Claude Code is told to run no hooks at all, so ours doesn't run either.</summary>
public sealed record HookLook(HookState State, string? Problem = null, bool AllOff = false);

/// <summary>A settings file that our entry may still be in, and why.</summary>
public sealed record HookLeft(string File, string Problem);

/// <summary>Our entries in the settings.json of Claude Code, one of each kind at most. Every other byte of the file stays as it is.</summary>
/// <param name="program">The full path of omnigraft.exe.</param>
/// <param name="instance">16 hex digits that tell this copy of OmniGraft from others.</param>
/// <param name="check">Throws when the program is in a place it must not be started from. Tests have their own.</param>
public sealed class HookFile(AccountStore store, string program, string instance, Action<string>? check = null)
{
    private enum Aim { Add, Repair, Remove }

    /// <summary>What has to be known to take the entry out again. Path is that of the settings file.</summary>
    private sealed record Note(string Path, HookMade Made, string Blank);

    private const int Restarts = 3;
    private readonly string instance = instance.Length == 16 && instance.All(char.IsAsciiHexDigit) ? instance : throw new ArgumentException("16 hex digits are needed.", nameof(instance));
    private readonly Lock gate = new();
    private string Own => Path.Combine(store.Root, "hooks");
    private string Kept(string home, HookKind kind) => Path.Combine(Own, HomeId(home) + (kind == HookKind.Say ? ".say" : ""));
    private string NoteOf(string home, HookKind kind) => Kept(home, kind) + ".json";
    private string BackupOf(string home, HookKind kind) => Kept(home, kind) + ".backup";

    /// Tests change the file just before it is written.
    internal Action? BeforeWrite { get; init; }

    /// Stands for the folder in the entry, in lower case. The same however the path is written.
    public static string HomeId(string home) => KeptChats.Hash(Files.Full(home));
    /// Stands for the copy of OmniGraft that has its accounts in this folder.
    public static string InstanceOf(string root) => HomeId(root);
    /// The same for an account, or null for one that can't have the entry.
    public static string? IdOf(Account account) => Refusal(account) is null ? HomeId(TokenRecords.Home(account)) : null;
    public static string FileOf(Account account) => FileIn(TokenRecords.Home(account));
    private static string FileIn(string home) => Path.Combine(Files.Full(home), "settings.json");

    public HookLook Look(Account account, HookKind kind = HookKind.Ask)
    {
        try
        {
            var home = HomeOf(account);
            RefuseLinks(account, home);
            if (Load(home, kind) is not { } text) return new(HookState.Off);
            return new(text.Count == 0 ? HookState.Off : text.IsRight(program) ? HookState.On : HookState.Elsewhere, AllOff: text.AllOff);
        }
        catch (GraftException e) { return new(HookState.Unreadable, e.Message); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return new(HookState.Unreadable, $"The settings of Claude Code can't be read. {e.Message}"); }
    }

    /// The entry as it would be in a file with nothing else, to show it before it is added.
    public string Lines(Account account, HookKind kind = HookKind.Ask)
    {
        var home = HomeOf(account);
        return Encoding.UTF8.GetString(HookText.With(null, FileIn(home), program, instance, HomeId(home), kind).Bytes);
    }

    /// Adds the entry. One that is there already is put right.
    public void Add(Account account, HookKind kind = HookKind.Ask) => Write(account, kind, Aim.Add);

    /// Puts an entry right that leads to another place. Never adds one.
    public void Repair(Account account, HookKind kind = HookKind.Ask) => Write(account, kind, Aim.Repair);

    /// False when there was none.
    public bool Remove(Account account, HookKind kind = HookKind.Ask) => Change(HomeOf(account), kind, Aim.Remove);

    /// For an account that leaves the list. Settings that can't be read, and show no sign of the entry, don't stand in the way.
    internal static void Leave(AccountStore store, Account account)
    {
        if (Refusal(account) is not null) return;
        var hooks = new HookFile(store, "", InstanceOf(store.Root));
        if (hooks.MayHold(Files.Full(TokenRecords.Home(account))) && hooks.RemoveKinds(HomeOf(account)) is { } e) throw e;
    }

    /// Takes the entries out for every account, and for folders that had one and are no longer in the list. Hands back those that failed.
    public IReadOnlyList<HookLeft> RemoveAll()
    {
        try { return RemoveAll(store.All()); }
        catch (GraftException e) { return [new(store.Root, e.Message), .. RemoveAll([])]; }
    }

    internal IReadOnlyList<HookLeft> RemoveAll(IEnumerable<Account> accounts)
    {
        var left = new List<HookLeft>();
        foreach (var home in accounts.Where(a => Refusal(a) is null).Select(a => Files.Full(TokenRecords.Home(a))).Concat(Noted()).Distinct(StringComparer.OrdinalIgnoreCase).ToList())
        {
            // Many files can't be read for a reason that has nothing to do with us.
            if (RemoveKinds(home) is { } e && MayHold(home)) left.Add(new(FileIn(home), e.Message));
        }
        return left;
    }

    /// What is wrong with the list of one event doesn't keep the other entry in. Hands back the first thing that went wrong.
    private GraftException? RemoveKinds(string home)
    {
        GraftException? first = null;
        foreach (var kind in Enum.GetValues<HookKind>())
            try { Change(home, kind, Aim.Remove); }
            catch (GraftException e) { first ??= e; }
        return first;
    }

    private void Write(Account account, HookKind kind, Aim aim)
    {
        var home = HomeOf(account);
        RefuseLinks(account, home);
        (check ?? HookProgram.Require)(program);
        Change(home, kind, aim);
    }

    private static string? Refusal(Account account) =>
        account.Provider != Provider.Claude ? "This works only for accounts of Claude."
        : account.LimitsOnly ? Account.OnlyRead
        : account.IsPlace || account.IsExport ? "OmniGraft only reads this folder, so it changes nothing in it."
        : Wsl.IsPath(TokenRecords.Home(account)) ? "This account's folder is inside Linux, where Claude Code can't start OmniGraft."
        : null;

    private static string HomeOf(Account account) => Refusal(account) is { } why ? throw new GraftException(why) : Files.Full(TokenRecords.Home(account));

    /// The person can have linked the usual folder. For any other, a link could lead into the folder of another account.
    private static void RefuseLinks(Account account, string home)
    {
        if (account.IsDefault) return;
        for (var at = home; at is not null; at = Path.GetDirectoryName(at))
            if (Files.IsLink(at)) throw new GraftException($"{at} is a link to another folder, so OmniGraft changes no settings in it.");
    }

    /// Whether something was changed.
    private bool Change(string home, HookKind kind, Aim aim)
    {
        lock (gate)
        {
            var file = FileIn(home);
            try
            {
                var changed = Try(home, file, kind, aim);
                if (aim == Aim.Remove) Forget(home, kind);
                return changed;
            }
            catch (Exception e) when (e is GraftException or IOException or UnauthorizedAccessException)
            {
                // What was kept for an entry that never came to be isn't needed.
                try { Forget(home, kind); }
                catch (Exception other) when (other is GraftException or IOException or UnauthorizedAccessException) { }
                if (e is GraftException) throw;
                throw new GraftException($"{file} couldn't be changed. {e.Message}");
            }
        }
    }

    private bool Try(string home, string file, HookKind kind, Aim aim)
    {
        for (var attempt = 0; attempt <= Restarts; attempt++)
        {
            var before = Files.Retry(() => Read(file));
            var text = before is null ? null : new HookText(before, file, instance, HomeId(home), kind);
            var found = text?.Count ?? 0;
            if (aim == Aim.Remove ? found == 0 : found > 0 && text!.IsRight(program)) return false;
            if (aim == Aim.Repair && found == 0) throw new GraftException("The entry of OmniGraft isn't in these settings any more. Turn this on again.");
            if (before is not null && File.GetAttributes(file).HasFlag(FileAttributes.ReadOnly)) throw new GraftException($"{file} is read-only, so nothing was changed.");
            var note = ReadNote(home, kind);
            byte[]? after;
            if (aim == Aim.Remove) after = text!.Without(note?.Made ?? HookMade.Nothing, note?.Blank ?? "");
            else if (found > 0)
            {
                after = text!.Repaired(program);
                if (note is null) Keep(home, kind, before, new(file, HookMade.Nothing, ""));
            }
            else
            {
                (after, var made, var blank) = HookText.With(before, file, program, instance, HomeId(home), kind);
                Keep(home, kind, before, new(file, made, blank));
            }
            BeforeWrite?.Invoke();
            if (!Replace(file, before, after)) continue;
            if (aim == Aim.Remove && note is not null) PassOn(home, kind, note);
            return true;
        }
        throw new GraftException($"Another program keeps changing {file}, so OmniGraft left it alone. Try again in a moment.");
    }

    /// What was made for this entry stays for one of another kind, which has to take it away in its turn. Of two that made the same, only the first
    /// saw what was between the brackets.
    private void PassOn(string home, HookKind from, Note note)
    {
        var to = from == HookKind.Ask ? HookKind.Say : HookKind.Ask;
        if (ReadNote(home, to) is not { Made: >= HookMade.List } its || note.Made < its.Made || note.Made == its.Made && note.Blank.Length == 0) return;
        if (File.Exists(BackupOf(home, from))) Files.WriteAtomic(BackupOf(home, to), File.ReadAllBytes(BackupOf(home, from)), isPrivate: true);
        else File.Delete(BackupOf(home, to));
        Files.WriteAtomic(NoteOf(home, to), JsonSerializer.Serialize(its with { Made = note.Made, Blank = note.Blank }));
    }

    private HookText? Load(string home, HookKind kind) => FileIn(home) is var file && Files.Retry(() => Read(file)) is { } bytes ? new(bytes, file, instance, HomeId(home), kind) : null;

    /// Null when there is no file.
    private static byte[]? Read(string file)
    {
        // An entry on a disk that isn't connected isn't gone.
        if (Path.GetPathRoot(file) is { } disk && !Directory.Exists(disk)) throw new IOException($"{disk} isn't connected.");
        try
        {
            // Files.IsLink knows only folders. Writing would put a plain file in place of the link.
            if (File.GetAttributes(file).HasFlag(FileAttributes.ReparsePoint)) throw new GraftException($"{file} is a link to another file, so OmniGraft doesn't change it.");
            return File.ReadAllBytes(file);
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return null; }
    }

    /// False when the file isn't as it was before. Null stands for no file.
    private static bool Replace(string file, byte[]? before, byte[]? after)
    {
        bool IsSame() => Read(file) is { } now ? before is not null && now.AsSpan().SequenceEqual(before) : before is null;
        if (after is null) return Files.Retry(() => { if (!IsSame()) return false; File.Delete(file); return true; });
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temp, FileMode.Create))
            {
                // Before anything is in it: the settings can hold keys, and the folder may let more people read than the file did.
                if (before is not null) CopyAccess(file, temp);
                stream.Write(after);
                stream.Flush(flushToDisk: true);
            }
            if (before is not null) File.SetAttributes(temp, File.GetAttributes(file) & (FileAttributes.Hidden | FileAttributes.System | FileAttributes.Archive | FileAttributes.NotContentIndexed));
            // Compared again at each try, because the other program may be writing.
            return Files.Retry(() =>
            {
                if (!IsSame()) return false;
                try { File.Move(temp, file, overwrite: before is not null); }
                catch (IOException) when (before is null && File.Exists(file)) { return false; }
                return true;
            });
        }
        // The file was there a moment ago.
        catch (FileNotFoundException) when (before is not null && !File.Exists(file)) { return false; }
        finally { File.Delete(temp); }
    }

    private static void CopyAccess(string from, string to)
    {
        var access = new FileSecurity();
        access.SetSecurityDescriptorBinaryForm(new FileInfo(from).GetAccessControl(AccessControlSections.Access).GetSecurityDescriptorBinaryForm(), AccessControlSections.Access);
        new FileInfo(to).SetAccessControl(access);
    }

    /// The bytes as they were before our entry, for the person to go back to if anything is wrong.
    private void Keep(string home, HookKind kind, byte[]? before, Note note)
    {
        Directory.CreateDirectory(Own);
        if (before is null) File.Delete(BackupOf(home, kind));
        // The settings can hold keys.
        else Files.WriteAtomic(BackupOf(home, kind), before, isPrivate: true);
        Files.WriteAtomic(NoteOf(home, kind), JsonSerializer.Serialize(note));
    }

    /// Deletes what was kept, once the entry is surely gone. The settings can hold keys, so no copy of them stays behind.
    private void Forget(string home, HookKind kind)
    {
        // The note last, because it leads back here if this fails.
        string[] kept = [BackupOf(home, kind), NoteOf(home, kind)];
        if (!kept.Any(File.Exists) || Load(home, kind) is { Count: > 0 }) return;
        try { foreach (var file in kept) Files.Retry(() => { File.Delete(file); return true; }); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new GraftException($"The entry is gone, but a copy of the earlier settings is left in {Own}. Delete it yourself. {e.Message}"); }
    }

    /// Null when there is none. Without it, empty brackets can stay behind in the settings, which do no harm.
    private Note? ReadNote(string home, HookKind kind)
    {
        try
        {
            return JsonSerializer.Deserialize<Note>(Files.Retry(() => File.ReadAllText(NoteOf(home, kind)))) is { Path: not null, Blank: not null } note
                && Files.Same(note.Path, FileIn(home)) && note.Blank.All(c => c is ' ' or '\t' or '\r' or '\n') ? note : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    private List<string> Noted()
    {
        var homes = new List<string>();
        if (!Directory.Exists(Own)) return homes;
        foreach (var file in Directory.EnumerateFiles(Own, "*.json"))
        {
            try
            {
                if (JsonSerializer.Deserialize<Note>(File.ReadAllText(file))?.Path is { } path && Path.IsPathFullyQualified(path) && Path.GetDirectoryName(path) is { } home && Enum.GetValues<HookKind>().Any(k => Files.Same(NoteOf(home, k), file))) homes.Add(home);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or ArgumentException) { }
        }
        return homes;
    }

    private bool MayHold(string home)
    {
        if (Enum.GetValues<HookKind>().Any(k => File.Exists(NoteOf(home, k)) || File.Exists(BackupOf(home, k)))) return true;
        try { return File.ReadAllText(FileIn(home)).Contains(HomeId(home), StringComparison.OrdinalIgnoreCase); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }
}

/// <summary>The outermost thing that had to be made for our entry.</summary>
internal enum HookMade { Nothing, List, Hooks, File }

/// <summary>A settings file as bytes. JSON is only read to find places in it, and never written anew.</summary>
internal sealed class HookText
{
    /// <summary>Start and End are those of the value, and From is where its name begins, if it has one.</summary>
    private sealed record Node(JsonTokenType Kind, string? Name, int From, int Start, int End, List<Node> Inside);

    /// <summary>One of our entries. List is the array its group is in.</summary>
    private sealed record Entry(Node Group, Node Handlers, Node Handler);

    private const string Hooks = "hooks";
    private readonly byte[] bytes;
    private readonly string file, instance, home;
    private readonly HookKind kind;
    private readonly Node root;
    private readonly Node? hooks, list;
    private readonly List<Entry> ours = [];

    public int Count => ours.Count;
    public bool AllOff => root.Inside.LastOrDefault(n => n.Name == "disableAllHooks")?.Kind == JsonTokenType.True;

    /// Throws when anything in it isn't as expected, so that nothing is changed.
    public HookText(byte[] bytes, string file, string instance, string home, HookKind kind)
    {
        (this.bytes, this.file, this.instance, this.home, this.kind) = (bytes, file, instance, home, kind);
        try
        {
            if (!Utf8.IsValid(bytes)) throw new JsonException();
            var start = bytes.AsSpan().StartsWith(Encoding.UTF8.Preamble) ? Encoding.UTF8.Preamble.Length : 0;
            var reader = new Utf8JsonReader(bytes.AsSpan(start));
            reader.Read();
            root = Find(ref reader, start);
            // Throws when anything follows.
            reader.Read();
            if (root.Kind != JsonTokenType.StartObject) throw new JsonException();
            hooks = Only(root, Hooks, JsonTokenType.StartObject);
            list = hooks is null ? null : Only(hooks, Event(kind), JsonTokenType.StartArray);
            foreach (var group in list?.Inside ?? [])
            {
                if (group.Kind != JsonTokenType.StartObject) throw Unexpected();
                if (Only(group, Hooks, JsonTokenType.StartArray) is { } handlers)
                    ours.AddRange(handlers.Inside.Where(IsOurs).Select(h => new Entry(group, handlers, h)));
            }
        }
        // The second is for text that is half a character.
        catch (Exception e) when (e is JsonException or InvalidOperationException)
        {
            throw new GraftException($"{file} has a mistake, a comment or an extra comma in it, so OmniGraft leaves it alone. Correct it, then try again.");
        }
    }

    private static Node Find(ref Utf8JsonReader reader, int offset, string? name = null, int? from = null)
    {
        var (kind, start, inside) = (reader.TokenType, offset + (int)reader.TokenStartIndex, new List<Node>());
        if (kind is JsonTokenType.StartObject or JsonTokenType.StartArray)
            while (reader.Read() && reader.TokenType is not (JsonTokenType.EndObject or JsonTokenType.EndArray))
            {
                if (reader.TokenType != JsonTokenType.PropertyName) { inside.Add(Find(ref reader, offset)); continue; }
                var (key, at) = (reader.GetString(), offset + (int)reader.TokenStartIndex);
                reader.Read();
                inside.Add(Find(ref reader, offset, key, at));
            }
        return new(kind, name, from ?? start, start, offset + (int)reader.BytesConsumed, inside);
    }

    private Node? Only(Node node, string name, JsonTokenType kind)
    {
        var found = node.Inside.Where(n => n.Name == name).ToList();
        if (found.Count > 1) throw new GraftException($"{file} has “{name}” twice in the same place, so OmniGraft leaves it alone. Correct it, then try again.");
        return found.Count == 0 ? null : found[0].Kind == kind ? found[0] : throw Unexpected();
    }

    private GraftException Unexpected() => new($"The hooks in {file} aren't written as Claude Code expects, so OmniGraft leaves them alone. Correct them, then try again.");

    private JsonElement Value(Node node) => JsonSerializer.Deserialize<JsonElement>(bytes.AsSpan(node.Start, node.End - node.Start));

    private bool IsOurs(Node handler) => handler.Kind == JsonTokenType.StartObject && Value(handler) is var its
        && its.TryGetProperty("command", out var command) && command.ValueKind == JsonValueKind.String
        && Path.GetFileName(command.GetString()!).Equals("omnigraft.exe", StringComparison.OrdinalIgnoreCase)
        && its.TryGetProperty("args", out var args) && args.ValueKind == JsonValueKind.Array && args.EnumerateArray().All(a => a.ValueKind == JsonValueKind.String)
        && args.EnumerateArray().Select(a => a.GetString()).SequenceEqual(Arguments(kind, instance, home), StringComparer.OrdinalIgnoreCase);

    private static string Event(HookKind kind) => kind == HookKind.Say ? "SessionStart" : "PermissionRequest";
    /// One program serves a session until it ends, also after /clear, so it is only started with a session.
    private static string Matcher(HookKind kind) => kind == HookKind.Say ? "startup|resume" : "*";
    private static string[] Arguments(HookKind kind, string instance, string home) => kind == HookKind.Say ? ["hook", "listen", "claude", instance, home] : ["hook", "claude", instance, home];
    /// Without "async", Claude Code would wait for the program that stays.
    private static object Handler(string program, string instance, string home, HookKind kind) => kind == HookKind.Say
        ? new { type = "command", command = Files.Full(program), args = Arguments(kind, instance, home), async = true, timeout = 600 }
        : new { type = "command", command = Files.Full(program), args = Arguments(kind, instance, home), timeout = 600 };

    /// Whether there is one of ours, as it would be written now.
    public bool IsRight(string program)
    {
        if (Count != 1) return false;
        var (its, wanted) = (Value(ours[0].Handler), JsonSerializer.SerializeToElement(Handler(program, instance, home, kind)));
        return its.EnumerateObject().Count() == wanted.EnumerateObject().Count() && wanted.EnumerateObject().All(w => its.TryGetProperty(w.Name, out var value)
            && (w.Name switch { "command" => Files.Same(value.GetString()!, w.Value.GetString()!), "args" => true, _ => JsonElement.DeepEquals(value, w.Value) }));
    }

    /// With our entry as the last one. Blank is what was between the brackets that were empty until now.
    public static (byte[] Bytes, HookMade Made, string Blank) With(byte[]? before, string file, string program, string instance, string home, HookKind kind)
    {
        var text = new HookText(before ?? "{}\n"u8.ToArray(), file, instance, home, kind);
        object[] groups = [new { matcher = Matcher(kind), hooks = new[] { Handler(program, instance, home, kind) } }];
        var (made, place) = before is null ? (HookMade.File, text.root) : text.hooks is null ? (HookMade.Hooks, text.root) : text.list is null ? (HookMade.List, text.hooks) : (HookMade.Nothing, text.list);
        var blank = place.Inside.Count > 0 ? "" : Encoding.UTF8.GetString(text.bytes, place.Start + 1, place.End - place.Start - 2);
        var after = made switch
        {
            HookMade.Nothing => text.Append(place, null, groups[0]),
            HookMade.List => text.Append(place, Event(kind), groups),
            _ => text.Append(place, Hooks, new Dictionary<string, object> { [Event(kind)] = groups }),
        };
        // Taking it out again must give what was there.
        var check = new HookText(after, file, instance, home, kind);
        if (!check.IsRight(program) || !(check.Without(made, blank) is { } back ? before is not null && back.AsSpan().SequenceEqual(before) : before is null)) throw Unsure(file);
        return (after, made, blank);
    }

    private static GraftException Unsure(string file) => new($"OmniGraft couldn't make sure that everything else in {file} stays as it is, so nothing was changed.");

    /// Null when the file was made for our entry and nothing else is in it.
    public byte[]? Without(HookMade made, string blank)
    {
        var text = this;
        while (text.Count > 0)
        {
            if (text.CutLast(made, blank) is not { } next) return null;
            text = new(next, file, instance, home, kind);
        }
        return text.bytes;
    }

    private byte[]? CutLast(HookMade made, string blank)
    {
        var (group, handlers, handler) = ours[^1];
        if (handlers.Inside.Count > 1 || !IsAsMade(group)) return Cut(handlers, handler, "");
        if (list!.Inside.Count > 1 || made < HookMade.List) return Cut(list, group, blank);
        if (hooks!.Inside.Count > 1 || made < HookMade.Hooks) return Cut(hooks, list, blank);
        return root.Inside.Count > 1 || made < HookMade.File ? Cut(root, hooks, blank) : null;
    }

    /// Nothing was added to the group but handlers.
    private bool IsAsMade(Node group) => group.Inside.Count == 2 && group.Inside.Any(n => n.Name == "matcher" && n.Kind == JsonTokenType.String && Value(n).GetString() == Matcher(kind));

    /// Takes one comma along. What is left empty gets back what was in it.
    private byte[] Cut(Node place, Node node, string blank)
    {
        var index = place.Inside.IndexOf(node);
        return index > 0 ? Splice(place.Inside[index - 1].End, node.End, "")
            : place.Inside.Count > 1 ? Splice(node.From, place.Inside[1].From, "")
            : Splice(place.Start + 1, place.End - 1, blank);
    }

    /// Any more of ours are taken out, and the first is written anew in its place.
    public byte[] Repaired(string program)
    {
        var text = this;
        while (text.Count > 1) text = new(text.CutLast(HookMade.Nothing, "")!, file, instance, home, kind);
        var node = text.ours[0].Handler;
        var after = text.Splice(node.Start, node.End, text.Write(Handler(program, instance, home, kind), text.IndentBefore(node.From)));
        return new HookText(after, file, instance, home, kind).IsRight(program) ? after : throw Unsure(file);
    }

    private byte[] Append(Node place, string? name, object value)
    {
        string Text(string? indent) => (name is null ? "" : JsonSerializer.Serialize(name) + (indent is null ? ":" : ": ")) + Write(value, indent);
        if (place.Inside.Count > 0)
        {
            var (last, beside) = (place.Inside[^1].End, IndentBefore(place.Inside[^1].From));
            return Splice(last, last, "," + (beside is null ? "" : NewLine + beside) + Text(beside));
        }
        // All on one line stays so, unless there is nothing in the file yet.
        if (!bytes.Contains((byte)'\n') && place != root) return Splice(place.Start + 1, place.End - 1, Text(null));
        var outer = IndentOfLine(place.Start);
        return Splice(place.Start + 1, place.End - 1, NewLine + outer + Step + Text(outer + Step) + NewLine + outer);
    }

    private byte[] Splice(int from, int to, string text) => [.. bytes.AsSpan(0, from), .. Encoding.UTF8.GetBytes(text), .. bytes.AsSpan(to)];

    private string NewLine => Array.IndexOf(bytes, (byte)'\n') is > 0 and var at && bytes[at - 1] == '\r' ? "\r\n" : "\n";

    /// What one level is indented by.
    private string Step => root.Inside.Count > 0 && IndentBefore(root.Inside[0].From) is { Length: > 0 } its && its.All(c => c == its[0]) ? its : "  ";

    /// Null when something else is before it on the line.
    private string? IndentBefore(int at)
    {
        var from = at;
        while (from > 0 && bytes[from - 1] is (byte)' ' or (byte)'\t') from--;
        return from > 0 && bytes[from - 1] == '\n' ? Encoding.UTF8.GetString(bytes, from, at - from) : null;
    }

    private string IndentOfLine(int at)
    {
        var from = Array.LastIndexOf(bytes, (byte)'\n', at) + 1;
        var to = from;
        while (bytes[to] is (byte)' ' or (byte)'\t') to++;
        return Encoding.UTF8.GetString(bytes, from, to - from);
    }

    /// On one line without an indent.
    private string Write(object value, string? indent) => JsonSerializer.Serialize(value, new JsonSerializerOptions
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, WriteIndented = indent is not null, IndentCharacter = Step[0], IndentSize = Math.Min(Step.Length, 127), NewLine = NewLine,
    }).Replace("\n", "\n" + indent);
}

/// <summary>Claude Code starts the program by itself, as the person who uses it. So nobody else may be able to put another in its place.</summary>
internal static class HookProgram
{
    // Generic rights are ones that Windows has not translated yet: GENERIC_WRITE and GENERIC_ALL.
    private const FileSystemRights Generic = (FileSystemRights)0x50000000;
    private const FileSystemRights Taking = FileSystemRights.Delete | FileSystemRights.DeleteSubdirectoriesAndFiles | FileSystemRights.ChangePermissions | FileSystemRights.TakeOwnership | Generic;
    private const string TrustedInstaller = "S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464", OwnerRights = "S-1-3-4";

    public static void Require(string program)
    {
        const string Advice = "Install OmniGraft, or move its folder into your own user folder, then try again.";
        try
        {
            if (!Path.IsPathFullyQualified(program) || program.StartsWith(@"\\") || new DriveInfo(program).DriveType != DriveType.Fixed)
                throw new GraftException($"OmniGraft has to be on a disk of this PC for this. {Advice}");
            if (!File.Exists(program) || !Path.GetFileName(program).Equals("omnigraft.exe", StringComparison.OrdinalIgnoreCase))
                throw new GraftException($"{program} isn't there, and Claude Code would have to start it. Install OmniGraft again, then try again.");
            RequireOwnPlace(program, Advice);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or NotSupportedException)
        {
            throw new GraftException($"OmniGraft couldn't check who can change its folder. {Advice} {e.Message}");
        }
    }

    internal static void RequireOwnPlace(string program, string advice)
    {
        for (var at = Files.Full(program); Path.GetDirectoryName(at) is { } above; at = above)
            if (File.GetAttributes(at).HasFlag(FileAttributes.ReparsePoint)) throw new GraftException($"{at} is a link to another place. {advice}");
        using var identity = WindowsIdentity.GetCurrent();
        // A drive letter can be made up, and stand for a folder that others can change.
        var real = Files.Real(program);
        for (var at = real; at is not null; at = Path.GetDirectoryName(at))
        {
            FileSystemSecurity access = at == real ? new FileInfo(at).GetAccessControl() : new DirectoryInfo(at).GetAccessControl();
            if (OthersCanChange(access, Path.GetDirectoryName(at) is null, identity.User!)) throw new GraftException($"Other people who use this PC could change {at}, and so put another program in the place of OmniGraft. {advice}");
        }
    }

    /// At the root of a disk, only what lets someone replace the next folder counts: everybody may make new folders there.
    /// Refusals aren't taken into account, so the answer can only be too careful.
    internal static bool OthersCanChange(FileSystemSecurity access, bool isRoot, SecurityIdentifier me)
    {
        var rights = isRoot ? Taking : Taking | FileSystemRights.Write;
        // An owner can always give themselves every right.
        return !IsTrusted(access.GetOwner(typeof(SecurityIdentifier)) as SecurityIdentifier, me)
            || access.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>().Any(r => r.AccessControlType == AccessControlType.Allow
                && !r.PropagationFlags.HasFlag(PropagationFlags.InheritOnly) && (r.FileSystemRights & rights) != 0
                && !IsTrusted((SecurityIdentifier)r.IdentityReference, me) && !IsApp((SecurityIdentifier)r.IdentityReference));
    }

    private static bool IsTrusted(SecurityIdentifier? who, SecurityIdentifier me) => who is not null && (who == me || who.IsWellKnown(WellKnownSidType.BuiltinAdministratorsSid)
        || who.IsWellKnown(WellKnownSidType.LocalSystemSid) || who.IsWellKnown(WellKnownSidType.CreatorOwnerSid) || who.Value is TrustedInstaller or OwnerRights);

    /// Apps from the Store have marks of their own, also on the usual folder for programs. Those only narrow what the person using the app may do.
    private static bool IsApp(SecurityIdentifier who) => who.Value.StartsWith("S-1-15-");
}
