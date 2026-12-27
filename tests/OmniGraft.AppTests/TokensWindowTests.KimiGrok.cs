using System.IO;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

/// Two apps that OmniGraft knows only as a command in a terminal: nothing about them may promise more.
public sealed partial class TokensWindowTests
{
    private static readonly Provider[] Newer = [Provider.Kimi, Provider.Grok];

    private static async Task<(FakeBackend Backend, MainModel Model)> KimiAndGrok()
    {
        var backend = new FakeBackend { KimiGrok = true, HasChatGpt = true, NewerOnes = { (Provider.Kimi, "moon"), (Provider.Grok, "side") } };
        return (backend, await GuideOf(backend));
    }

    private static async Task Comes(Func<bool> done) { for (var i = 0; !done(); i++) { Assert.True(i < 1000); await Task.Delay(10); } }

    private static AccountRow RowOf(MainModel model, Provider app, string name) => model.AllRows.Single(r => r.Account.Provider == app && r.Name == name);

    [Fact]
    public async Task Kimi_and_Grok_are_nowhere_on_a_PC_without_them()
    {
        var model = await GuideOf(new FakeBackend { HasChatGpt = true });
        // Antigravity is missing too, and is still named, as before.
        Assert.Equal(["Claude", "ChatGPT", "Antigravity"], model.Groups.Where(g => g.ShowsGroup).Select(g => g.Label));
        Assert.DoesNotContain(model.AllRows, r => Newer.Contains(r.Provider));
        var said = string.Join(" ", model.GuideSteps().Select(s => $"{s.Name} {s.Note}"));
        Assert.Contains("without Antigravity.", said);
        Assert.DoesNotContain("Kimi", said);
        Assert.DoesNotContain("Grok", said);
        Assert.DoesNotContain(model.PanelGroups, g => Newer.Any(p => g.Label == Providers.Label(p)));
    }

    [Fact]
    public async Task Kimi_and_Grok_come_by_themselves_and_only_Grok_is_asked_for_limits()
    {
        var (backend, model) = await KimiAndGrok();
        await model.RefreshAsync(asked: true);
        foreach (var app in Newer)
        {
            var group = model.Groups.Single(g => g.Provider == app);
            Assert.True(group.ShowsGroup && group.Installed);
            Assert.Equal("", group.Missing);
            foreach (var row in group.Rows)
            {
                await model.RefreshOneAsync(row);
                Assert.Equal(app == Provider.Grok, row.ChecksUsage);
                // Signing in comes first, where that is known to be missing.
                if (app == Provider.Kimi) Assert.Equal(row.SignIn?.SignedIn != false ? $"OmniGraft can’t read the limits of {Providers.Label(app)} yet." : row.IsExtra ? "Choose “Sign in” in the menu of this account to use it."
                    : $"Open {Providers.Label(app)} here to sign in.", row.UsageNote);
                Assert.False(row.UsageFailed);
                Assert.Equal(app == Provider.Grok && row.SignIn?.SignedIn == true, row.HasLimits);
                // Nobody can tell whether a terminal is still open.
                Assert.Equal("", row.State);
                Assert.Equal(("Open", false, false), (row.Action, row.CanClose, row.CanQuit));
                if (app == Provider.Kimi) Assert.Null(row.Usable);
            }
        }
        // “side” and “work” are signed in, and “moon” isn’t.
        Assert.Equal(("Signed in", "Not signed in"), (RowOf(model, Provider.Grok, "side").Identity, RowOf(model, Provider.Kimi, "moon").Identity));
        Assert.Contains("side", backend.Reads);
        Assert.DoesNotContain("moon", backend.Reads);
    }

