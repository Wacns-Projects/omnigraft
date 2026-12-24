using System.Text.Json;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

public sealed class CodexTurnTests : IDisposable
{
    private const string Session = "01a00000-0000-7000-8000-000000000001", Helper = "01a00000-0000-7000-8000-000000000002";
    private const string Escalated = "sandbox_permissions: \"require_escalated\"";
    private readonly string root = Path.Combine(Path.GetTempPath(), "og-turn-" + Guid.NewGuid().ToString("N"));
    private readonly List<string> lines = [];
    private string Home => Path.Combine(root, "home");
    private string Record(string id = Session) => Path.Combine(Home, "sessions", "2026", "12", "24", $"rollout-2026-12-24T08-00-00-{id}.jsonl");

    public CodexTurnTests() => Directory.CreateDirectory(Path.GetDirectoryName(Record())!);
    public void Dispose() => Files.DeleteTree(root);

    private void Line(string type, object payload) => lines.Add(JsonSerializer.Serialize(new { timestamp = "2026-12-24T08:00:00.000Z", type, payload }));
    private void Turn(string id = "t1", string? reviewer = "user") => Line("turn_context", new { turn_id = id, approval_policy = "on-request", approvals_reviewer = reviewer });
    private void Chosen(string? reviewer) => Line("event_msg", new { type = "thread_settings_applied", thread_id = Session, thread_settings = new { model = "m", approvals_reviewer = reviewer } });
    private void Ended(string turn = "t1") => Line("event_msg", new { type = "task_complete", turn_id = turn });
    private void Program(string code, string id = "c1") => Line("response_item", new { type = "custom_tool_call", call_id = id, name = "exec", input = code });
    private void Function(string name, object arguments, string id = "c1") => Line("response_item", new { type = "function_call", call_id = id, name, arguments = JsonSerializer.Serialize(arguments) });
    private void Output(string text, string id = "c1", bool parts = false) =>
        Line("response_item", new { type = "custom_tool_call_output", call_id = id, output = parts ? (object)new[] { new { type = "input_text", text }, new { type = "input_text", text = "{}" } } : text });

    private HookRequest Asked(string command = "echo hi", string tool = "Bash", string? record = null, string helper = "") =>
        new("h", Session, tool, JsonSerializer.SerializeToElement(new { command }), "", "", "default", "", "") { App = Provider.ChatGpt, Turn = "t1", HelperId = helper, Record = record ?? Record() };

    private async Task<string> WhyNot(HookRequest? asked = null)
    {
        File.WriteAllLines(Record(), lines);
        return await CodexTurn.WhyNotAsync(Home, asked ?? Asked(), TimeSpan.Zero, default) switch { null => "", var why when why.Contains("reviewer") => "reviewer", var why when why.Contains("didn't find") => "not found", _ => "unreadable" };
    }

    [Fact]
    public async Task A_command_and_a_patch_are_found_as_older_models_ask()
    {
        Turn();
        Function("exec_command", new { cmd = "echo \"é `$x\"\nif (1 -lt 2) { 'b' }", sandbox_permissions = "require_escalated" });
        Line("response_item", new { type = "custom_tool_call", call_id = "c2", name = "apply_patch", input = "*** Begin Patch\n*** Add File: a\n+x\n*** End Patch\n" });
        Assert.Equal("", await WhyNot(Asked("echo \"é `$x\"\nif (1 -lt 2) { 'b' }")));
        Assert.Equal("", await WhyNot(Asked("*** Begin Patch\n*** Add File: a\n+x\n*** End Patch", "apply_patch")));
        Assert.Equal("not found", await WhyNot(Asked("*** Begin Patch\n*** Add File: b\n+x\n*** End Patch", "apply_patch")));
        // Neither of them passes for the other.
        Assert.Equal("not found", await WhyNot(Asked("*** Begin Patch\n*** Add File: a\n+x\n*** End Patch")));
        Output("Chunk ID: 1\nOutput:\n");
        Assert.Equal("not found", await WhyNot(Asked("echo \"é `$x\"\nif (1 -lt 2) { 'b' }")));
    }

