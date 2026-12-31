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
    /// For more accounts than one. Windows Forms numbers icons as they are made, and Windows remembers by number which ones the person keeps in sight.
    /// So they are made only once several are wanted, or the icons of open accounts would get other numbers for everybody, and then all at the start.
    private Forms.NotifyIcon[] more = [];
    private readonly Action<Forms.NotifyIcon> listen;
    private readonly MainModel model;
    private readonly Action show;
    private readonly TrayPanel panel;
    private readonly System.Drawing.Icon logo;
    /// What a click on the notification on screen does. Null for showing OmniGraft.
    private Action? clicked;
    private readonly Dictionary<Forms.NotifyIcon, (TrayIcon? Icon, TrayInk Ink, System.Drawing.Size Size)> drawn = [];

    internal IReadOnlyList<Forms.NotifyIcon> All => [icon, .. more];

    public Tray(MainModel model, Action show, TrayPanel panel, Action quit)
    {
        (this.model, this.show, this.panel) = (model, show, panel);
        using var picture = Application.GetResourceStream(new Uri("pack://application:,,,/OmniGraft;component/Assets/OmniGraft.ico")).Stream;
        logo = new System.Drawing.Icon(picture, Forms.SystemInformation.SmallIconSize);
        icon = new Forms.NotifyIcon
        {
            Icon = logo,
            Text = "OmniGraft", ContextMenuStrip = new Forms.ContextMenuStrip(), Visible = true,
        };
        listen = each =>
        {
            each.MouseClick += (_, e) => { if (e.Button == Forms.MouseButtons.Left) Click(); };
            each.MouseDown += (_, e) => { if (e.Button == Forms.MouseButtons.Left) Press(); };
            // The first click opened the panel, and the second took it away again.
            each.MouseDoubleClick += (_, e) => { if (e.Button == Forms.MouseButtons.Left) show(); };
        };
        listen(icon);
        // Made all the same, as notifications need it and Windows counts the icons.
        icon.Visible = model.ShowsTrayIcon;
        if (model.ShowsTrayIcon) MakeMore();
        model.UsageShown += Update;
        model.PropertyChanged += LookForUpdate;
        model.AgentAlerts.OnScreenChanged += Update;
        model.InFrontChanged += Update;
        icon.BalloonTipClicked += (_, _) => { Follow(); Told(); };
        icon.BalloonTipClosed += (_, _) => Told();
        Pop = PopUp;
        Fill(icon.ContextMenuStrip.Items, model, show, quit);
        // Windows Forms cancels a menu that was empty before this event.
        icon.ContextMenuStrip.Opening += (_, e) => { Fill(icon.ContextMenuStrip.Items, model, show, quit); e.Cancel = false; };
    }

    /// The panel, or the window for somebody who chose that.
    internal void Click() { if (model.ClickOpensWindow) show(); else panel.Toggle(); }
    /// The panel remembers it until the click, which has to be one for the panel.
    internal void Press() { if (!model.ClickOpensWindow) panel.Pressed(); }

    /// Not hidden by us.
    internal bool IsShown => icon.Visible;

    /// Windows has the icon now. It doesn't while Explorer isn't running. Where that can't be told, it counts as there,
    /// because a window that hides as usual surprises nobody.
    public bool IsThere
    {
        get
        {
            if (Own(icon) is not var (window, id)) return true;
            // Changes nothing, and fails without an icon.
            var data = new IconData { Size = Marshal.SizeOf<IconData>(), Window = window, Id = id, Text = "", Title = "", Tip = "" };
            if (Shell_NotifyIcon(1, ref data)) return true;
            // Asked in a second way before anything is done about it.
            var its = new IconName { Size = Marshal.SizeOf<IconName>(), Window = window, Id = id };
            return Shell_NotifyIconGetRect(ref its, out _) >= 0;
        }
    }

    [StructLayout(LayoutKind.Sequential)] private struct IconName { public int Size; public nint Window; public uint Id; public Guid Item; }
    [StructLayout(LayoutKind.Sequential)] private struct IconPlace { public int Left, Top, Right, Bottom; }
    [DllImport("shell32.dll")] private static extern int Shell_NotifyIconGetRect(ref IconName icon, out IconPlace place);

    private void MakeMore()
    {
        if (!model.HasSeveralIcons || more.Length > 0) return;
        more = [.. Enumerable.Range(1, MainModel.MostTrayIcons - 1).Select(_ => new Forms.NotifyIcon { ContextMenuStrip = icon.ContextMenuStrip })];
        foreach (var each in more) listen(each);
    }

    /// Shows the chosen limits, and says them in words when the mouse is on an icon.
    public void Update()
    {
        icon.Visible = model.ShowsTrayIcon || telling is not null;
        if (model.ShowsTrayIcon) MakeMore();
        var wanted = model.TrayIcons;
        hasDot = model.UpdateWaits;
        var front = model.InFront;
        // Said once, although the icon can be about that account too.
        var news = string.Join("\n", new[] { model.UpdateHint, model.InFrontText }.Where(t => t.Length > 0));
        icon.Text = model.HasSeveralIcons && wanted is [{ Row: not null } first, ..] ? Hint(first, model.OnScreen, news) : Hint(front is null ? model.Lowest : model.Lowest.Where(r => r != front), model.OnScreen, wanted is [{ Row: not null } one] && (one.Row != front || model.Settings.TrayLimit.Length > 0) ? one.Words : "", news);
        if (model.Scene is not null) icon.Text = Phrase.Of("OmniGraft demo");
        Draw(icon, wanted.FirstOrDefault());
        for (var i = 0; i < more.Length; i++)
        {
            if (!model.ShowsTrayIcon || wanted.ElementAtOrDefault(i + 1) is not { } its) { more[i].Visible = false; continue; }
            more[i].Text = Hint(its);
            Draw(more[i], its);
            more[i].Visible = true;
        }
    }

    private void Draw(Forms.NotifyIcon icon, TrayIcon? wanted)
    {
        // Only what can be seen, so that it isn't drawn again for a new text.
        var key = (wanted is null or { IsLogo: true, HasDot: false } ? null : wanted with { Words = "", Row = null }, TrayInk.Now, Forms.SystemInformation.SmallIconSize);
        if (drawn.TryGetValue(icon, out var last) && last == key) return;
        var old = icon.Icon;
        icon.Icon = key.Item1 is not { } its ? logo : its.IsLogo ? TrayPicture.WithDot(logo, key.Now) : TrayPicture.Draw(its, key.Now, key.SmallIconSize);
        if (old != logo) old?.Dispose();
        drawn[icon] = key;
    }

    /// For an icon that stands for one account: what it shows, and every limit of that account.
    internal static string Hint(TrayIcon its, string onScreen = "", string update = "") =>
        Fit((update.Length > 0 ? update + "\n" : "") + (onScreen.Length > 0 ? ChatModel.OneLine(HiddenNames.Own(onScreen), 60) + "\n" + its.Words : its.Words), its.Shown is null || its.Row!.Newest.Stopped is not null || its.Row.Chosen.Count < 2 ? [] : its.Row.Chosen.Select(l => $"{Wording.LimitName(l.Label)}: {(its.Row.ShowsUsed ? Wording.Used(l.Limit.Remaining) : Wording.Left(l.Limit.Remaining))}"));

    private static string Fit(string text, IEnumerable<string> lines)
    {
        if (text.Length > 127) return text[..126] + "…";
        foreach (var line in lines)
        {
            if (text.Length + line.Length + 1 > 127) break;
            text += "\n" + line;
        }
        return text;
    }

    /// Windows allows 127 characters.
    internal static string Hint(IEnumerable<AccountRow> lowest, string onScreen = "", string shown = "", string update = "") =>
        Fit(onScreen.Length > 0 ? ChatModel.OneLine(HiddenNames.Own(onScreen), 60) + (update.Length > 0 ? "\n" + update : "") : update.Length > 0 ? update : "OmniGraft",
            lowest.Select(r => r.TrayTextWithApp).Where(l => !shown.StartsWith(l, StringComparison.OrdinalIgnoreCase)).Prepend(shown).Where(l => l.Length > 0));

    public void Tell(string title, string text, string? undetailed = null, Func<string>? words = null) => Tell(title, text, "", null, undetailed, words);

    /// The sound is as in Settings.AgentSound, and left out while it should be quiet.
    /// Undetailed is what it says while details are hidden. A click then shows in the window what was left out, whether or not there is a list of past ones.
    /// Words writes the text anew, for when names were hidden or shown until then.
    public void Tell(string title, string text, string sound, Action? click, string? undetailed = null, Func<string>? words = null)
    {
        var shown = Shown(model, title, text, undetailed);
        clicked = click;
        if (shown.Text != text)
        {
            model.Withhold(title, text, words);
            clicked = () => { (click ?? show)(); model.SayWithheld(); };
        }
        ComeToTell();
        // It comes up beside those of the real one.
        Pop(model.Scene is null ? shown.Title : Phrase.Of($"Demo: {shown.Title}"), shown.Text, model.Heard(sound));
    }

    /// Set while a hidden icon is there for a notification, which Windows shows only for an icon.
    private CancellationTokenSource? telling;
    /// Replaced by tests.
    internal Func<TimeSpan, CancellationToken, Task> Wait { get; init; } = Task.Delay;

    private void ComeToTell()
    {
        telling?.Cancel();
        telling = null;
        if (model.ShowsTrayIcon) return;
        telling = new();
        icon.Visible = true;
        _ = LeaveLaterAsync(telling.Token);
    }

    /// Windows says when a notification is closed, but not always.
    private async Task LeaveLaterAsync(CancellationToken stop)
    {
        try { await Wait(TimeSpan.FromSeconds((SystemParametersInfo(0x2016, 0, out var shows, 0) ? Math.Clamp(shows, 5, 300) : 5) + 10), stop); } // SPI_GETMESSAGEDURATION
        catch (OperationCanceledException) { return; }
        if (!stop.IsCancellationRequested) Told();
    }

    [DllImport("user32.dll")] private static extern bool SystemParametersInfo(int what, int number, out int value, int how);

    /// The notification is over.
    internal void Told()
    {
        if (telling is null) return;
        telling.Cancel();
        telling = null;
        icon.Visible = model.ShowsTrayIcon;
    }

    /// A click on the notification.
    internal void Follow() => (clicked ?? show)();

    /// Shows it, with this sound. Replaced by tests, which may show and play nothing.
    internal Action<string, string, string> Pop { get; set; }
    private void PopUp(string title, string text, string sound)
    {
        // Without a way to be quiet, the usual sound is better than no notification.
        if (sound.Length == 0 || !Quietly(icon, title, text)) { icon.ShowBalloonTip(10_000, title, text, Forms.ToolTipIcon.None); return; }
        _ = Sounds.Windows.Play(sound);
    }

    internal static (string Title, string Text) Shown(MainModel model, string title, string text, string? undetailed) => model.HideDetails ? (Undetailed.Title, undetailed ?? Undetailed.Any) : (title, text);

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
        // A line stands on either side of the accounts, also while they are hidden, and never at an end or beside another.
        void Line() { if (items.Count > 0 && items[^1] is not Forms.ToolStripSeparator) items.Add(new Forms.ToolStripSeparator()); }
        foreach (var item in TrayMenu.Order(model.Settings))
        {
            // Locked, it only leads to where one unlocks.
            var has = TrayMenu.Has(model.Settings, item) && !(model.Lock.IsLocked && item is TrayItem.Accounts or TrayItem.Names or TrayItem.Refresh);
            var label = TrayMenu.Label(item);
            switch (item)
            {
                case TrayItem.Open: items.Add(label, null, (_, _) => show()); break;
                case TrayItem.Mini:
                    if (has) items.Add(new Forms.ToolStripMenuItem(label, null, (_, _) => model.ShowMini = !model.ShowMini) { Checked = model.ShowMini });
                    if (model.TrayHasRings) items.Add(Phrase.Of("Go to the rings"), null, (_, _) => model.GoToRings?.Invoke());
                    break;
                // Here too, as it is wanted just before a screen is shared, whatever window is open.
                case TrayItem.Names when has: items.Add(new Forms.ToolStripMenuItem(label, null, (_, _) => model.HideNames = !model.HideNames) { Checked = model.HideNames }); break;
                // The bar can only be clicked, so what it offers is here for the keyboard too.
                case TrayItem.Dictation:
                    if (model.Dictation.CanCancel) items.Add(Phrase.Of("Cancel dictation"), null, (_, _) => model.Dictation.Cancel());
                    if (model.Dictation.HasWords) items.Add(Phrase.Of("Copy dictated words"), null, (_, _) => model.Dictation.CopyWords());
                    break;
                case TrayItem.Accounts:
                    Line();
                    // Also while the accounts are hidden, as it was chosen by itself.
                    if (!model.Lock.IsLocked && model.InFrontText is { Length: > 0 } front) items.Add(new Forms.ToolStripMenuItem(front) { Enabled = false });
                    if (model.LoadError.Length > 0) items.Add(new Forms.ToolStripMenuItem(Phrase.Of("The account list can’t be read")) { Enabled = false });
                    if (has) AddAccounts(items, model);
                    Line();
                    break;
                case TrayItem.Refresh when has: items.Add(label, null, async (_, _) => await model.RefreshAsync(asked: true)); break;
                case TrayItem.StartWithWindows when has:
                    items.Add(new Forms.ToolStripMenuItem(label, null, (_, _) => model.StartsWithWindows = !model.StartsWithWindows) { Checked = model.StartsWithWindows });
                    break;
                case TrayItem.Updates:
                    if (model.UpdateIsReady) items.Add(Phrase.Of("Restart to update"), null, async (_, _) => { show(); await model.UpdateAsync(); });
                    else if (has) items.Add(label, null, async (_, _) => { show(); await model.CheckForUpdateAsync(asked: true); });
                    break;
                case TrayItem.Quit: items.Add(label, null, (_, _) => quit()); break;
            }
        }
        if (items[^1] is not Forms.ToolStripSeparator last) return;
        items.Remove(last);
        last.Dispose();
    }

    private static void AddAccounts(Forms.ToolStripItemCollection items, MainModel model)
    {
        foreach (var group in model.Groups.Where(g => g.HasRows))
        {
            items.Add(new Forms.ToolStripMenuItem(group.LabelAndState) { Enabled = false });
            foreach (var row in group.Rows)
                items.Add(new Forms.ToolStripMenuItem("    " + row.TrayText, null, async (_, _) => await model.OpenAsync(row))
                {
                    Enabled = group.Installed && row.CanOpen, AccessibleName = $"{(row.CanOpen ? Phrase.Of($"Open {row.FullName}") : row.FullName)}{Phrase.Comma}{row.TrayText}",
                });
        }
    }

    /// Whether the dot is there now.
    private bool hasDot;
    private void LookForUpdate(object? sender, System.ComponentModel.PropertyChangedEventArgs e) { if (hasDot != model.UpdateWaits || e.PropertyName == nameof(MainModel.UpdateHint)) Update(); }

    /// Open, so that a restart would take it from under the mouse.
    public bool IsMenuOpen => icon.ContextMenuStrip!.Visible;

    public void Dispose()
    {
        model.PropertyChanged -= LookForUpdate;
        model.UsageShown -= Update;
        model.InFrontChanged -= Update;
        telling?.Cancel();
        icon.ContextMenuStrip?.Dispose();
        foreach (var each in more.Prepend(icon))
        {
            each.Visible = false;
            if (each.Icon != logo) each.Icon?.Dispose();
            each.Dispose();
        }
        logo.Dispose();
    }
}