    [Fact]
    public void Kimi_and_Grok_offer_only_what_works_for_them() => OnWindowThread(async () =>
    {
        var (backend, model) = await KimiAndGrok();
        var window = new MainWindow(model) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false };
        string[] Of(AccountRow row) => [.. window.Accounts.Actions.Where(a => a.Fits(row)).Select(a => a.Label(row).Replace("_", ""))];
        foreach (var row in new[] { RowOf(model, Provider.Kimi, "moon"), RowOf(model, Provider.Grok, "side") })
        {
            var its = Of(row);
            Assert.Contains(its, a => a.StartsWith("Sign in"));
            foreach (var name in new[] { "Open terminal in another folder…", "Show folder", "Terminal options…", "Rename…", "Remove…", "Colour, tags and note…", "Create desktop shortcut" }) Assert.Contains(name, its);
            // The large button does that already.
            Assert.Equal(row.Provider == Provider.Grok, its.Contains("Refresh usage"));
            foreach (var name in new[] { "Open terminal as this account", "Status line in the terminal…", "Restart…", "Close…", "Quit…" }) Assert.DoesNotContain(name, its);
            Assert.DoesNotContain(its, a => a.EndsWith(" as this account"));
        }
        // Claude has all of them still.
        Assert.Contains("Refresh usage", Of(RowOf(model, Provider.Claude, "work")));
        Assert.Contains("Status line in the terminal…", Of(RowOf(model, Provider.Claude, "work")));
        window.Close();
    });

    [Fact]
    public async Task Kimi_and_Grok_are_signed_in_by_their_own_command_in_a_terminal()
    {
        var (backend, model) = await KimiAndGrok();
        foreach (var (app, name) in backend.NewerOnes.ToList())
        {
            var signIn = new BrowserSignIn(model, RowOf(model, app, name), _ => { });
            Assert.True(signIn.InTerminal);
            Assert.Equal($"Sign in to {Providers.Label(app)} as “{name}”", signIn.Title);
            Assert.DoesNotContain("Claude", signIn.Intro);
            Assert.Contains("isn’t copied", signIn.Intro);
            await signIn.OpenAsync();
            Assert.DoesNotContain("usage", signIn.Status, StringComparison.OrdinalIgnoreCase);
        }
        Assert.Equal(["moon global", "side"], backend.CommandSignIns);
    }

    /// Without a word, Kimi would guess in a new folder at which of its two sites the account is.
    [Fact]
    public async Task Kimi_and_Grok_sign_in_at_the_site_of_the_account()
    {
        var (backend, model) = await KimiAndGrok();
        backend.KimiRegion = "mainland-cn";
        var signIn = new BrowserSignIn(model, RowOf(model, Provider.Kimi, "moon"), _ => { });
        Assert.Contains("at kimi.com.", signIn.Intro);
        Assert.Equal((true, "_Use kimi.ai instead"), (signIn.HasSwitch, signIn.SwitchAction));
        await signIn.SwitchAsync();
        Assert.Contains("at kimi.ai.", signIn.Intro);
        await signIn.OpenAsync();
        Assert.Equal(["moon global"], backend.CommandSignIns);
        Assert.False(new BrowserSignIn(model, RowOf(model, Provider.Grok, "side"), _ => { }).HasSwitch);
    }

    [Fact]
    public void Kimi_and_Grok_accounts_are_added_and_then_signed_in() => OnWindowThread(async () =>
    {
        var (backend, model) = await KimiAndGrok();
        var window = new MainWindow(model) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual };
        window.Show();
        var dialog = NameDialog.Add(window, model);
        var (choice, accept, hint) = ((ComboBox)dialog.FindName("AppChoice"), (Button)dialog.FindName("Accept"), (TextBlock)dialog.FindName("Hint"));
        choice.SelectedItem = choice.Items.Cast<ComboBoxItem>().Single(i => Equals(i.Content, "Kimi"));
        Assert.Equal("Add and sign in", accept.Content);
        Assert.Contains("terminal", hint.Text);
        Assert.Contains("isn’t copied", hint.Text);
        dialog.Show();
        ((TextBox)dialog.FindName("NameBox")).Text = "third";
        var opened = "";
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(20) };
        timer.Tick += (_, _) => { if (window.OwnedWindows.OfType<BrowserSignInDialog>().FirstOrDefault() is not { } next) return; opened = next.Title; timer.Stop(); next.Close(); };
        timer.Start();
        accept.RaiseEvent(new(ButtonBase.ClickEvent));
        await Came(() => opened.Length > 0 || dialog.IsVisible && ((TextBlock)dialog.FindName("Problem")).IsVisible);
        timer.Stop();
        Assert.Equal("Sign in to Kimi as “third”", opened);
        Assert.Contains((Provider.Kimi, "third"), backend.NewerOnes);
        window.Close();
    });

    /// An older OmniGraft drops a whole list when it doesn’t know one of the apps in it.
    [Fact]
    public void Kimi_and_Grok_cost_an_older_version_no_choice_about_the_other_apps()
    {
        var folder = Directory.CreateTempSubdirectory("omnigraft-test-").FullName;
        try
        {
            Provider[] order = [Provider.Grok, Provider.Antigravity, Provider.Claude, Provider.Kimi, Provider.ChatGpt];
            new App.Settings { AppOrder = [.. order], HiddenApps = [Provider.Kimi, Provider.ChatGpt] }.Save(folder);
            JsonObject Saved() => JsonNode.Parse(File.ReadAllText(Path.Combine(folder, "settings.json")))!.AsObject();
            string[] In(string name) => [.. Saved()[name]!.AsArray().Select(n => n!.ToString())];
            Assert.Equal(["Antigravity", "Claude", "ChatGpt"], In("AppOrder"));
            Assert.Equal(["ChatGpt"], In("HiddenApps"));
            Assert.Equal(order, App.Settings.Load(folder).AppOrder);
            Assert.Equal([Provider.Kimi, Provider.ChatGpt], App.Settings.Load(folder).HiddenApps);

            // The older one changed its lists and kept nothing it doesn’t know, or kept all.
            var changed = Saved();
            (changed["AppOrder"], changed["HiddenApps"]) = (new JsonArray("Claude", "ChatGpt", "Antigravity"), new JsonArray());
            File.WriteAllText(Path.Combine(folder, "settings.json"), changed.ToJsonString());
            Assert.Equal([Provider.Claude, Provider.ChatGpt, Provider.Antigravity], App.Settings.Load(folder).AppOrder.Where(a => !Newer.Contains(a)));
            Assert.Equal([Provider.Kimi], App.Settings.Load(folder).HiddenApps);
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void Kimi_and_Grok_choices_go_along_in_a_backup()
    {
        var settings = new App.Settings { AppOrder = [Provider.Grok, Provider.Claude, Provider.ChatGpt, Provider.Antigravity, Provider.Kimi], HiddenApps = [Provider.Kimi] };
        var saved = SettingsBackup.Of(settings, []);
        Assert.DoesNotContain("Kimi", saved["HiddenApps"]!.ToJsonString());
        var back = SettingsBackup.Restored(new(), saved, []);
        Assert.Equal(settings.AppOrder, back.AppOrder);
        Assert.Equal([Provider.Kimi], back.HiddenApps);
    }

    [Fact]
    public async Task Kimi_and_Grok_have_letters_of_their_own_by_the_clock()
    {
        var (_, model) = await KimiAndGrok();
        var own = model.AllRows.Where(r => r.Account.IsDefault).ToList();
        Assert.Equal(["C", "G", "K", "R"], MainModel.MarksOf(own));
    }

    /// Without limits that can be read, it would never have a figure.
    [Fact]
    public async Task Kimi_and_Grok_get_an_icon_by_the_clock_once_their_limits_can_be_read()
    {
        var (_, model) = await KimiAndGrok();
        await model.RefreshAsync(asked: true);
        model.TrayShows = App.Settings.SeveralAccounts;
        Assert.NotEmpty(model.TrayCandidates);
        Assert.All(model.TrayCandidates, r => Assert.True(r.HasReadableLimits));
        Assert.DoesNotContain(model.TrayIcons, i => i.Row?.Provider == Provider.Kimi);
        var grok = RowOf(model, Provider.Grok, "side");
        Assert.Contains(grok, model.TrayCandidates);
        Assert.Contains(model.TrayChoices, c => c.Key == MainModel.Key(grok.Account));
        var moon = MainModel.Key(RowOf(model, Provider.Kimi, "moon").Account);
        Assert.DoesNotContain(model.TrayChoices, c => c.Key == moon);
        // One that was chosen before keeps its name in the list.
        model.TrayShows = moon;
        Assert.Contains("moon", Assert.Single(model.TrayChoices, c => c.Key == moon).Value);
    }

    [Fact]
    public void Kimi_and_Grok_are_named_right_in_Settings_and_in_the_commands() => OnWindowThread(async () =>
    {
        var (_, model) = await KimiAndGrok();
        Assert.Equal(["Claude", "ChatGPT", "Antigravity", "Kimi", "Grok"], model.Settings.AppOrder.Select(a => new AppLine(model, a).Label.Replace("_", "")));
        Assert.Equal(("Kimi Code (kimi)", "Grok Build (grok)"), (new CommandPart(Provider.Kimi).Title, new CommandPart(Provider.Grok).Title));
        await Task.CompletedTask;
    });

    [Fact]
    public async Task Kimi_and_Grok_steps_of_the_guide_lead_to_the_terminal()
    {
        var (backend, model) = await KimiAndGrok();
        backend.SignedOut = true;
        await model.RefreshAsync(asked: true);
        var step = model.GuideSteps().Single(s => s.App == Provider.Kimi);
        Assert.Contains("terminal", step.Note);
        await model.DoStepAsync(step);
        Assert.Single(backend.OpenedTerminals);
        // The usual sign-in is the person’s own, so OmniGraft begins none for it.
        Assert.Empty(backend.CommandSignIns);
    }

    /// Nothing in the window could end a pause of Kimi, as there are no checks to turn on.
    [Fact]
    public void Kimi_and_Grok_of_which_only_Kimi_stays_in_the_panel_when_it_came_back_paused()
    {
        AccountRow Row(Provider app) => new(new() { Provider = app, Name = "moon", DataDir = @"X:\d", HomeDir = @"X:\h", Paused = true }, true);
        Assert.Equal([false, true, false], new[] { Provider.Claude, Provider.Kimi, Provider.Grok }.Select(p => Row(p).ShowsInPanel));
    }

    [Fact]
    public async Task Kimi_and_Grok_conversations_are_said_to_be_unreadable_and_not_missing()
    {
        await Task.Yield();
        var (backend, model) = await KimiAndGrok();
        backend.Conversations["default"] = new([ChatsModelTests.Made(Account.Default(Provider.Claude), "a", "Old", 50)]);
        var chats = new ChatsModel(backend, () => [.. model.AllRows.Select(r => r.Account)], () => AppTests.Now, CancellationToken.None) { Pause = TimeSpan.FromMilliseconds(20) };
        await chats.LoadAsync();
        chats.Account = chats.AccountChoices.Single(c => c.Value == "Kimi: moon").Key;
        Assert.Equal("OmniGraft can’t read the conversations of Kimi yet.", chats.EmptyText);
        chats.Search = "total";
        await Comes(() => !chats.IsSearching);
        Assert.Equal("OmniGraft can’t read the conversations of Kimi yet.", chats.EmptyText);
        chats.Search = "";
        chats.Account = chats.AccountChoices.Single(c => c.Value == "Claude: work").Key;
        Assert.Equal("No conversations of Claude: work were found on this PC.", chats.EmptyText);
    }

    [Fact]
    public async Task Kimi_and_Grok_tokens_are_said_to_be_uncounted_and_not_none()
    {
        await Task.Yield();
        var (backend, model) = await KimiAndGrok();
        var tokens = new TokensModel(backend, () => [.. model.AllRows.Select(r => r.Account)], () => AppTests.Now, default) { Period = Period.Week };
        await tokens.CountAsync();
        // Nobody would know why the use of these two never shows.
        Assert.EndsWith("Kimi and Grok can’t be counted yet.", tokens.EmptyHint);
        backend.Tokens["work"] = [new(AppTests.Now.AddHours(-1), "", @"C:\work\shop", "a", 1000, 0, 0, 0, 1000)];
        await tokens.CountAsync();
        tokens.Account = tokens.AccountChoices.Single(c => c.Value == "Grok: side").Key;
        await Comes(() => tokens.IsEmpty);
        Assert.Equal(("OmniGraft can’t count the tokens of Grok yet.", "", "OmniGraft can’t count the tokens of Grok yet."), (tokens.EmptyText, tokens.EmptyHint, tokens.NoYearText));
        // Also while the records of another account can’t be read, which says nothing about this one.
        backend.TokenProblem = new IOException("in use");
        await tokens.CountAsync();
        Assert.Contains("couldn’t be read", tokens.Problem);
        Assert.Equal((true, false), (tokens.IsEmpty, tokens.IsUnread));
    }

    [Fact]
    public void Kimi_and_Grok_are_named_where_a_page_says_what_it_leaves_out() => OnWindowThread(async () =>
    {
        var (backend, model) = await KimiAndGrok();
        var dialog = Placed(new ExportAccountsDialog(model));
        ((CheckBox)dialog.FindName("WithLogins")).IsChecked = true;
        await Idle(dialog);
        Assert.StartsWith("Only logins of ChatGPT can be moved. Sign in once to the other accounts on the other PC.", ((TextBlock)dialog.FindName("Note")).Text);
        dialog.Close();
        var (_, window) = await OpenFrame(backend);
        window.GoTo(Place.Agents);
        await Settle(window);
        Assert.Contains(Inside<TextBlock>(window), t => t.Name == "NoteText" && t.Text.EndsWith("Sessions of Antigravity, Kimi and Grok aren’t listed yet."));
        window.GoTo(Place.Accounts);
        await Settle(window);
        // An email is one long word, and would be broken in the middle in a narrow window.
        var who = Inside<TextBlock>(window).First(t => t.IsVisible && t.Text == RowOf((MainModel)window.DataContext, Provider.Grok, "side").Brief);
        Assert.Equal((TextWrapping.WrapWithOverflow, TextTrimming.CharacterEllipsis, who.Text), (who.TextWrapping, who.TextTrimming, who.ToolTip));
        window.Close();
    });

    /// With accounts of all five apps, no page may fall over the two that have no figures.
    [Fact]
    public void Kimi_and_Grok_break_no_page() => OnWindowThread(async () =>
    {
        var (model, window) = await OpenFrame((await KimiAndGrok()).Backend);
        foreach (var place in Enum.GetValues<Place>())
        {
            window.GoTo(place);
            await Task.Delay(50);
            await Settle(window);
        }
        Assert.Equal("", model.Message);
        window.Close();
    });
}