    [Theory]
    [InlineData("const r=await tools.exec_command({\"cmd\": \"echo \\\"a\\u00e9\\\"\\nb\", " + Escalated + "}); text(r)", "echo \"aé\"\nb", true)]
    [InlineData("// @exec: {\"yield_time_ms\": 1500}\nconst r = await tools.exec_command({cmd: `echo \"x\" `});", "echo \"x\" ", true)]
    [InlineData("await tools.exec_command({cmd: String.raw`dir C:\\new`})", "dir C:\\new", true)]
    [InlineData("const c = 'echo hi'; await Promise.all([tools.exec_command({cmd: c}), tools.exec_command({cmd: 'two'})])", "two", true)]
    [InlineData("/* it's */ await tools.exec_command({cmd: 'echo hi'})", "echo hi", true)]
    // Only a part of it, one that is filled in, one in a note, and one for another tool.
    [InlineData("await tools.exec_command({cmd: 'echo hi; del x'})", "echo hi", false)]
    [InlineData("await tools.exec_command({cmd: `echo ${name}`})", "echo ${name}", false)]
    [InlineData("await tools.exec_command({cmd: `echo ${f(\"}`\")} b`})", "echo ", false)]
    [InlineData("// 'echo hi'\nawait tools.exec_command({cmd: 'other'})", "echo hi", false)]
    [InlineData("await tools.view({path: 'echo hi'})", "echo hi", false)]
    public async Task A_command_is_found_in_the_program_of_a_newer_model(string code, string command, bool isFound)
    {
        Turn();
        Program(code);
        Assert.Equal(isFound ? "" : "not found", await WhyNot(Asked(command)));
    }

    [Fact]
    public async Task A_patch_is_found_in_a_program()
    {
        Turn();
        Program("const r=await tools.apply_patch(\"*** Begin Patch\\n*** Add File: ../a\\n+'q'\\n*** End Patch\\n\"); text(r)");
        Assert.Equal("", await WhyNot(Asked("*** Begin Patch\n*** Add File: ../a\n+'q'\n*** End Patch", "apply_patch")));
    }

    [Fact]
    public async Task A_program_that_takes_long_is_still_at_work()
    {
        Turn();
        Program("await tools.exec_command({cmd: 'one'}); await tools.exec_command({cmd: 'two'});");
        Output("Script running with cell ID 1\nWall time 30.0 seconds\nOutput:\n");
        Assert.Equal("", await WhyNot(Asked("one")));
        Function("wait", new { cell_id = "1", yield_time_ms = 1500 }, "w1");
        Output("Script running with cell ID 1\nWall time 1.5 seconds\nOutput:\n", "w1", parts: true);
        Function("wait", new { cell_id = "1" }, "w2");
        Assert.Equal("", await WhyNot(Asked("two")));
        Output("Script completed\nWall time 0.2 seconds\nOutput:\n", "w2", parts: true);
        Assert.Equal("not found", await WhyNot(Asked("two")));
    }

    [Fact]
    public async Task What_is_over_or_from_another_turn_does_not_count()
    {
        Turn("t0");
        Program("await tools.exec_command({cmd: 'echo hi'})", "c0");
        Assert.Equal("unreadable", await WhyNot());
        Turn();
        Assert.Equal("not found", await WhyNot());
        Program("await tools.exec_command({cmd: 'echo hi'})");
        Assert.Equal("", await WhyNot());
        Ended("another");
        Assert.Equal("", await WhyNot());
        Ended();
        Assert.Equal("not found", await WhyNot());
        lines.RemoveAt(lines.Count - 1);
        Output("Script completed\n", parts: true);
        Assert.Equal("not found", await WhyNot());
    }

    [Fact]
    public async Task A_call_that_is_written_down_a_moment_later_is_found()
    {
        Turn();
        File.WriteAllLines(Record(), lines);
        var asked = CodexTurn.WhyNotAsync(Home, Asked(), TimeSpan.FromMinutes(1), default);
        Assert.False(asked.IsCompleted);
        Program("await tools.exec_command({cmd: 'echo hi'})");
        File.AppendAllLines(Record(), lines[^1..]);
        Assert.Null(await asked);
    }

