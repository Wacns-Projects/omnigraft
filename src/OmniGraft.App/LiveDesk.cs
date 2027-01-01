using System.Collections.ObjectModel;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>A conversation that was open here, as the settings keep it. What was said in it is in the folder of its account alone.</summary>
internal sealed record OpenTalk(AccountLink Account, string Id, string Folder, LiveMode Mode = LiveMode.Ask, bool TrustsFolder = false)
{
    /// One of the person's own agents, whose role counts here too.
    public Guid? Agent { get; init; }
    public string Model { get; init; } = "";
    public string Thinking { get; init; } = "";
}

/// <summary>The conversations that are held here, each in a tab, with up to two side by side. It goes on while its window is closed for an update of names, and ends with the window.</summary>
internal sealed class LiveDesk(IBackend backend, Func<IEnumerable<AccountRow>> accounts, Func<DateTimeOffset> now, CancellationToken quitting, Settings settings, Action save) : Observable
{
    internal const int MostTabs = 12;
    /// Of the last time, and not back yet or not to be read now. They stay in the settings.
    private List<OpenTalk> missing = [];
    private (int Window, Task Task)? restoring;
    /// Goes up when the window closes, so that what still comes back belongs to none.
    private int windows;

    public ObservableCollection<LiveModel> Tabs { get; } = [];
    public LiveModel? Left { get; private set; }
    public LiveModel? Right { get; private set; }
    public bool IsSplit => Right is not null;
    public bool CanSplit => Tabs.Count > 1;
    public bool CanAdd => Tabs.Count < MostTabs;
    /// The one that the tabs and the keys go by.
    public LiveModel? Active { get; private set; }
    public bool IsAtWork => Tabs.Any(t => t.IsAtWork);
    public bool HasSaved => settings.OpenTalks.Count > 0;
    public Func<string, bool> Confirm { get; set; } = _ => true;
    public event Action<LiveModel>? Calls;

    private LiveModel Make() => Known(new LiveModel(backend, accounts, now, quitting));
    private LiveModel Known(LiveModel its)
    {
        its.Confirm = text => Confirm(text);
        // One that was closed can still tell of its last message.
        its.Moved += () => { if (Tabs.Contains(its)) Save(); };
        its.Calls += tab => Calls?.Invoke(tab);
        return its;
    }

    private LiveModel Add(LiveModel its) { Tabs.Add(its); Show(its); return its; }
    public LiveModel? New(string folder = "", Account? account = null)
    {
        if (Tabs.FirstOrDefault(t => t.IsNew && !t.IsOpening) is { } blank)
        {
            blank.TakeOffRole();
            if (folder.Length > 0) blank.Folder = folder;
            if (account is not null && blank.Accounts.FirstOrDefault(r => r.Account == account) is { } home) blank.Account = home;
            Show(blank);
            return blank;
        }
        if (!CanAdd) return null;
        var its = Make();
        its.Folder = folder.Length > 0 ? folder : Active?.Folder ?? "";
        if (its.Accounts.FirstOrDefault(r => r.Account == (account ?? Active?.Account?.Account)) is { } row) its.Account = row;
        return Add(its);
    }

    /// The same conversation isn't opened twice, as the two would write over each other.
    public async Task<LiveModel?> TakeUpAsync(Chat chat)
    {
        if (Holding(chat) is { } open) { Show(open); return open; }
        if (!CanAdd) return null;
        var its = Add(Make());
        await its.TakeUpAsync(chat);
        Save();
        return its;
    }

    private LiveModel? Holding(Chat chat) => Tabs.FirstOrDefault(t => t.Session == chat.Id && t.Account?.Account.Provider == chat.Home.Provider);

    /// What an own agent is told at each start. Null when it is gone.
    public Func<Guid, Task<string?>> RoleOf { get; init; } = _ => Task.FromResult<string?>(null);

    public async Task<LiveModel?> NewAsync(OwnAgent agent, AccountRow home)
    {
        var role = await RoleOf(agent.Id);
        if (New(agent.Folder, home.Account) is not { } its) return null;
        (its.Account, its.Folder, its.Agent, its.AgentName, its.Instructions) = (home, agent.Folder, agent.Id, agent.Name, role ?? "");
        its.Mode = agent.MayChange ? LiveMode.Edits : LiveMode.ReadOnly;
        if (agent.Model.Length > 0) its.Model = agent.Model;
        if (agent.Thinking.Length > 0) its.Thinking = agent.Thinking;
        return its;
    }

