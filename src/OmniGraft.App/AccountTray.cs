using System.Windows;
using OmniGraft.Core;
using Forms = System.Windows.Forms;

namespace OmniGraft.App;

/// <summary>An icon by the clock for each extra ChatGPT account that is open. ChatGPT's own icon has a fixed ID,
/// so Windows shows it for one copy only. Claude and Antigravity bring one for every copy.</summary>
internal sealed class AccountTray(MainModel model, Func<Account, string?> picture) : IDisposable
{
    private readonly Dictionary<(string Folder, string Name), Forms.NotifyIcon> icons = [];

    public bool Any => icons.Count > 0;

    internal static IEnumerable<AccountRow> Wanted(IEnumerable<AccountRow> rows) =>
        rows.Where(r => r.IsOpen == true && !r.Account.IsDefault && r.Account.Provider == Provider.ChatGpt);

    public void Update()
    {
        var wanted = Wanted(model.AllRows).ToDictionary(r => (r.Account.DataDir!, r.Name));
        foreach (var gone in icons.Keys.Except(wanted.Keys).ToList())
        {
            Drop(icons[gone]);
            icons.Remove(gone);
        }
        foreach (var (key, row) in wanted)
            if (!icons.ContainsKey(key) && picture(HiddenNames.ForPicture(row.Account)) is { } file) icons[key] = Make(row, file);
    }

    private Forms.NotifyIcon Make(AccountRow row, string file)
    {
        var icon = new Forms.NotifyIcon
        {
            Icon = new System.Drawing.Icon(file, Forms.SystemInformation.SmallIconSize),
            Text = HiddenNames.Hides ? row.Name : $"{Providers.Label(row.Account.Provider)} ({row.Name})", ContextMenuStrip = new Forms.ContextMenuStrip(),
        };
        icon.MouseClick += async (_, e) => { if (e.Button == Forms.MouseButtons.Left) await model.OpenAsync(row); };
        icon.ContextMenuStrip.Items.Add(Phrase.Of($"Show {row.Name}", "the window of an account"), null, async (_, _) => await model.OpenAsync(row));
        icon.ContextMenuStrip.Items.Add(Phrase.Of("Quit…"), null, async (_, _) => { if (Confirm(null, row)) await model.QuitAsync(row); });
        icon.Visible = true;
        return icon;
    }

    internal static bool Confirm(Window? owner, AccountRow row)
    {
        var text = $"{Phrase.Of($"Quit {row.FullName}?")}\n\n{Phrase.Of("It stops completely, along with anything it is still working on. You stay signed in.")}";
        return QuestionBox.Asks(owner, text, image: MessageBoxImage.Question);
    }

    private static void Drop(Forms.NotifyIcon icon)
    {
        icon.Visible = false;
        icon.ContextMenuStrip?.Dispose();
        icon.Icon?.Dispose();
        icon.Dispose();
    }

    public void Dispose()
    {
        foreach (var icon in icons.Values) Drop(icon);
        icons.Clear();
    }
}
