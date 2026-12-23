using System.Windows;
using OmniGraft.Core;
using Forms = System.Windows.Forms;

namespace OmniGraft.App;

/// <summary>The icon by the clock, its menu and its notifications.</summary>
internal sealed class Tray : IDisposable
{
    private readonly Forms.NotifyIcon icon;
    private readonly MainModel model;
    private readonly System.Drawing.Icon logo;
    private (string Text, int Colour, System.Drawing.Size Size)? drawn;

    public Tray(MainModel model, Action show, TrayPanel panel, Action quit)
    {
        this.model = model;
        using var picture = Application.GetResourceStream(new Uri("pack://application:,,,/Assets/OmniGraft.ico")).Stream;
        logo = new System.Drawing.Icon(picture, Forms.SystemInformation.SmallIconSize);
        icon = new Forms.NotifyIcon
        {
            Icon = logo,
            Text = "OmniGraft", ContextMenuStrip = new Forms.ContextMenuStrip(), Visible = true,
        };
        icon.MouseClick += (_, e) => { if (e.Button == Forms.MouseButtons.Left) panel.Toggle(); };
        icon.MouseDown += (_, e) => { if (e.Button == Forms.MouseButtons.Left) panel.Pressed(); };
        // The first click opened the panel, and the second took it away again.
        icon.MouseDoubleClick += (_, e) => { if (e.Button == Forms.MouseButtons.Left) show(); };
        model.UsageShown += Update;
        icon.BalloonTipClicked += (_, _) => show();
        Fill(icon.ContextMenuStrip.Items, model, show, quit);
        // Windows Forms cancels a menu that was empty before this event.
        icon.ContextMenuStrip.Opening += (_, e) => { Fill(icon.ContextMenuStrip.Items, model, show, quit); e.Cancel = false; };
    }

    /// Shows the chosen percentage, and the lowest limits when the mouse is on the icon.
    public void Update()
    {
        icon.Text = Hint(model.Lowest);
        (string, int, System.Drawing.Size)? wanted = null;
        if (model.TrayLeft is { } left)
            // Rounded the same way as in the window.
            wanted = ($"{(model.ShowUsed ? 100 - Math.Floor(left) : Math.Floor(left)):0}", TrayPicture.Colour(left < model.RedBelow).ToArgb(),
                Forms.SystemInformation.SmallIconSize);
        if (wanted == drawn) return;
        var old = icon.Icon;
        icon.Icon = wanted is var (text, colour, size) ? TrayPicture.Draw(text, System.Drawing.Color.FromArgb(colour), size) : logo;
        if (old != logo) old?.Dispose();
        drawn = wanted;
    }

    /// Windows allows 127 characters.
    internal static string Hint(IEnumerable<AccountRow> lowest)
    {
        var text = "OmniGraft";
        foreach (var row in lowest)
        {
            var line = $"\n{Providers.Label(row.Account.Provider)} {row.TrayText}";
            if (text.Length + line.Length > 127) break;
            text += line;
        }
        return text;
    }

    public void Tell(string title, string text) => icon.ShowBalloonTip(10_000, title, text, Forms.ToolTipIcon.None);

    internal static void Fill(Forms.ToolStripItemCollection items, MainModel model, Action show, Action quit)
    {
        foreach (var old in items.Cast<Forms.ToolStripItem>().ToList()) old.Dispose();
        items.Clear();
        items.Add("Show OmniGraft", null, (_, _) => show());
        items.Add(new Forms.ToolStripSeparator());
        if (model.LoadError.Length > 0) items.Add(new Forms.ToolStripMenuItem("The account list can’t be read") { Enabled = false });
        foreach (var group in model.Groups.Where(g => g.HasRows))
        {
            items.Add(new Forms.ToolStripMenuItem(group.Installed ? group.Label : $"{group.Label} (not installed)") { Enabled = false });
            foreach (var row in group.Rows)
                items.Add(new Forms.ToolStripMenuItem("    " + row.TrayText, null, async (_, _) => await model.OpenAsync(row))
                {
                    Enabled = group.Installed && row.CanOpen, AccessibleName = $"{(row.CanOpen ? "Open " : "")}{row.FullName}, {row.TrayText}",
                });
        }
        items.Add(new Forms.ToolStripSeparator());
        items.Add("Refresh", null, async (_, _) => await model.RefreshAsync(asked: true));
        items.Add(new Forms.ToolStripMenuItem("Start with Windows", null, (_, _) => model.StartsWithWindows = !model.StartsWithWindows)
        {
            Checked = model.StartsWithWindows,
        });
        if (model.UpdateIsReady)
            items.Add("Restart to update", null, async (_, _) => { show(); await model.UpdateAsync(); });
        else items.Add("Check for updates", null, async (_, _) => { show(); await model.CheckForUpdateAsync(asked: true); });
        items.Add("Quit", null, (_, _) => quit());
    }

    public void Dispose()
    {
        model.UsageShown -= Update;
        icon.Visible = false;
        icon.ContextMenuStrip?.Dispose();
        if (icon.Icon != logo) icon.Icon?.Dispose();
        icon.Dispose();
        logo.Dispose();
    }
}
