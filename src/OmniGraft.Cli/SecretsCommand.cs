using System.Globalization;
using System.Text.Json;
using OmniGraft.Core;

/// <summary>omnigraft secrets: keys and passwords that were left in conversations, always masked.</summary>
internal static class SecretsCommand
{
    public const string Usage = "omnigraft secrets [<app> [<name>]] [--json]";
    /// For scripts. 1 and 2 are those of every command.
    public const int Clean = 0, Found = 3, Incomplete = 4;

    public static int Run(string root, IReadOnlyList<Account> accounts, bool json, TextWriter output, TextWriter? progress)
    {
        // Without them everything is shown, as in the window.
        var (marks, unknown) = (SecretMarks.New(), "");
        try { marks = new HarmlessSecrets(root).Load(); }
        catch (GraftException e) { unknown = e.Message; }
        var kept = new KeptChats(root);
        var (chats, lost, hits) = (new List<Chat>(), 0, new List<SecretHit>());
        var gone = accounts.Where(TokenPlaces.IsGone).ToList();
        var there = accounts.Except(gone).ToList();
        foreach (var account in there)
            try
            {
                var list = kept.Merge(account, ChatFiles.List(account, default), default);
                chats.AddRange(list.Chats);
                lost += SecretSearch.LostIn(account, list);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or GraftException) { if (account.IsExport) lost++; } // the search tries it again, and counts it then
        var shown = -1;
        var gaps = SecretSearch.Find(there, chats, marks, found => { lock (hits) hits.AddRange(found); }, new Direct(part =>
        {
            if ((int)(part * 100) is var now && now > shown) progress?.Write($"\rLooking through {chats.Count} conversations: {shown = now}% ");
        }), default) + lost;
        progress?.WriteLine();

        var harmless = hits.Where(h => marks.Harmless.Contains(h.Mark)).Select(h => h.Mark).Distinct().Count();
        var groups = hits.Where(h => !marks.Harmless.Contains(h.Mark)).GroupBy(h => h.Mark).OrderByDescending(g => g.Max(h => h.At)).Select(g => g.OrderByDescending(h => h.At).ToList()).ToList();
        if (json)
            output.WriteLine(JsonSerializer.Serialize(new
            {
                Conversations = chats.Count, gaps.Unread, LinksNotFollowed = gaps.Links, FoldersNotFound = gone.Select(a => a.Name),
                Harmless = unknown.Length > 0 ? (int?)null : harmless,
                Secrets = groups.Select(g => new
                {
                    Kind = g[0].Kind.Key, g[0].Kind.Name, Shown = Plain(g[0].Shown),
                    Places = g.Select(h => new
                    {
                        App = Providers.Key(h.Chat.Home.Provider), Account = h.Chat.Home.Name, Conversation = h.IsLoose ? null : (h.Of ?? h.Chat).Id, Title = Plain(h.Title), Folder = Plain(h.Folder), HelperAgent = h.IsOfHelper,
                        AnotherVersion = h.Chat.Version.Length > 0, Step = WhereOf(h), h.At, h.Times,
                    }),
                }),
            }, new JsonSerializerOptions { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase }));
        else
        {
            foreach (var group in groups)
            {
                output.WriteLine($"{group[0].Kind.Name}: {Plain(group[0].Shown)}");
                foreach (var hit in group)
                {
                    var (its, app) = (hit.Of ?? hit.Chat, hit.Chat.Home.Provider);
                    output.WriteLine($"  {hit.At.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)}  {Providers.Label(app)} ({hit.Chat.Home.Name}), {WhereOf(hit)}{(hit.Chat.Helper is not null ? " of a helper agent" : hit.Chat.Version.Length > 0 ? " in another version" : "")}{(hit.Times > 1 ? $", {hit.Times} times" : "")}: {(hit.Title.Length > 0 ? Plain(hit.Title) : hit.Folder.Length > 0 ? $"in {Plain(hit.Folder)}" : "without a title")}");
                    // One that isn't in the list can't be opened, such as that of a helper whose conversation is gone.
                    if (hit.IsListed) output.WriteLine($"    omnigraft chat {Providers.Key(app)} {its.Id}");
                }
                output.WriteLine();
            }
            output.WriteLine(groups.Count == 0 ? "Nothing found. There may still be some: only known kinds are found, and what looks like an example is left out."
                : $"{(groups.Count == 1 ? "1 key or password" : $"{groups.Count} keys and passwords")} found. For each, get a new one from its maker first, then have the old one withdrawn there.\nDeleting the conversation doesn't make it safe again.");
            if (harmless > 0) output.WriteLine($"{harmless} marked as harmless in OmniGraft's window {(harmless == 1 ? "is" : "are")} left out.");
            if (unknown.Length > 0) output.WriteLine(unknown);
            if (gaps.Unread > 0) output.WriteLine($"{gaps.Unread} {(gaps.Unread == 1 ? "file or folder" : "files or folders")} couldn't be read to the end.");
            if (gaps.Links > 0) output.WriteLine($"{(gaps.Links == 1 ? "1 link to another folder wasn't" : $"{gaps.Links} links to other folders weren't")} followed.");
            if (gone.Count > 0) output.WriteLine($"{(gone.Count == 1 ? "The folder" : "The folders")} of {string.Join(" and ", gone.Select(a => Plain(a.Name)))} can't be found now.");
        }
        return groups.Count > 0 ? Found : !gaps.IsNone || gone.Count > 0 ? Incomplete : Clean;
    }

    private static string WhereOf(SecretHit hit) => hit.Aside.Length > 0 ? hit.Aside : hit.Step switch
    {
        StepKind.Prompt => "prompt", StepKind.Reply => "reply", StepKind.Thinking => "thinking", StepKind.Command => "command", StepKind.Result => "output", StepKind.Change => "file change", _ => "note",
    };

    /// A title can hold signs that would steer the terminal.
    private static string Plain(string text) => string.Concat(text.Replace('•', '*').Select(c => char.IsControl(c) ? ' ' : c));
}
