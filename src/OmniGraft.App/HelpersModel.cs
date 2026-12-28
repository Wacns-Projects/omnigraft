using System.Collections.Concurrent;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>A helper agent in the list. What it used comes later.</summary>
internal sealed class HelperRow(Chat chat, string heading, Func<string> time, bool isFirst, bool isLast) : TalkRow
{
    private string used = Phrase.Of("Counting…");

    public Chat Chat => chat;
    public string Key { get; } = HelpersModel.KeyOf(chat);
    public string Title { get; } = ChatModel.OneLine(HiddenNames.Own(chat.Title), 300) is { Length: > 0 } title ? title : HelpersModel.Untitled;
    /// Over the first one of a workflow, otherwise "".
    public override string Heading => heading;
    public override bool IsFirst => isFirst;
    public override bool IsLast => isLast;
    public string Detail => string.Join(" · ", new[] { ChatModel.OneLine(chat.Helper?.Kind ?? "", 100), time(), used }.Where(p => p.Length > 0));
    public string Spoken => string.Join(Phrase.Comma, new[] { Title, heading, Detail.Replace(" · ", Phrase.Comma) }.Where(p => p.Length > 0));
    public override string ToString() => Spoken;

    public void Show(HelperUse? use)
    {
        used = use is null ? Phrase.Of("tokens not recorded") : $"{TokensModel.ModelOf(use.Model)} · {Phrase.Of($"{Wording.Tokens(use.Tokens)}{(use.IsLow ? "+" : "")} tokens")}";
        Changed("");
    }

    public void TimesChanged() => Changed("");
}

/// <summary>The helper agents of one conversation. Their tokens are counted while the list is open, and nothing is saved. Used from the UI thread only.</summary>
internal sealed class HelpersModel : Observable
{
    internal static string Untitled => Phrase.Of("Helper agent without a description");

    private readonly IBackend backend;
    private readonly IReadOnlyList<Chat> all;
    private readonly DateTimeOffset now;
    private readonly CancellationTokenSource closed = new();
    private readonly Dictionary<string, HelperUse?> uses;
    private Task<bool> counting = Task.FromResult(false);
    private IReadOnlyList<Chat> shown;

    public HelpersModel(IBackend backend, string title, IReadOnlyList<Chat> all, IReadOnlyList<Chat> its, Func<DateTimeOffset> now, Dictionary<string, HelperUse?>? uses = null)
    {
        (this.backend, Title, this.all, shown, this.now, this.uses) = (backend, title, all, its, now(), uses ?? []);
        MakeRows();
    }

    /// One that went on since is counted again.
    internal static string KeyOf(Chat helper) => $"{helper.Key}|{helper.Size}|{helper.Last.UtcTicks}";

    public string Title { get; }
    public IReadOnlyList<HelperRow> Rows { get; private set; } = [];
    public HelperRow? Selected { get; set => Set(ref field, value); }

    public string AllText => shown.Count < all.Count ? Phrase.Of($"Show _all {Numbers.Count(all.Count)}") : "";
    public string Status
    {
        get
        {
            var (many, done) = (shown.Count, Rows.Count(r => uses.ContainsKey(r.Key)));
            if (done < many) return Phrase.Count(many, $"Counted {Numbers.Count(done)} of 1 helper agent.", $"Counted {Numbers.Count(done)} of {Numbers.Count(many):count} helper agents.");
            var tokens = Rows.Sum(r => uses[r.Key]?.Tokens ?? 0);
            if (tokens <= 0) return Phrase.Count(many, $"1 helper agent.", $"{Numbers.Count(many):count} helper agents.");
            var all = Wording.Tokens(tokens) + (Rows.Any(r => uses[r.Key]?.IsLow == true) ? "+" : "");
            return Phrase.Count(many, $"1 helper agent, {all} tokens in all.", $"{Numbers.Count(many):count} helper agents, {all} tokens in all.");
        }
    }

    public string Note => string.Join(" ", new[]
    {
        Phrase.Of("All replies are added up, with what was read from the cache."),
        all.Any(h => h.Home.Provider == Provider.Claude) ? Phrase.Of("Claude Code itself shows only the size of the last reply, so its number is smaller.") : "",
        Phrase.Of("The conversation’s own tokens aren’t in this."),
        Rows.Any(r => uses.GetValueOrDefault(r.Key)?.IsLow == true) ? Phrase.Of("+ means that Grok marked some of its counts as too low.") : "",
    }.Where(s => s.Length > 0));

    public void ShowAll() { shown = all; MakeRows(); Changed(""); }

    /// Another clock or form of numbers was chosen.
    public void TimesChanged() { foreach (var row in Rows) row.TimesChanged(); Changed(nameof(Status)); Changed(nameof(AllText)); }

    private void MakeRows()
    {
        var rows = new List<HelperRow>();
        // Those that were started by themselves come first, then one workflow after the other.
        foreach (var group in shown.GroupBy(h => h.Helper!.Workflow.Length > 0 ? h.Helper.Call : "").OrderBy(g => g.Key.Length > 0))
            foreach (var (helper, i) in group.Select((h, i) => (h, i)))
            {
                var row = new HelperRow(helper, i == 0 && group.Key.Length > 0 ? Phrase.Of($"Workflow: {ChatModel.OneLine(helper.Helper!.Workflow, 200)} ({Numbers.Count(group.Count())})") : "", () => ChatsModel.TimeOf(helper.Last, now), i == 0, i == group.Count() - 1);
                if (uses.TryGetValue(row.Key, out var use)) row.Show(use);
                rows.Add(row);
            }
        var chosen = Selected?.Key;
        Rows = rows;
        Selected = rows.FirstOrDefault(r => r.Key == chosen) ?? rows.FirstOrDefault();
    }

    /// Counts those that are shown, as far as they aren't yet. False when it was closed, or more were asked for meanwhile.
    public async Task<bool> CountAsync()
    {
        var mine = counting = CountAsync(counting);
        return await mine && mine == counting;
    }

    private async Task<bool> CountAsync(Task<bool> before)
    {
        await before;
        var (found, cancel) = (new ConcurrentQueue<(Chat Helper, HelperUse? Use)>(), closed.Token);
        var rows = Rows.Where(r => !uses.ContainsKey(r.Key)).DistinctBy(r => r.Key).ToDictionary(r => r.Key);
        var order = rows.Values.Select(r => r.Chat).ToList();
        if (order.Count == 0) return !cancel.IsCancellationRequested;
        try
        {
            var work = Task.Run(() => backend.CountHelpers(order, (helper, use) => found.Enqueue((helper, use)), cancel), cancel);
            while (true)
            {
                var over = work.IsCompleted;
                var any = false;
                while (found.TryDequeue(out var one))
                {
                    any = true;
                    var key = KeyOf(one.Helper);
                    uses[key] = one.Use;
                    rows[key].Show(one.Use);
                    // More are shown by now, in rows of their own.
                    if (!Rows.Contains(rows[key])) Rows.FirstOrDefault(r => r.Key == key)?.Show(one.Use);
                }
                if (any) { Changed(nameof(Status)); Changed(nameof(Note)); }
                if (over) break;
                // All that came meanwhile at once, or many answers would keep the window busy.
                await Task.WhenAny(work, Task.Delay(100, cancel));
                if (cancel.IsCancellationRequested) return false;
            }
            await work;
            return true;
        }
        catch (OperationCanceledException) { return false; }
    }

    public void Close() => closed.Cancel();
}
