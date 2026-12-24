using System.Reflection;
using System.Runtime.InteropServices;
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
    /// What a click on the notification on screen does. Null for showing OmniGraft.
    private Action? clicked;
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
        model.AgentAlerts.OnScreenChanged += Update;
        icon.BalloonTipClicked += (_, _) => { if (clicked is { } its) its(); else show(); };
        Fill(icon.ContextMenuStrip.Items, model, show, quit);
        // Windows Forms cancels a menu that was empty before this event.
        icon.ContextMenuStrip.Opening += (_, e) => { Fill(icon.ContextMenuStrip.Items, model, show, quit); e.Cancel = false; };
    }

    /// Shows the chosen percentage, and the lowest limits when the mouse is on the icon.
    public void Update()
    {
        icon.Text = Hint(model.Lowest, model.OnScreen);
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
    internal static string Hint(IEnumerable<AccountRow> lowest, string onScreen = "")
    {
        var text = onScreen.Length > 0 ? ChatModel.OneLine(onScreen, 60) : "OmniGraft";
        foreach (var row in lowest)
        {
            var line = $"\n{Providers.Label(row.Account.Provider)} {row.TrayText}";
            if (text.Length + line.Length > 127) break;
            text += line;
        }
        return text;
    }

    public void Tell(string title, string text) => Tell(title, text, "", null);

    /// The sound is as in Settings.AgentSound, and left out while it should be quiet.
    public void Tell(string title, string text, string sound, Action? click)
    {
        clicked = click;
        sound = model.Heard(sound);
        // Without a way to be quiet, the usual sound is better than no notification.
        if (sound.Length == 0 || !Quietly(icon, title, text)) { icon.ShowBalloonTip(10_000, title, text, Forms.ToolTipIcon.None); return; }
        Play(sound);
    }

    /// The sound is as in Settings.AgentSound. It plays on another thread. A file that is gone, or isn't a sound, is left out.
    public static void Play(string sound)
    {
        if (sound == Settings.Silent) return;
        if (sound.Length == 0) { System.Media.SystemSounds.Asterisk.Play(); return; }
        _ = Task.Run(() => { try { using var player = new System.Media.SoundPlayer(sound); player.PlaySync(); } catch (Exception) { } });
    }

    /// Windows Forms can't show one without a sound, so Windows is asked directly, for the same icon.
    internal static bool Quietly(Forms.NotifyIcon icon, string title, string text)
    {
        if (Own(icon) is not var (window, id)) return false;
        var data = new IconData { Size = Marshal.SizeOf<IconData>(), Window = window, Id = id, Flags = 0x10, Text = Cut(text, 255), Title = Cut(title, 63), InfoFlags = 0x10, Tip = "" }; // NIF_INFO, NIIF_NOSOUND
        return Shell_NotifyIcon(1, ref data); // NIM_MODIFY
        static string Cut(string text, int most) => text.Length <= most ? text : text[..(most - 1)] + "…";
    }

    /// The window and number Windows knows the icon by, which Windows Forms keeps for itself.
    internal static (nint Window, uint Id)? Own(Forms.NotifyIcon icon)
    {
        object? Field(string name) => typeof(Forms.NotifyIcon).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(icon);
        return Field("_window") is Forms.NativeWindow { Handle: not 0 } window && Field("_id") is uint id ? (window.Handle, id) : null;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct IconData
    {
        public int Size;
        public nint Window;
        public uint Id, Flags, Message;
        public nint Icon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Tip;
        public uint State, StateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Text;
        public uint Timeout;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string Title;
        public uint InfoFlags;
        public Guid Item;
        public nint BalloonIcon;
    }
    [DllImport("shell32.dll", EntryPoint = "Shell_NotifyIconW", CharSet = CharSet.Unicode)] private static extern bool Shell_NotifyIcon(uint what, ref IconData data);

    internal static void Fill(Forms.ToolStripItemCollection items, MainModel model, Action show, Action quit)
    {
        foreach (var old in items.Cast<Forms.ToolStripItem>().ToList()) old.Dispose();
        items.Clear();
        items.Add("Show OmniGraft", null, (_, _) => show());
        items.Add(new Forms.ToolStripMenuItem("Mini window", null, (_, _) => model.ShowMini = !model.ShowMini) { Checked = model.ShowMini });
        // The bar can only be clicked, so what it offers is here for the keyboard too.
        if (model.Dictation.CanCancel) items.Add("Cancel dictation", null, (_, _) => model.Dictation.Cancel());
        if (model.Dictation.HasWords) items.Add("Copy dictated words", null, (_, _) => model.Dictation.CopyWords());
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
