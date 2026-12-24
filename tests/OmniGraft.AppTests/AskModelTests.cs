using System.Text.Json;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

public sealed class AskModelTests
{
    internal static HookRequest Request(string tool, object input, string helper = "", string server = "", string source = "", string session = "s-1", string home = "") =>
        new(home, session, tool, JsonSerializer.SerializeToElement(input), @"C:\work", helper, "default", server, source);
    private static AskModel Made(string tool, object input) => AskModel.Of(Request(tool, input), "work")!;
    private static AskModel Ready(string tool, object input)
    {
        var model = Made(tool, input);
        model.Unlock();
        model.SeenAll();
        return model;
    }
    private static HookAnswer Answer(AskModel model) { Assert.True(model.Answered.IsCompletedSuccessfully); return model.Answered.Result; }
    private static object Ask(params object[] questions) => new { questions };
    private static object One(string question, bool several, params string[] labels) => new { question, multiSelect = several, options = labels.Select(label => new { label, description = "" }) };

    [Fact]
    public void Nothing_is_allowed_before_all_was_seen_and_a_moment_has_passed()
    {
        var model = Made("Bash", new { command = "dir" });
        model.Allow();
        model.Deny();
        model.SeenAll();
        model.Allow();
        Assert.False(model.Answered.IsCompleted);
        model = Made("Bash", new { command = "dir" });
        model.Unlock();
        Assert.False(model.CanAllow);
        Assert.Contains("Scroll", model.Hint);
        model.Allow();
        Assert.False(model.Answered.IsCompleted);
        model.SeenAll();
        model.Allow();
        Assert.Equal(new HookAnswer(HookDecision.Allow), Answer(model));
        // The first answer stays.
        model.Deny();
        model.HandBack();
        Assert.Equal(HookDecision.Allow, Answer(model).Do);
    }

    [Fact]
    public void Denying_needs_no_reading_and_closing_is_no_answer()
    {
        var model = Made("Bash", new { command = "dir" });
        model.Unlock();
        model.Deny();
        Assert.Equal(HookDecision.Deny, Answer(model).Do);
        model = Made("Bash", new { command = "dir" });
        model.HandBack();
        Assert.Equal(HookAnswer.None, Answer(model));
    }

    [Fact]
    public void Every_part_of_the_request_is_shown()
    {
        var model = Made("Edit", new { file_path = @"C:\a.txt", replace_all = true, more = new { deep = "<b>\u202E" }, empty = "" });
        Assert.Equal(["file_path", "replace_all", "more", "empty"], model.Fields.Select(f => f.Name));
        Assert.Equal([@"C:\a.txt", "true"], model.Fields.Take(2).Select(f => f.Text));
        Assert.Contains("<b>", model.Fields[2].Text);
        Assert.DoesNotContain('\u202E', model.Fields[2].Text);
    }

    [Theory]
    [InlineData("a\u202Eb", "a⟨U+202E⟩b")]
    [InlineData("a\u200Bb\u00A0c", "a⟨U+200B⟩b⟨U+00A0⟩c")]
    [InlineData("a\u3164b\uFFA0", "a⟨U+3164⟩b⟨U+FFA0⟩")]
    [InlineData("a\rb\u001Bc\u2028", "a⟨U+000D⟩b⟨U+001B⟩c⟨U+2028⟩")]
    [InlineData("x\U000E0041", "x⟨U+E0041⟩")]
    [InlineData("a\r\nb", "a\nb")]
    [InlineData("a\n\n\nb", "a\n\n\nb")]
    [InlineData("a\n\n\n\n \n\t\nb", "a\n⟨5 empty lines⟩\nb")]
    [InlineData("é 日本 👍 ع", "é 日本 👍 ع")]
    public void What_cannot_be_seen_is_named(string text, string shown) => Assert.Equal(shown, AskModel.Marked(text));

    [Fact]
    public void A_command_cannot_hide_behind_a_gap()
    {
        Assert.Equal("dir⟨300 spaces⟩& del x", AskModel.Marked("dir" + new string(' ', 300) + "& del x"));
        Assert.Equal("dir⟨200 spaces and tabs⟩x", AskModel.Marked("dir" + new string('\t', 50) + "x"));
        Assert.Equal("a" + new string(' ', 20) + "b", AskModel.Marked("a" + new string(' ', 20) + "b"));
        // A sketch keeps its shape.
        Assert.Equal("|" + new string(' ', 30) + "|", AskModel.Marked("|" + new string(' ', 30) + "|", gap: 200));
    }

    [Fact]
    public void Names_stay_on_one_line_and_short()
    {
        Assert.Equal("Bash⏎Account: other", AskModel.Marked("Bash\nAccount: other", 100));
        Assert.Equal(100, AskModel.Marked(new string('x', 500), 100).Length);
        var cut = AskModel.Marked(string.Concat(Enumerable.Repeat("👍", 100)), 50);
        Assert.False(char.IsHighSurrogate(cut[^2]));
    }

    [Fact]
    public void What_nobody_could_read_can_only_be_denied_or_handed_back()
    {
        var model = Ready("Write", new { content = new string('x', AskModel.Longest + 1) });
        Assert.False(model.CanAllow);
        Assert.Empty(model.Fields);
        Assert.Contains("too long", model.Hint);
        model.Allow();
        Assert.False(model.Answered.IsCompleted);
        model.Deny();
        Assert.Equal(HookDecision.Deny, Answer(model).Do);
    }

