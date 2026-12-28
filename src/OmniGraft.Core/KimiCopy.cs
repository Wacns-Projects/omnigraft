using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace OmniGraft.Core;

/// <summary>Copies a conversation of Kimi into another account, as Kimi's own fork does it in one (public source of 2.11.1): with an ID of its own in all places that have it, and a line in each record that says so.</summary>
internal static class KimiCopy
{
    private const long LeaveFree = 1L << 30;
    private const string Made = ".omnigraft-", Ending = ".tmp", About = "state.json";
    /// Kimi leaves these out too: they are about the session that was open.
    private static readonly string[] LeftOut = [About, "logs", "upcoming-goals.json", "presence"];

    /// Always the same for the same conversation, so that a second copy is noticed.
    public static string IdFor(string id)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes("omnigraft copy of " + id.ToLowerInvariant()))[..16];
        // As in any random one.
        (bytes[6], bytes[8]) = ((byte)(bytes[6] & 0x0F | 0x40), (byte)(bytes[8] & 0x3F | 0x80));
        return "session_" + new Guid(bytes, bigEndian: true).ToString("D");
    }

    /// Whether one is the other, or a copy of it in another account.
    internal static bool IsSame(string id, string other) => id.Equals(other, StringComparison.OrdinalIgnoreCase) || IdFor(id).Equals(other, StringComparison.OrdinalIgnoreCase) || IdFor(other).Equals(id, StringComparison.OrdinalIgnoreCase);

    /// Whether the account has the conversation, a copy of it, or the one that it is a copy of.
    public static bool IsIn(Account account, string id) => ChatSessions.Folders(account).Any(f => f.Name.Equals(id, StringComparison.OrdinalIgnoreCase) || f.Name.Equals(IdFor(id), StringComparison.OrdinalIgnoreCase) || IdFor(f.Name).Equals(id, StringComparison.OrdinalIgnoreCase));

    /// The folder that Kimi keeps the sessions of a project in. It looks for it by this name.
    internal static string GroupOf(string folder)
    {
        var path = folder.Replace('\\', '/').TrimEnd('/');
        var name = new StringBuilder();
        foreach (var c in path[(path.LastIndexOf('/') + 1)..].ToLowerInvariant())
            if (char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-') name.Append(c); else if (name.Length == 0 || name[^1] != '\0') name.Append('\0');
        var slug = name.Replace('\0', '-').ToString().Trim('-');
        slug = (slug.Length > 40 ? slug[..40] : slug).Trim('-');
        return $"wd_{(slug is "" or "." or ".." ? "workspace" : slug)}_{Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(path)))[..12]}";
    }

    public static void Copy(Chat chat, Account target, Func<Provider, string, IReadOnlyList<string>, string?> whyNotClosed, CancellationToken cancel)
    {
        var (from, to, source) = (Files.Full(TokenRecords.Home(chat.Home)), Files.Full(TokenRecords.Home(target)), SessionFiles.FolderOf(chat)!);
        if (IsIn(target, chat.Id)) throw new GraftException(Phrase.Of("That account already has this conversation, so nothing was copied."));
        var (files, folders) = SessionFiles.Belonging(chat);
        DeletedChats.RefuseUnlessClosed(whyNotClosed, Provider.Kimi, from, folders);
        if (!Files.HasRoom(to, files.Sum(f => new FileInfo(f).Length) + LeaveFree)) throw new GraftException(Phrase.Of("There is too little room on the disk to copy it."));
        var hashes = files.ToDictionary(f => f, DeletedChats.HashOf);
        var group = Path.GetFileName(Path.GetDirectoryName(source))!;
        var about = Read(Path.Combine(source, About), chat.Id, group);
        var agents = about["agents"]!.AsObject();
        var organization = KimiRecord.OrganizationIn(about["snapshot"]);
        var id = IdFor(chat.Id);
        var parent = Path.Combine(to, "sessions", group);
        if (DeletedChats.HasLink(parent, to)) throw new GraftException(Phrase.Of("A folder of that account is a link to another place, so OmniGraft doesn't copy it."));
        foreach (var old in Files.Abandoned(to, Ending).Where(f => Path.GetFileName(f).StartsWith(Made, StringComparison.Ordinal))) Files.DeleteTree(old);
        // Kimi doesn't look here, and gets all of it at once under its name.
        var made = Path.Combine(to, Made + Guid.NewGuid().ToString("N")[..8] + Ending);
        var isNew = false;
        try
        {
            foreach (var folder in folders.Where(f => !IsLeftOut(f))) Directory.CreateDirectory(Path.Combine(made, Path.GetRelativePath(source, folder)));
            foreach (var file in files.Where(f => !IsLeftOut(f)))
            {
                cancel.ThrowIfCancellationRequested();
                DeletedChats.CopyWhole(file, Path.Combine(made, Path.GetRelativePath(source, file)), DateTime.UtcNow, its => { if (hashes[file] != its) throw Changed(); });
            }
            var hadInstructions = false;
            foreach (var (agent, its) in agents)
            {
                var record = Path.Combine(made, "agents", agent, "wire.jsonl");
                RefuseUnlessWhole(record);
                File.SetAttributes(record, FileAttributes.Normal);
                hadInstructions |= KimiRecord.Write(record, record + Ending, agent, organization, cancel);
                File.Move(record + Ending, record, overwrite: true);
                its!["homedir"] = $"{to}/sessions/{group}/{id}/agents/{agent}".Replace('\\', '/');
            }
            // Kimi puts them into the prompt of each agent, so they are there in another form.
            if (organization is not null && !hadInstructions) throw KimiRecord.Bound();
            about["id"] = id;
            about["forkedFrom"] = chat.Id;
            about["createdAt"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            about["archived"] = false;
            about.Remove("archivedAt");
            // What the other account's organization told Kimi. Kimi asks for it only when a session begins, so that of the new account doesn't come into the copy.
            about.Remove("snapshot");
            if (about["custom"] is JsonObject custom) custom.Remove("goal");
            Files.WriteAtomic(Path.Combine(made, About), about.ToJsonString());
            // What was written to it meanwhile would be missing from the copy.
            DeletedChats.RefuseUnlessClosed(whyNotClosed, Provider.Kimi, from, folders);
            if (!SessionFiles.Belonging(chat).Files.ToHashSet().SetEquals(files) || files.Any(f => DeletedChats.HashOf(f) != hashes[f])) throw Changed();
            if (IsIn(target, chat.Id)) throw new GraftException(Phrase.Of("That account already has this conversation, so nothing was copied."));
            isNew = !Directory.Exists(parent);
            Directory.CreateDirectory(parent);
            Files.Move(made, Path.Combine(parent, id));
            isNew = false;
        }
        finally
        {
            try { Files.DeleteTree(made); if (isNew) Directory.Delete(parent); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }

        // Kimi doesn't open an agent that the session doesn't name, so nothing would be cleared from its record.
        bool IsLeftOut(string path) => Path.GetRelativePath(source, path).Split(Path.DirectorySeparatorChar) is var parts && (LeftOut.Contains(parts[0], StringComparer.OrdinalIgnoreCase)
            || parts.Length > 1 && parts[0].Equals("agents", StringComparison.OrdinalIgnoreCase) && !agents.Any(a => a.Key.Equals(parts[1], StringComparison.OrdinalIgnoreCase)));
    }

    private static GraftException Changed() => new(Phrase.Of("This conversation changed while it was being copied. Try again when it isn't in use."));

    /// Only a session that says what is known here. Kimi would find a copy of another one under the wrong project, or not at all.
    private static JsonObject Read(string file, string id, string group)
    {
        JsonObject? about = null;
        try { about = File.Exists(file) ? JsonNode.Parse(File.ReadAllBytes(file), documentOptions: new() { AllowDuplicateProperties = false }) as JsonObject : null; }
        catch (JsonException) { }
        var its = about is null ? null : (JsonElement?)about.Deserialize<JsonElement>();
        if (its.Field("version").Number() != 2 || its.Field("id").Text() != id || Directory.Exists(Path.Combine(Path.GetDirectoryName(file)!, "session-meta")) || its.Field("agents") is not { ValueKind: JsonValueKind.Object } agents
            || agents.Field("main") is null || agents.EnumerateObject().Any(a => a.Value.ValueKind != JsonValueKind.Object || !KimiChats.IsAgent(a.Name)))
            throw KimiRecord.Unknown();
        var folders = new[] { its.Field("cwd").Text(), its.Field("environmentCwd").Text() }.OfType<string>().ToList();
        if (its.Field("environmentId").Text() is not (null or "local") || folders.Count == 0 || folders.Any(f => GroupOf(f) != group))
            throw new GraftException(Phrase.Of("Kimi keeps this conversation under a project that the other account doesn't know, so OmniGraft can't copy it."));
        return about!;
    }

    /// Kimi adds to a record only when it begins as one, and a line that was cut off would spoil the next.
    private static void RefuseUnlessWhole(string record)
    {
        if (File.Exists(record))
        {
            using var stream = File.OpenRead(record);
            using var reader = new StreamReader(stream);
            var first = JsonFields.Parse(reader.ReadLine() ?? "");
            if (first.Field("type").Text() == "metadata" && stream.Seek(-1, SeekOrigin.End) >= 0 && stream.ReadByte() == '\n') return;
        }
        throw new GraftException(Phrase.Of("A record of this conversation isn't whole, so OmniGraft can't copy it."));
    }
}
