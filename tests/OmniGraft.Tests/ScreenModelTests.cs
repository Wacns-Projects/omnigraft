using System.Text.Json.Nodes;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

/// The full-screen view without a terminal: what it shows, and what each key asks for.
public sealed class ScreenModelTests
{
    private static readonly DateTimeOffset Now = new(new DateTime(2026, 12, 23, 12, 0, 0, DateTimeKind.Local));
    private static Account Of(string name, Provider app = Provider.Claude, int day = 1) => new() { Provider = app, Name = name, DataDir = $@"C:\x\{name}", HomeDir = $@"C:\x\{name}\home", Created = Now.AddDays(day) };
    private static LastReading Reading(double left) => new(Now, [new("5-hour", left, Now.AddHours(2), TimeSpan.FromHours(5)), new("Weekly", 90, Now.AddDays(3), TimeSpan.FromDays(7))]);

    private static readonly ScreenAccount
        Acme = new(Of("Acme", day: 2) with { Group = "bigclient", Note = "until March" }, true, "me@acme.example", Reading(4), WasAsked: true),
        Work = new(Of("Work", day: 1), false, "work@home.example", Reading(25), WasAsked: true);

    private static ScreenModel Shown(string settings = "{}", params ScreenAccount[] accounts)
    {
        var model = new ScreenModel();
        model.Take(JsonNode.Parse(settings)!.AsObject());
        model.Take(accounts.Length > 0 ? accounts : [Acme, Work]);
        return model;
    }

    private static string Text(ScreenModel model, int width = 80, int height = 24) => string.Join("\n", model.Render(width, height, Now).Select(l => l.Text));
    private static ScreenWork? Press(ScreenModel model, char key) => model.Press(new(key, 0, false, false, false));
    private static ScreenWork? Press(ScreenModel model, ConsoleKey key) => model.Press(new('\0', key, false, false, false));
    private static void Type(ScreenModel model, string text) { foreach (var sign in text) Assert.Null(Press(model, sign)); }

    [Theory]
    [InlineData(80, 24)] [InlineData(60, 16)] [InlineData(200, 60)] [InlineData(61, 40)] [InlineData(59, 24)] [InlineData(80, 15)] [InlineData(10, 3)] [InlineData(1, 1)]
    public void Every_page_fits_into_the_window(int width, int height)
    {
        var many = Enumerable.Range(0, 40).Select(i => Work with { Account = Of($"Account with quite a long name {i}", i % 2 == 0 ? Provider.Claude : Provider.ChatGpt, i) }).Append(Acme with { Account = Of("日本語のとても長い名前です日本語") }).ToArray();
        var model = Shown("{}", many);
        for (var page = 0; page < 3; page++, Press(model, ConsoleKey.Tab))
            for (var i = 0; i < 100; i++, Press(model, ConsoleKey.DownArrow))
            {
                var lines = model.Render(width, height, Now);
                Assert.InRange(lines.Count, 1, height);
                Assert.All(lines, l => Assert.InRange(Cells.Width(l.Text), 0, Math.Max(1, width - 1)));
                if (width >= 60 && height >= 16 && page < 2) Assert.Single(lines, l => l.Shade == Shade.Chosen && l.Text.StartsWith("> "));
            }
    }

    [Fact]
    public void An_account_shows_its_state_and_its_lowest_limit()
    {
        var text = Text(Shown());
        Assert.Matches(@"> Acme +open +5-hour +4%!! \.{10}  14:00", text);
        Assert.Matches(@"  Work +- +5-hour +25%!  ##\.{8}  14:00", text);
        foreach (var part in new[] { "me@acme.example", "bigclient", "until March", "Weekly", "resets 14:00" }) Assert.Contains(part, text);
        // An older console has nothing else.
        Assert.DoesNotContain(text, c => c > 126);
    }

    [Fact]
    public void Nothing_important_is_cut_off_in_a_small_window()
    {
        var model = Shown("{}", Acme with { Reading = Acme.Reading! with { Read = Now.AddHours(-1), Limits = [new("5-hour", 4, Now.AddDays(20), TimeSpan.FromDays(30))] } }, Work);
        foreach (var width in new[] { 60, 76, 77, 80 }) Assert.Matches(@"(?m)^> Acme .* 4%!! .*12 Jan 12:00 \*$", Text(model, width, 16));
        Press(model, '?');
        Assert.DoesNotContain(Text(model, 80, 40).Split('\n'), l => l.EndsWith("..."));
        Press(model, 's');
        for (var i = 0; i < SettingTable.All.Count; i++, Press(model, ConsoleKey.DownArrow)) Assert.DoesNotContain(Text(model).Split('\n'), l => l.EndsWith("..."));
    }

