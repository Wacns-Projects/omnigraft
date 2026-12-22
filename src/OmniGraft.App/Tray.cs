using System.Windows;
using OmniGraft.Core;
using Forms = System.Windows.Forms;

namespace OmniGraft.App;

/// <summary>The icon by the clock, its menu and its notifications.</summary>
internal sealed class Tray : IDisposable
{
    private readonly Forms.NotifyIcon icon;

    public Tray(MainModel model, Action show, Action quit)
    {
        using var picture = Application.GetResourceStream(new Uri("pack://application:,,,/Assets/OmniGraft.ico")).Stream;
        icon = new Forms.NotifyIcon
        {
            Icon = new System.Drawing.Icon(picture, Forms.SystemInformation.SmallIconSize),
            Text = "OmniGraft", ContextMenuStrip = new Forms.ContextMenuStrip(), Visible = true,
        };
        icon.MouseClick += (_, e) => { if (e.Button == Forms.MouseButtons.Left) show(); };
        icon.BalloonTipClicked += (_, _) => show();
        Fill(icon.ContextMenuStrip.Items, model, show, quit);
        // Windows Forms cancels a menu that was empty before this event.
        icon.ContextMenuStrip.Opening += (_, e) => { Fill(icon.ContextMenuStrip.Items, model, show, quit); e.Cancel = false; };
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
                    Enabled = group.Installed, AccessibleName = $"Open {row.FullName}, {row.TrayText}",
                });
        }
        items.Add(new Forms.ToolStripSeparator());
        items.Add("Refresh", null, async (_, _) => await model.RefreshAsync(asked: true));
        items.Add(new Forms.ToolStripMenuItem("Start with Windows", null, (_, _) => model.StartsWithWindows = !model.StartsWithWindows)
        {
            Checked = model.StartsWithWindows,
        });
        items.Add("Check for updates", null, async (_, _) => { show(); await model.CheckForUpdateAsync(asked: true); });
        items.Add("Quit", null, (_, _) => quit());
    }

    public void Dispose()
    {
        icon.Visible = false;
        icon.ContextMenuStrip?.Dispose();
        icon.Dispose();
    }
}
