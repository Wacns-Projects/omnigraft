using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

public sealed partial class TokensWindowTests
{
    private const string SecretLink = "https://auth.openai.com/oauth?state=secret";

    private static async Task Came(Func<bool> done) { for (var i = 0; !done(); i++) { Assert.True(i < 2000); await Task.Delay(5); } }

    /// Accounts of ChatGPT: "old" is signed in, and "fresh" isn't. A sign-in waits until End is set, with what the sign-in of the account is then.
    internal sealed class SignInTry
    {
        public FakeBackend Backend { get; } = new() { CanSignIn = true };
        public MainModel Model { get; }
        public List<(string Name, bool WithCode)> Begun { get; } = [];
        public int Cancelled;
        public TaskCompletionSource<string?> End = new();
        public List<string> Copied { get; } = [];

        public SignInTry()
        {
            Backend.ChatGpts["old"] = "a|YOU";
            Backend.SignedOutChatGpts.Add("fresh");
            Backend.SigningIn = async (account, withCode, show, cancel) =>
            {
                lock (Begun) Begun.Add((account.Name, withCode));
                show.Report(withCode ? new(new("https://auth.openai.com/codex/device"), "ABCD-1") : new(new(SecretLink), null));
                try { Backend.ChatGpts[account.Name] = await End.Task.WaitAsync(cancel); }
                catch (OperationCanceledException) { Interlocked.Increment(ref Cancelled); throw; }
            };
            Model = new(Backend, () => AppTests.Now);
        }

        public AccountRow Row(string name) => Model.AllRows.Single(r => r.Account.Provider == Provider.ChatGpt && r.Name == name);
        public BrowserSignIn For(string name) => new(Model, Row(name), Copied.Add);

        public void NothingLeaked()
        {
            foreach (var text in Backend.LogLines.Concat(Model.AllRows.Select(r => r.UsageNote + r.Asked)).Append(Model.Message))
                Assert.False(text.Contains("secret") || text.Contains("ABCD-1") || text.Contains("auth.openai.com"));
        }
    }

    [Fact]
    public void A_new_account_is_signed_in_through_the_browser() => OnWindowThread(async () =>
    {
        var its = new SignInTry();
        await its.Model.LoadAsync();
        var row = its.Row("fresh");
        await its.Model.RefreshAsync();
        Assert.StartsWith("Usage shows here once you sign in: open this account, or choose “Sign in” in its menu.", row.UsageNote);
        var signIn = its.For("fresh");
        Assert.DoesNotContain("The old sign-in", signIn.Intro);
        its.Backend.Reads.Clear();
        var opening = signIn.OpenAsync();
        await Came(() => its.Backend.Pages.Count == 1 && signIn.Status.StartsWith("Waiting"));
        // The same link again, and not another sign-in.
        await signIn.OpenAsync();
        await signIn.CopyAsync();
        Assert.Equal((SecretLink, "Link copied. Open it in a browser on this PC, and don’t share it."), (Assert.Single(its.Copied), signIn.Status));
        Assert.Equal((2, 1), (its.Backend.Pages.Count, its.Begun.Count));
        // Nothing asks for its limits meanwhile.
        await its.Model.RefreshAsync(asked: true);
        Assert.DoesNotContain("fresh", its.Backend.Reads);
        its.End.SetResult("b|YOU");
        await opening;
        Assert.Equal(("Signed in as you@example.com.", "Close", true, false, false), (signIn.Status, signIn.CloseText, signIn.IsOver, signIn.HasMain, signIn.HasCopy));
        await Came(() => row.LastSuccess is not null);
        Assert.Contains("fresh", its.Backend.Reads);
        Assert.Equal("", row.UsageNote);
        its.NothingLeaked();
    });