    [Fact]
    public void Nothing_is_done_in_a_window_too_small_to_show_it()
    {
        foreach (var before in new[] { "", "c", "n" })
        {
            var model = Shown();
            foreach (var key in before) Assert.Null(Press(model, key));
            Assert.Contains("Q ends", Text(model, 59, 24));
            foreach (var key in "ocwyrhanx?]u") Assert.Null(Press(model, key));
            Assert.Null(Press(model, ConsoleKey.Enter));
            Assert.Null(Press(model, ConsoleKey.DownArrow));
            Assert.Equal(new(Do.Quit), Press(model, 'q'));
            Assert.Equal(new(Do.Quit), Press(model, ConsoleKey.Escape));
            // With room again, all is as it was.
            Assert.Contains("> Acme", Text(model));
            if (before == "c") Assert.Contains("Close Claude (Acme)?", Text(model));
        }
    }

    [Fact]
    public void Details_that_are_cut_say_so_and_begin_with_what_matters()
    {
        var limits = Enumerable.Range(1, 8).Select(i => new Limit($"Limit {i}", 50, Now.AddHours(2), TimeSpan.FromHours(5))).ToList();
        var model = Shown("{}", Acme with { Problem = "The service is down.", Reading = new(Now.AddHours(-1), limits) });
        var text = Text(model, 80, 16);
        Assert.Contains("The service is down.", text);
        Assert.Contains("* Read at 11:00. This is no longer new.", text);
        Assert.Contains("make the window higher for the rest", text);
        Assert.DoesNotContain("me@acme.example", text);
        text = Text(model, 80, 40);
        Assert.DoesNotContain("make the window higher", text);
        Assert.Contains("me@acme.example", text);
        // A short list leaves its room to them.
        Assert.DoesNotContain("make the window higher", Text(Shown("{}", Acme with { Reading = new(Now, limits[..3]) }), 80, 16));
    }

    [Fact]
    public void Accounts_with_the_same_limits_say_so()
    {
        Assert.DoesNotContain("=", Text(Shown()));
        var its = Acme with { SharesWith = [Work.Account] };
        var text = Text(Shown("{}", its, Work with { SharesWith = [Acme.Account] }));
        Assert.Matches(@"(?m)^> Acme .* 14:00 =$", text);
        Assert.Matches(@"(?m)^  Work .* 14:00 =$", text);
        Assert.Contains("= Uses the same limits as Work. They count once.", text);
        text = Text(Shown("""{ "HideNames": true }""", its, Work));
        Assert.Contains("same limits as Claude", text);
        Assert.DoesNotContain("Work", text);
    }

    [Theory]
    [InlineData("\u2705", 2)] [InlineData("\u2B50", 2)] [InlineData("\u26A1", 2)] [InlineData("\u231A", 2)] [InlineData("\U0001F680", 2)] [InlineData("\U0001F004", 2)]
    [InlineData("\u2713", 1)] [InlineData("\u2605", 1)] [InlineData("a", 1)]
    public void A_sign_is_counted_as_wide_as_a_terminal_shows_it(string sign, int width)
    {
        Assert.Equal(width, Cells.Width(sign));
        Assert.Equal(sign + new string(' ', 5 - width), Cells.Pad(sign, 5));
    }

    [Fact]
    public void It_always_says_that_names_are_hidden()
    {
        Assert.Contains("names are hidden", Text(Shown("""{ "HideNames": true }"""), 60, 16));
        Assert.Contains("emails are hidden", Text(Shown("""{ "HideEmails": true }"""), 60, 16));
    }

    [Fact]
    public void A_message_goes_with_the_next_key()
    {
        var model = Shown();
        model.Say("It is done.");
        Assert.Contains("It is done.", Text(model));
        Press(model, ConsoleKey.DownArrow);
        Assert.DoesNotContain("It is done.", Text(model));
    }

    [Fact]
    public void Figures_that_are_old_or_of_another_sign_in_say_so()
    {
        Assert.DoesNotContain("*", Text(Shown()));
        var text = Text(Shown("{}", Acme with { Reading = Acme.Reading! with { Read = Now.AddHours(-1) } }));
        Assert.Matches(@"(?m)^> Acme .* 14:00 \*$", text);
        Assert.Contains("* Read at 11:00. This is no longer new.", text);
        text = Text(Shown("{}", Acme with { Reading = Acme.Reading! with { Source = LimitSource.Command } }));
        Assert.Matches(@"(?m)^> Acme .* 14:00 \*$", text);
        Assert.Contains("sign-in of Claude Code", text);
    }

