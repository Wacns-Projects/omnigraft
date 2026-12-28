using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>The notification that an account can be used again, with a button that opens it.</summary>
/// <param name="show">Shows the account in the window, for a click beside the button. Null when it isn't in the list any more.</param>
/// <param name="pop">Shows one of Windows: its tag, what is in it, and what is done with the answer. A later one with the same tag takes its place. Null when Windows can't.</param>
/// <param name="onUi">Answers come on a thread of Windows.</param>
internal sealed class BackNotice : IDisposable
{
    private const string OpenIt = "open";
    /// One for each group of models of an account.
    private readonly Dictionary<(AccountLink, string?), (CameBack Back, IPopped Its)> popped = [];
    private readonly MainModel model;
    private readonly Action<AccountRow?> show;
    private readonly Func<string, string, Action<string>, IPopped?> pop;
    private readonly Action<Action> onUi;

    public BackNotice(MainModel model, Action<AccountRow?> show, Func<string, string, Action<string>, IPopped?> pop, Action<Action> onUi)
    {
        (this.model, this.show, this.pop, this.onUi) = (model, show, pop, onUi);
        model.OffersAccount = () => popped.Count > 0;
        model.UsageShown += TakeOld;
        // It has the name as it was.
        model.NamesChanged += TakeAll;
    }

    /// False when it has to be told in another way: there is nothing to open, details are hidden, or Windows can't show it.
    public bool Offer(string title, string text, string sound)
    {
        if (model.AlertBack is not { } back || model.HideDetails || model.OpenableAt(back) is not { } row) return false;
        Take(back);
        var its = pop(TagOf(back), $"""
            <toast><visual><binding template="ToastGeneric"><text>{Toast.Escape(title)}</text><text>{Toast.Escape(text)}</text></binding></visual><actions><action content="{Toast.Escape(row.PanelAction)}" arguments="{OpenIt}"/></actions>{(sound.Length == 0 ? "" : "<audio silent=\"true\"/>")}</toast>
            """, answer => onUi(() => _ = AnswerAsync(back, answer)));
        if (its is null) return false;
        popped[(back.Whose, back.Group)] = (back, its);
        model.NoteOffer();
        if (sound.Length > 0) model.PlaySound(sound);
        return true;
    }

    private async Task AnswerAsync(CameBack back, string answer)
    {
        Take(back);
        var row = model.OpenableAt(back);
        // Not to be used any more, removed, or its app is gone since. The window shows what there is.
        if (row is null || answer != OpenIt) show(model.ListedAt(back.Whose));
        else await model.OpenAsync(row);
    }

    /// Used up again meanwhile, or signed out, so it isn't true any more.
    private void TakeOld()
    {
        foreach (var (back, _) in popped.Values.Where(p => model.OpenableAt(p.Back) is null).ToList()) Take(back);
    }

    private void TakeAll() { foreach (var (back, _) in popped.Values.ToList()) Take(back); }
    private void Take(CameBack back) { if (popped.Remove((back.Whose, back.Group), out var its)) its.Its.Dispose(); }

    /// Tells nothing of the folder. Windows takes 16 characters everywhere.
    private static string TagOf(CameBack back) => "b" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes($"{back.Whose.Key}|{back.Whose.Created:O}|{back.Group}")))[..15];

    public void Dispose()
    {
        model.UsageShown -= TakeOld;
        model.NamesChanged -= TakeAll;
        TakeAll();
    }
}