    [Fact]
    public void Signing_in_again_says_when_it_is_somebody_else() => OnWindowThread(async () =>
    {
        var its = new SignInTry();
        its.Model.Hiding = Hiding.Emails;
        await its.Model.LoadAsync();
        await its.Model.RefreshAsync();
        var signIn = its.For("old");
        Assert.Contains("The old sign-in stays until the new one is finished.", signIn.Intro);
        its.End.SetResult("a|YOU");
        await signIn.OpenAsync();
        Assert.Equal("Signed in.", signIn.Status);
        var row = its.Row("old");
        Assert.True(row.HasLimits);
        its.End = new();
        its.End.SetResult("c|OTHER");
        signIn = its.For("old");
        await signIn.OpenAsync();
        Assert.Equal(("Signed in, but as another account than before. Its earlier figures are no longer shown.", "Sign in again", true, false), (signIn.Status, signIn.MainSpoken, signIn.HasMain, signIn.HasSwitch));
        await Came(() => !row.Reading && !row.HasLimits && row.SignIn?.Allowance?.StartsWith("c|") == true);
        // Back to the right one.
        its.End = new();
        its.End.SetResult("a|YOU");
        await signIn.OpenAsync();
        Assert.True(signIn.IsOver == false && signIn.Status.StartsWith("Signed in, but"));
    });

    [Fact]
    public void A_code_ends_the_try_with_the_browser_and_a_failure_can_be_tried_again() => OnWindowThread(async () =>
    {
        var its = new SignInTry();
        await its.Model.LoadAsync();
        var signIn = its.For("fresh");
        _ = signIn.OpenAsync();
        await Came(() => its.Backend.Pages.Count == 1);
        var coding = signIn.SwitchAsync();
        await Came(() => signIn.Code == "ABCD-1");
        Assert.Equal((1, 2, 1), (its.Cancelled, its.Begun.Count, its.Backend.Pages.Count));
        Assert.Equal("Open auth.openai.com/codex/device and type this code there. Only type it on that page, and give it to nobody.", signIn.CodeHelp);
        Assert.StartsWith("The code is ready.", signIn.Status);
        await signIn.CopyAsync();
        Assert.Equal(("ABCD-1", "Code copied. Waiting for you to finish in the browser…"), (Assert.Single(its.Copied), signIn.Status));
        its.End.SetException(new GraftException("ChatGPT gave no code."));
        await coding;
        Assert.Equal(("ChatGPT gave no code.", "", "Get a code", false, "Cancel"), (signIn.Status, signIn.Code, signIn.MainSpoken, signIn.HasCopy, signIn.CloseText));
        its.End = new();
        its.Backend.PageProblem = new InvalidOperationException("no app for " + SecretLink);
        _ = signIn.SwitchAsync();
        await Came(() => signIn.Status == "The browser couldn’t be opened. Copy the link instead.");
        Assert.Equal([("fresh", false), ("fresh", true), ("fresh", false)], its.Begun);
        // Closed while it waits. The account stays, and can be used again.
        signIn.Cancel();
        await Came(() => its.Cancelled == 2 && !its.Row("fresh").SigningIn);
        await its.Model.LoadAsync();
        Assert.Equal("_Sign in…", its.Row("fresh").SignInAction);
        its.NothingLeaked();
    });

    [Fact]
    public void Without_a_browser_a_code_names_the_page_to_open() => OnWindowThread(async () =>
    {
        var its = new SignInTry();
        await its.Model.LoadAsync();
        its.Backend.PageProblem = new InvalidOperationException("no app for " + SecretLink);
        var signIn = its.For("fresh");
        _ = signIn.SwitchAsync();
        await Came(() => signIn.Code == "ABCD-1");
        await signIn.OpenAsync();
        Assert.Equal("The browser couldn’t be opened. Open a browser yourself and type the address above.", signIn.Status);
        signIn.Cancel();
        await Came(() => its.Cancelled == 1);
    });