    [Fact]
    public void Hidden_names_are_nowhere()
    {
        var model = Shown("""{ "HideNames": true }""", Acme with { Problem = @"C:\x\Acme can't be read (me@acme.example)." }, Work);
        Assert.Contains("names are hidden", Text(model));
        void Clean() => Assert.DoesNotMatch("(?i)acme|work@|  Work |bigclient|March|me@", Text(model));
        Clean();
        // The oldest is the first, as in the window.
        Assert.Matches("> Claude 2 ", Text(model));
        model.Say("“Acme” can't be opened.", true);
        Clean();
        // Also of one that isn't in the list any more.
        model.Say("'Gone' is another account now. Nothing was changed.", true);
        Assert.DoesNotContain("Gone", Text(model));
        foreach (var key in "nte") { Assert.Null(Press(model, key)); Clean(); Assert.Contains("Press H to show them first", Text(model)); }
        Assert.Null(Press(model, 'c'));
        Assert.Contains("Close Claude 2?", Text(model));
        Clean();
    }

    [Fact]
    public void Names_stay_hidden_until_the_settings_can_be_read()
    {
        var model = new ScreenModel();
        model.Take((JsonObject?)null);
        model.Take((ScreenAccount[])[Acme]);
        Assert.DoesNotContain("Acme", Text(model));
        Assert.Null(Press(model, 'h'));
        Assert.DoesNotContain("Acme", Text(model));
        model.Take((ScreenAccount[])[]);
        model.Take(JsonNode.Parse("{}")!.AsObject());
        model.Take((ScreenAccount[])[Acme]);
        Assert.Contains("Acme", Text(model));
        // They can't be read any more, such as in the middle of a question.
        Press(model, 'c');
        model.Take((JsonObject?)null);
        Assert.DoesNotContain("Acme", Text(model));
    }

    [Fact]
    public void H_hides_at_once_and_also_while_something_else_goes_on()
    {
        var model = Shown();
        model.Say("Opening Claude (Acme).");
        Assert.Equal(new ScreenWork(Do.Set, Text: "hide-names", Value: "on"), Press(model, 'h'));
        Assert.DoesNotContain("Acme", Text(model));

        model = Shown();
        model.Begin(new(Do.Open, Work.Account), "One moment...");
        Assert.Null(Press(model, 'h'));
        model.End();
        Assert.DoesNotContain("Acme", Text(model));
        // It was never saved, so nothing has to be.
        Assert.Null(Press(model, 'h'));
        Assert.Contains("Acme", Text(model));
    }

    [Fact]
    public void Hidden_emails_leave_the_names()
    {
        var model = Shown("""{ "HideEmails": true }""");
        model.Say("The sign-in of me@acme.example is over.");
        var text = Text(model);
        Assert.Contains("Acme", text);
        Assert.Contains("hidden email", text);
        Assert.DoesNotContain("@", text);
    }

    [Fact]
    public void What_comes_from_elsewhere_can_t_steer_the_terminal()
    {
        var model = Shown("{}", Acme with { Email = "a\e[2J@b", Problem = "bad\e]0;title\a\r\nnews", Reading = new(Now, [new("5\e[31mhour", 50, null)]) { Stopped = "st\u202Eop", Plan = "Pro\b" } });
        model.Say("mess\e[1Aage\u009B");
        Assert.DoesNotContain(Text(model).Replace("\n", ""), c => char.IsControl(c) || c == '\u202E');
    }

    [Fact]
    public void Keys_do_what_the_line_below_says()
    {
        var model = Shown();
        Assert.Equal(new(Do.Open, Acme.Account), Press(model, 'o'));
        Assert.Null(Press(model, ConsoleKey.DownArrow));
        Assert.Equal(new(Do.Open, Work.Account), Press(model, 'O'));
        Assert.Equal(new(Do.Web, Work.Account), Press(model, 'w'));
        Assert.Equal(new(Do.MoveUp, Work.Account), Press(model, '['));
        Assert.Equal(new(Do.Refresh), Press(model, 'r'));
        Assert.Equal(new(Do.LookForUpdate), Press(model, 'u'));
        Assert.Equal(new(Do.Quit), Press(model, 'q'));
        // Closing is asked about.
        Assert.Null(Press(model, 'c'));
        Assert.Null(Press(model, 'x'));
        Assert.Equal(new(Do.Close, Work.Account, IsSure: true), Press(model, 'y'));
        Press(model, 'c');
        Assert.Null(Press(model, 'n'));
        Assert.Contains("Nothing was changed.", Text(model));
        // Another alphabet, and a key held with Ctrl.
        Assert.Equal(new(Do.Open, Work.Account), model.Press(new('خ', ConsoleKey.O, false, false, false)));
        Assert.Null(model.Press(new('\u000F', ConsoleKey.O, false, false, true)));
        // One thing at a time.
        model.Begin(new(Do.Open, Work.Account), "One moment...");
        Assert.Null(Press(model, 'o'));
        Assert.Equal(new(Do.Quit), Press(model, ConsoleKey.Escape));
    }

