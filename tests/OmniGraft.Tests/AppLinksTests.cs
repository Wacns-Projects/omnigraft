using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

public sealed class AppLinksTests
{
    private static readonly Apps.Desktop App = new(@"C:\Apps\AnthropicClaude\claude.exe", null);
    private static Account Extra(string name) => new() { Provider = Provider.Claude, Name = name, DataDir = $@"C:\made up\{name}\data", HomeDir = $@"C:\made up\{name}\home" };

    [Theory]
    [InlineData("claude://login/google-auth?code=made-up")]
    [InlineData("claude:login/google-auth?code=made-up")]
    [InlineData("CLAUDE://claude.ai/magic-link#made-up")]
    [InlineData("claude://claude.com/sso-callback?a=b")]
    [InlineData("claude://claude.ai/mcp-auth-callback?a=b")]
    // Written in another way it still is one.
    [InlineData("claude://claude.ai/x/../%6Dagic-link?a=b")]
    [InlineData("claude://claude.ai/%256Dagic-link/")]
    [InlineData("claude://claude.ai//SSO-Callback")]
    public void An_answer_that_a_window_waits_for_is_told_from_other_links(string link) => Assert.Equal(AppLinkKind.Unsure, AppLinks.KindOf(link));

    [Theory]
    [InlineData("claude://claude.ai/chat/11111111-1111-1111-1111-111111111111")]
    [InlineData("claude://claude.ai/new?q=magic-link")]
    [InlineData("claude://code/new")]
    public void Any_other_link_is_an_ordinary_one(string link) => Assert.Equal(AppLinkKind.Ordinary, AppLinks.KindOf(link));

    [Theory]
    [InlineData("antigravity://oauth-success")]
    [InlineData("Antigravity://open?prompt=made%20up")]
    public void Any_link_of_Antigravity_can_be_for_another_account(string link) => Assert.Equal((LinkApp.Antigravity, AppLinkKind.Unsure), (AppLinks.AppOf(link), AppLinks.KindOf(link)));

    [Theory]
    [InlineData("codex://threads/new?prompt=made%20up")]
    [InlineData("codex://settings/connections")]
    [InlineData("Codex://launch")]
    public void Any_link_of_ChatGPT_can_be_for_another_account(string link) => Assert.Equal((LinkApp.ChatGpt, AppLinkKind.Unsure), (AppLinks.AppOf(link), AppLinks.KindOf(link)));

    [Fact]
    public void Nothing_that_could_begin_an_option_is_a_link()
    {
        foreach (var bad in new[] { "", "claude:", "claude-cli:", "claude-cli://open?q=a\"b", "claude-cli://open?q=a\nb", "antigravity:", "antigravity-insiders://open", "antigravity://open?prompt=a b", "antigravity://a\"--b", "codex:", "codex://threads/new?prompt=a b", "chatgpt://x", "https://claude.ai/login", "--user-data-dir=x", "claude://a b", "claude://a\"--b", "claude://a\\b", "claude://a\nb", "claude://a\u00A0b", "claude://" + new string('a', 20_000) })
            Assert.Equal(AppLinkKind.Invalid, AppLinks.KindOf(bad));
    }

    [Fact]
    public void The_link_goes_last_and_after_the_mark_that_ends_the_options()
    {
        const string link = "claude://login/google-auth?code=made-up&x=%22";
        var plan = Launcher.WithLink(Launcher.DesktopPlan(Extra("work"), new(App.Exe, "Claude_x!Claude")), link);
        Assert.Equal([@"--user-data-dir=C:\made up\work\data", "--", link], plan.Arguments);
        Assert.Equal($@"""--user-data-dir=C:\made up\work\data"" -- {link}", Launcher.ActivationArguments(plan));
        Assert.Equal(["--", link], Launcher.WithLink(Launcher.DesktopPlan(Account.Default(Provider.Claude), App), link).Arguments);
        // ChatGPT takes one only after a word of its own, as its package tells Windows.
        const string codex = "codex://threads/new?prompt=made%20up";
        var chatGpt = Launcher.WithLink(Launcher.DesktopPlan(Extra("work") with { Provider = Provider.ChatGpt }, new(App.Exe, "OpenAI.Codex_x!App")), codex);
        Assert.Equal(["--single-argument", codex], chatGpt.Arguments.TakeLast(2));
        Assert.Null(chatGpt.AppUserModelId);
        Assert.Equal($"--single-argument {codex}", Launcher.ActivationArguments(Launcher.WithLink(Launcher.DesktopPlan(Account.Default(Provider.ChatGpt), new(App.Exe, "OpenAI.Codex_x!App")), codex)));
        Assert.Empty(Launcher.WithLink(Launcher.DesktopPlan(Account.Default(Provider.Claude), App), null).Arguments);
        // That one is for a terminal and never for a window.
        Assert.Throws<GraftException>(() => Launcher.WithLink(Launcher.DesktopPlan(Extra("work"), App), "claude-cli://open"));
        var refused = Assert.Throws<GraftException>(() => Launcher.WithLink(Launcher.DesktopPlan(Extra("work"), App), "claude://secret code"));
        Assert.DoesNotContain("secret", refused.Message);
    }

    [Fact]
    public void Only_open_extra_accounts_can_have_asked()
    {
        List<Running.Entry> open =
        [
            new(1, App.Exe, $"\"{App.Exe}\""), new(2, App.Exe, $@"""{App.Exe}"" ""--user-data-dir=C:\made up\work\data"""), new(3, App.Exe, $@"""{App.Exe}"" --type=renderer ""--user-data-dir=C:\made up\closed\data"""),
        ];
        Account[] all = [Account.Default(Provider.Claude), Extra("work"), Extra("closed"), Extra("other") with { Provider = Provider.ChatGpt }];
        var waiting = Assert.Single(AppLinks.WhoCanWait(Provider.Claude, all, open, App));
        Assert.Equal(("work", 2), (waiting.Account.Name, waiting.Id));
        Assert.Empty(AppLinks.WhoCanWait(Provider.Claude, all, open, null));
    }

    [Fact]
    public void A_new_terminal_can_be_for_every_extra_account_of_Claude()
    {
        Account[] all = [Account.Default(Provider.Claude), Extra("work"), Extra("read") with { LimitsOnly = true }, Extra("other") with { Provider = Provider.ChatGpt }, Extra("free")];
        Assert.Equal([("work", 0), ("free", 0)], AppLinks.WhoCanRun(all).Select(w => (w.Account.Name, w.Id)));
    }
}