    [Fact]
    public void What_is_pressed_last_while_it_starts_is_done() => OnWindowThread(async () =>
    {
        var its = new SignInTry();
        await its.Model.LoadAsync();
        var (before, ready) = (its.Backend.SigningIn, new TaskCompletionSource());
        its.Backend.SigningIn = async (account, withCode, show, cancel) => { await ready.Task; await before(account, withCode, show, cancel); };
        var signIn = its.For("fresh");
        _ = signIn.OpenAsync();
        Assert.Equal("Starting…", signIn.Status);
        await signIn.CopyAsync();
        Assert.Equal("Starting… The link is copied as soon as it is there.", signIn.Status);
        ready.SetResult();
        await Came(() => signIn.Status.StartsWith("Link copied."));
        Assert.Equal((SecretLink, 0), (Assert.Single(its.Copied), its.Backend.Pages.Count));

        ready = new();
        _ = signIn.SwitchAsync();
        await signIn.OpenAsync();
        Assert.Equal("Starting… The page opens as soon as the code is there.", signIn.Status);
        ready.SetResult();
        await Came(() => its.Backend.Pages.Count == 1);
        Assert.Equal("ABCD-1", signIn.Code);

        ready = new();
        _ = signIn.SwitchAsync();
        await signIn.CopyAsync();
        await signIn.OpenAsync();
        Assert.Equal("Starting… The browser opens as soon as the link is there.", signIn.Status);
        ready.SetResult();
        await Came(() => its.Backend.Pages.Count == 2);
        Assert.Single(its.Copied);
        Assert.Equal(3, its.Begun.Count);
        signIn.Cancel();
        await Came(() => its.Cancelled == 3);
    });

    [Fact]
    public void One_that_was_finished_when_it_was_cancelled_counts() => OnWindowThread(async () =>
    {
        var its = new SignInTry();
        await its.Model.LoadAsync();
        var signIn = its.For("fresh");
        var before = its.Backend.SigningIn;
        its.Backend.SigningIn = async (account, withCode, show, cancel) =>
        {
            try { await before(account, withCode, show, cancel); }
            finally { its.Backend.ChatGpts["fresh"] = "b|YOU"; }
        };
        _ = signIn.OpenAsync();
        await Came(() => its.Backend.Pages.Count == 1);
        await signIn.SwitchAsync();
        Assert.Equal(("Signed in as you@example.com.", true, 1), (signIn.Status, signIn.IsOver, its.Begun.Count));
    });