    [Fact]
    public void Some_accounts_can_t_do_everything()
    {
        var model = Shown("{}", Acme with { Account = new() { Provider = Provider.Claude, Name = Account.DefaultName } }, Work with { Account = Work.Account with { LimitsOnly = true } });
        foreach (var key in "nw[]") Assert.Null(Press(model, key));
        Press(model, ConsoleKey.DownArrow);
        foreach (var key in "ocw") Assert.Null(Press(model, key));
        Assert.Contains("Only the limits of this account are shown.", Text(model));
    }

    [Fact]
    public void Words_are_typed_in_the_last_lines()
    {
        var model = Shown();
        Assert.Null(Press(model, 'n'));
        for (var i = 0; i < 4; i++) Press(model, ConsoleKey.Backspace);
        // Letters that are keys otherwise.
        Type(model, "quiet one");
        Assert.Contains("> quiet one_", Text(model));
        Assert.Equal(new(Do.Rename, Acme.Account, "quiet one"), Press(model, ConsoleKey.Enter));
        Press(model, 't');
        Type(model, ", second");
        Assert.Equal(new(Do.Tags, Acme.Account, "bigclient, second"), Press(model, ConsoleKey.Enter));
        Press(model, 'a');
        Type(model, "claude q");
        Assert.Null(Press(model, ConsoleKey.Escape));
        Assert.Equal(new(Do.Quit), Press(model, 'q'));
    }

    [Fact]
    public void The_chosen_account_stays_chosen_when_the_list_changes()
    {
        var model = Shown();
        Press(model, ConsoleKey.DownArrow);
        model.Take((ScreenAccount[])[Work with { Account = Work.Account with { Name = "Renamed" } }, Acme]);
        Assert.Matches("(?m)^> Renamed", Text(model));
        model.Take((ScreenAccount[])[Acme]);
        Assert.Matches("(?m)^> Acme", Text(model));
        model.Take((ScreenAccount[])[]);
        Assert.Null(Press(model, 'o'));
        Assert.Contains("There is no account yet.", Text(model));
    }

    [Fact]
    public void Settings_go_to_the_value_beside()
    {
        var model = Shown("""{ "Theme": "Light" }""");
        Press(model, 's');
        for (var i = 0; SettingTable.All[i].Name != "theme"; i++) Press(model, ConsoleKey.DownArrow);
        Assert.Contains("[light]", Text(model));
        Assert.Equal(new(Do.Set, Text: "theme", Value: "dark"), Press(model, ConsoleKey.RightArrow));
        Assert.Equal(new(Do.Set, Text: "theme", Value: "system"), Press(model, ConsoleKey.LeftArrow));
        Assert.Null(Press(model, ConsoleKey.Escape));
        Assert.Contains("[1 Accounts]", Text(model));
    }

    [Fact]
    public void A_setting_with_a_warning_asks_first()
    {
        var its = SettingTable.Find("keep-old-conversations")!;
        Assert.Equal(["on", "off"], its.Values.Select(v => v.Word));
        var model = Shown();
        Press(model, 's');
        for (var i = 0; SettingTable.All[i] != its; i++) Press(model, ConsoleKey.DownArrow);
        Assert.Null(Press(model, ConsoleKey.LeftArrow));
        Assert.Contains("Y yes", Text(model));
        Assert.Contains(string.Join(" ", its.Warning!.Value.Text.Split(' ').Take(4)), Text(model));
        Assert.Equal(new(Do.Set, Text: its.Name, Value: "on", IsSure: true), Press(model, 'y'));
    }

    [Fact]
    public void A_colour_is_never_the_only_sign()
    {
        var lines = Shown().Render(80, 24, Now);
        Assert.All(lines.Where(l => l.Shade is Shade.Low or Shade.Soon), l => Assert.Contains("%!", l.Text));
        Assert.Contains(lines, l => l.Shade == Shade.Low);
        Assert.Contains("\e[1;31m", ScreenView.Frame(lines, true));
        Assert.DoesNotMatch(@"\e\[(1;)?3\dm", ScreenView.Frame(lines, false));
    }
}