    public void Branch(LiveModel from) { if (from.CanBranch && CanAdd) Add(Known(from.Branch())); }

    /// In the place that is used now, or where it is already.
    public void Show(LiveModel its)
    {
        if (!Tabs.Contains(its)) return;
        if (its != Left && its != Right) { if (IsSplit && Active == Right) Right = its; else Left = its; }
        Active = its;
        Told();
    }

    public void Split(LiveModel? beside = null)
    {
        beside ??= Tabs.LastOrDefault(t => t != Left);
        if (beside is null || !Tabs.Contains(beside)) return;
        if (beside == Left) Left = Tabs.First(t => t != beside);
        (Right, Active) = (beside, beside);
        Told();
    }
    public void Join() { (Left, Right) = (Active ?? Left, null); Active = Left; Told(); }

    public async Task CloseAsync(LiveModel its)
    {
        var at = Tabs.IndexOf(its);
        if (at < 0) return;
        Tabs.Remove(its);
        if (its == Right) Right = null;
        if (its == Left) { Left = Right ?? (Tabs.Count == 0 ? null : Tabs[Math.Min(at, Tabs.Count - 1)]); Right = null; }
        if (its == Active || Active is null) Active = Left;
        Told();
        Save();
        await its.CloseAsync();
    }

    /// The window was closed. What was open comes back with it.
    public async Task EndAsync()
    {
        Save();
        windows++;
        var all = Tabs.ToList();
        Tabs.Clear();
        missing = [];
        (Left, Right, Active) = (null, null, null);
        await Task.WhenAll(all.Select(t => t.CloseAsync()));
    }

    /// What was open the last time. No command starts for it before the first new message.
    public Task RestoreAsync()
    {
        if (restoring is not { } its || its.Window != windows || its.Task.IsCompleted) restoring = its = (windows, BringBackAsync(windows));
        return its.Task;
    }

    private async Task BringBackAsync(int window)
    {
        if (Tabs.Count > 0) return;
        missing = settings.OpenTalks.ToList();
        foreach (var saved in missing.Take(MostTabs).ToList())
        {
            if (accounts().FirstOrDefault(r => MainModel.LinkTo(r) == saved.Account) is not { } row) { missing.Remove(saved); continue; }
            Chat? chat;
            bool isAll;
            string role;
            try
            {
                var read = await Task.Run(() => backend.LoadChats(row.Account, quitting), quitting);
                (chat, isAll) = (read.Chats.FirstOrDefault(c => c.Id == saved.Id), read.Unreadable == 0);
                role = saved.Agent is { } agent ? await RoleOf(agent) ?? "" : "";
            }
            catch (OperationCanceledException) { return; }
            // Perhaps the next time.
            catch (Exception e) when (e is not OutOfMemoryException) { if (window != windows) return; continue; }
            // The person didn't wait for it: the window is gone, or the same conversation is open already.
            if (window != windows) return;
            if (chat is null && !isAll) continue;
            if (chat is null || Holding(chat) is not null) { missing.Remove(saved); continue; }
            if (!CanAdd) break;
            var its = Make();
            (its.Agent, its.Instructions) = (saved.Agent, role);
            if (saved.Model is { Length: > 0 } model) its.Model = model;
            if (saved.Thinking is { Length: > 0 } thinking) its.Thinking = thinking;
            Tabs.Add(its);
            var reading = its.TakeUpAsync(chat with { Folder = saved.Folder }, mode: saved.Mode, trusts: saved.TrustsFolder);
            missing.Remove(saved);
            await reading;
            if (window != windows) return;
        }
        if (Tabs.Count > 0 && Active is null) Show(Tabs[0]);
        Save();
    }

    private void Save()
    {
        var next = Tabs.Select(t => t.Saved).OfType<OpenTalk>().Concat(missing).DistinctBy(t => (t.Account, t.Id)).ToList();
        if (next.SequenceEqual(settings.OpenTalks)) return;
        settings.OpenTalks = next;
        save();
    }

    private void Told() { foreach (var name in new[] { nameof(Left), nameof(Right), nameof(IsSplit), nameof(CanSplit), nameof(CanAdd), nameof(Active) }) Changed(name); }
    public void NamesChanged() { foreach (var tab in Tabs) tab.NamesChanged(); }
}