    [Fact]
    public void The_origin_and_files_with_secrets_are_said()
    {
        var model = AskModel.Of(Request("mcp__mail__send", new { to = "a" }, "Explore", "mail", "user settings"), "work")!;
        Assert.Contains("“mail”", model.ServerLine);
        Assert.Contains("user settings", model.ServerLine);
        Assert.Contains("“Explore”", model.HelperLine);
        Assert.Contains("doesn’t say where", Made("mcp__mail__send", new { to = "a" }).ServerLine);
        Assert.Equal("", Made("Bash", new { command = "dir" }).ServerLine);
        Assert.Contains(".env", Made("Bash", new { command = "type .env" }).SecretLine);
        Assert.Equal("", Made("Bash", new { command = "dir" }).SecretLine);
    }

    [Fact]
    public void Each_question_needs_an_answer()
    {
        var model = Ready("AskUserQuestion", Ask(One("Which color?", false, "Red", "Blue"), One("Which sizes?", true, "S", "M", "L")));
        Assert.False(model.HasDeny);
        Assert.False(model.CanAllow);
        model.Questions[0].Options[0].IsChosen = true;
        model.Questions[0].Options[1].IsChosen = true;
        Assert.False(model.Questions[0].Options[0].IsChosen);
        Assert.False(model.CanAllow);
        Assert.Contains("each question", model.Hint);
        model.Questions[1].Options[2].IsChosen = true;
        model.Questions[1].Options[0].IsChosen = true;
        Assert.True(model.CanAllow);
        model.Deny();
        Assert.False(model.Answered.IsCompleted);
        model.Allow();
        Assert.Equal(new Dictionary<string, string> { ["Which color?"] = "Blue", ["Which sizes?"] = "S, L" }, Answer(model).Answers!);
    }

    public static TheoryData<string> Unclear => new(
        "{}", """{"questions":[]}""", """{"questions":"x"}""", """{"questions":["x"]}""", """{"questions":[{"question":"a"}]}""", """{"questions":[{"question":"a","options":[]}]}""",
        """{"questions":[{"question":" ","options":[{"label":"x"}]}]}""", """{"questions":[{"question":"a","options":[{"label":""}]}]}""",
        """{"questions":[{"question":"a","options":[{"label":"x"},{"label":"x"}]}]}""",
        """{"questions":[{"question":"a","options":[{"label":"x"}]},{"question":"a","options":[{"label":"y"}]}]}""");

    [Theory]
    [MemberData(nameof(Unclear))]
    public void Questions_that_cannot_be_answered_faithfully_are_not_shown(string input) =>
        Assert.Null(AskModel.Of(Request("AskUserQuestion", JsonDocument.Parse(input).RootElement), "work"));

    [Fact]
    public void A_plan_is_approved_only_as_it_was_shown()
    {
        Assert.Null(AskModel.Of(Request("ExitPlanMode", new { }), "work"));
        Assert.Null(AskModel.Of(Request("ExitPlanMode", new { plan = " " }), "work"));
        var folder = Directory.CreateTempSubdirectory("omnigraft-test-").FullName;
        try
        {
            var file = Path.Combine(folder, "plan.md");
            HookDecision Approved(string path)
            {
                var model = Ready("ExitPlanMode", new { plan = "1. Look\n2. Write", planFilePath = path });
                model.Allow();
                return Answer(model).Do;
            }
            Assert.Equal(HookDecision.None, Approved(file));
            File.WriteAllText(file, "1. Look\r\n2. Write\r\n");
            Assert.Equal(HookDecision.Allow, Approved(file));
            File.WriteAllText(file, "1. Look\n2. Delete");
            Assert.Equal(HookDecision.None, Approved(file));
            Assert.Equal(HookDecision.None, Approved("plan.md"));
            Assert.Equal(HookDecision.None, Approved(@"\\other\share\plan.md"));
            Assert.Equal(HookDecision.None, Approved("//other/share/plan.md"));
        }
        finally { Directory.Delete(folder, true); }
        var refused = Ready("ExitPlanMode", new { plan = "x" });
        refused.Feedback = " Use SQLite ";
        refused.Deny();
        Assert.Equal(HookDecision.Deny, Answer(refused).Do);
        Assert.EndsWith("Use SQLite", Answer(refused).Say);
    }

    [Fact]
    public void A_wish_for_the_plan_is_never_dropped()
    {
        var model = Ready("ExitPlanMode", new { plan = "x" });
        Assert.True(model.CanAllow);
        model.Feedback = "Add tests";
        Assert.False(model.CanAllow);
        Assert.Contains("Keep planning", model.Hint);
        model.Allow();
        Assert.False(model.Answered.IsCompleted);
        model.Feedback = " ";
        Assert.True(model.CanAllow);
    }

    [Fact]
    public void What_tells_the_options_apart_is_shown()
    {
        var model = Ready("AskUserQuestion", new { questions = new[] { new { question = "Which layout?", header = "Layout", options = new[] { new { label = "A", preview = "[x]\u202E" }, new { label = "B", preview = "[ ]" } } } } });
        Assert.Equal("Layout", model.Questions[0].Header);
        Assert.Equal(["[x]⟨U+202E⟩", "[ ]"], model.Questions[0].Options.Select(o => o.Preview));
        Assert.Null(AskModel.Of(Request("AskUserQuestion", new { questions = new[] { new { question = "a", options = new[] { new { label = "A", preview = new string('x', AskModel.Longest) } } } } }), "work"));
    }
}