    [Theory]
    [InlineData("user", null, true)]
    [InlineData("auto_review", null, false)]
    [InlineData(null, null, false)]
    [InlineData("user", "user", true)]
    [InlineData("user", "auto_review", false)]
    [InlineData("user", "something new", false)]
    // It was so for a part of the turn.
    [InlineData("auto_review", "user", false)]
    public async Task An_automatic_reviewer_is_never_passed_over(string? before, string? later, bool isForPerson)
    {
        // What was so in an earlier turn doesn't matter.
        Turn("t0", "auto_review");
        Chosen("auto_review");
        Turn(reviewer: before);
        Program("await tools.exec_command({cmd: 'echo hi'})");
        if (later is not null) Chosen(later);
        Assert.Equal(isForPerson ? "" : "reviewer", await WhyNot());
        Assert.Equal(isForPerson, CodexTurn.IsForPerson(Home, Asked()));
    }

    [Fact]
    public async Task A_choice_without_a_name_or_a_broken_line_counts_as_a_reviewer()
    {
        Turn();
        Program("await tools.exec_command({cmd: 'echo hi'})");
        Assert.Equal("", await WhyNot());
        Chosen(null);
        Assert.Equal("reviewer", await WhyNot());
        lines[^1] = "{ broken";
        Assert.Equal("reviewer", await WhyNot());
    }

    [Fact]
    public async Task A_turn_that_began_far_back_is_found()
    {
        Turn();
        Program("await tools.exec_command({cmd: 'echo hi'})");
        for (var i = 0; i < 10; i++) Line("event_msg", new { type = "token_count", text = new string('x', 100_000) });
        Assert.Equal("", await WhyNot());
        // The turn is written down again, as after making the conversation shorter.
        Turn();
        Assert.Equal("", await WhyNot());
        Assert.Equal("not found", await WhyNot(Asked("echo other")));
    }

    [Fact]
    public async Task Only_the_record_of_the_one_who_asks_is_read()
    {
        Turn();
        Program("await tools.exec_command({cmd: 'echo hi'})");
        Assert.Equal("", await WhyNot());
        Assert.Equal("", await WhyNot(Asked(record: Record().ToUpperInvariant())));
        // The helper has another one, and this isn't it.
        Assert.Equal("unreadable", await WhyNot(Asked(helper: Helper)));
        File.WriteAllLines(Record(Helper), lines);
        Assert.Equal("", await WhyNot(Asked(record: Record(Helper), helper: Helper)));
        Assert.Equal("unreadable", await WhyNot(Asked(record: Record(Helper))));

        var outside = Path.Combine(root, "outside", Path.GetFileName(Record()));
        Directory.CreateDirectory(Path.GetDirectoryName(outside)!);
        File.WriteAllLines(outside, lines);
        Assert.Equal("unreadable", await WhyNot(Asked(record: outside)));
        Assert.Equal("unreadable", await WhyNot(Asked(record: Path.Combine(Home, "sessions", "..", "..", "outside", Path.GetFileName(outside)))));
        var link = Path.Combine(Home, "sessions", "link");
        Files.CreateJunction(link, Path.GetDirectoryName(outside)!);
        Assert.Equal("unreadable", await WhyNot(Asked(record: Path.Combine(link, Path.GetFileName(outside)))));
        Assert.Equal("unreadable", await WhyNot(Asked(record: "sessions.jsonl")));
        Assert.Equal("unreadable", await WhyNot(Asked(record: Record().Replace("08-00-00", "09-00-00"))));
    }

    [Fact]
    public async Task The_usual_folder_can_be_a_link()
    {
        Turn();
        Program("await tools.exec_command({cmd: 'echo hi'})");
        await WhyNot();
        var link = Path.Combine(root, "link");
        Files.CreateJunction(link, Home);
        Assert.Null(await CodexTurn.WhyNotAsync(link, Asked(), default));
    }

    [Theory]
    [InlineData("'a\\x41\\u{1F600}\\uD83D\\uDE00\\\n\\'b'", "aA\U0001F600\U0001F600'b")]
    [InlineData("`a\r\nb\\`c`", "a\nb`c")]
    [InlineData("String.raw `a\\nb\\`c`", "a\\nb\\`c")]
    [InlineData("'not closed\n'ok'", "ok")]
    [InlineData("'\\u{zz}' + 'ok'", "ok")]
    public void Texts_are_read_as_JavaScript_does(string code, string text) => Assert.Equal([text], CodexTurn.TextsIn(code));
}