    [Theory]
    [InlineData(1)]
    [InlineData(2.25)]
    public void The_sign_in_window_fits_and_closing_it_cancels(double scale) => OnWindowThread(async () =>
    {
        var before = TextSize.Scale;
        TextSize.Scale = scale;
        try
        {
            var its = new SignInTry();
            await its.Model.LoadAsync();
            var dialog = new BrowserSignInDialog(null, its.For("fresh")) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual };
            dialog.Show();
            T Named<T>(string name) => (T)dialog.FindName(name);
            var (main, copy, change, close, status, body) = (Named<Button>("MainButton"), Named<Button>("CopyButton"), Named<Button>("SwitchButton"), Named<Button>("CloseButton"), Named<TextBlock>("StatusText"), Named<FrameworkElement>("Root"));
            async Task Settled()
            {
                await dialog.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                foreach (var part in Inside<FrameworkElement>(body).Where(p => p is Button { IsVisible: true } or TextBox { IsVisible: true } or TextBlock { Text.Length: > 0, IsVisible: true }))
                    Assert.InRange(part.TransformToAncestor(body).TransformBounds(new(0, 0, part.ActualWidth, 1)).Right, 1, body.ActualWidth + 0.5);
            }
            await Settled();
            Assert.Equal(("Sign in to “fresh”", "Open browser", true), (dialog.Title, AutomationProperties.GetName(main), main.IsDefault && close.IsCancel));
            change.RaiseEvent(new(ButtonBase.ClickEvent));
            await Came(() => Named<TextBox>("CodeBox").Text == "ABCD-1");
            await Settled();
            Assert.Equal(("Open page", "_Copy code", "_Use the browser instead"), (AutomationProperties.GetName(main), copy.Content, change.Content));
            main.RaiseEvent(new(ButtonBase.ClickEvent));
            await Came(() => its.Backend.Pages.Count == 1);
            // It is said after the page is open.
            await Came(() => status.Text.StartsWith("Waiting"));
            await Settled();
            dialog.Close();
            await Came(() => its.Cancelled == 1);
        }
        finally { TextSize.Scale = before; }
    });

    [Fact]
    public void Claude_Code_signs_in_in_the_browser_or_in_a_terminal() => OnWindowThread(async () =>
    {
        var its = new SignInTry();
        its.Backend.Antigravity = true;
        await its.Model.LoadAsync();
        await its.Model.RefreshAsync();
        AccountRow Of(Provider app, string name) => its.Model.AllRows.Single(r => r.Account.Provider == app && r.Name == name);
        Assert.Equal(("_Sign in to Claude Code…", "_Sign in again…", "_Sign in…"), (Of(Provider.Claude, "work").SignInAction, its.Row("old").SignInAction, its.Row("fresh").SignInAction));
        Assert.Equal((true, true, false, true), (Of(Provider.Claude, "work").SignsIn, its.Row("fresh").SignsIn, Of(Provider.Claude, "Default").SignsIn, Of(Provider.Antigravity, "agy").SignsIn));
        var signIn = new BrowserSignIn(its.Model, Of(Provider.Claude, "work"), its.Copied.Add);
        Assert.Contains("on its maker’s own page in your browser", signIn.Intro);
        Assert.Equal((true, false, true, "Cancel"), (signIn.HasMain, signIn.HasCopy, signIn.HasSwitch, signIn.CloseText));
        // The command opens the page itself.
        its.Backend.SigningIn = async (account, _, show, cancel) => { show.Report(new(new("https://claude.ai/oauth"), null) { IsOpened = true }); await its.End.Task.WaitAsync(cancel); };
        var opening = signIn.OpenAsync();
        await Came(() => signIn.Status.StartsWith("Waiting"));
        Assert.Equal((0, false), (its.Backend.Pages.Count, signIn.HasCopy));
        await signIn.SwitchAsync();
        await opening;
        Assert.Contains("can’t see how the sign-in ends", signIn.Intro);
        Assert.Equal("The sign-in will be in a terminal.", signIn.Status);
        Assert.Equal((true, false, true, "Close"), (signIn.HasMain, signIn.HasCopy, signIn.HasSwitch, signIn.CloseText));
        Assert.Empty(its.Backend.CommandSignIns);
        await signIn.OpenAsync();
        Assert.Equal("work", Assert.Single(its.Backend.CommandSignIns));
        Assert.StartsWith("Finish the sign-in in the terminal", signIn.Status);
        Assert.Empty(its.Begun);
    });

    [Fact]
    public void A_ChatGPT_account_is_added_without_opening_it() => OnWindowThread(async () =>
    {
        var its = new SignInTry();
        await its.Model.LoadAsync();
        var window = new MainWindow(its.Model) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual };
        window.Show();
        var dialog = NameDialog.Add(window, its.Model);
        var (choice, accept, hint) = ((ComboBox)dialog.FindName("AppChoice"), (Button)dialog.FindName("Accept"), (TextBlock)dialog.FindName("Hint"));
        Assert.Equal("Add and open", accept.Content);
        choice.SelectedIndex = 1;
        Assert.Equal("Add and sign in", accept.Content);
        Assert.Contains("Next, you sign in with your browser", hint.Text);
        dialog.Show();
        ((TextBox)dialog.FindName("NameBox")).Text = "third";
        // The next window holds this up until it is closed.
        var opened = "";
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(20) };
        timer.Tick += (_, _) => { if (window.OwnedWindows.OfType<BrowserSignInDialog>().FirstOrDefault() is not { } next) return; opened = next.Title; timer.Stop(); next.Close(); };
        timer.Start();
        accept.RaiseEvent(new(ButtonBase.ClickEvent));
        await Came(() => opened.Length > 0);
        Assert.Equal("Sign in to “third”", opened);
        Assert.Contains(its.Model.AllRows, r => r.Name == "third");
        Assert.Empty(its.Begun);
        window.Close();
    });
}
