using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

public sealed class AgentClaimsTests
{
    private int next;
    private ChatStep Step(StepKind kind, string text, string name = "", string call = "") => new(kind, null, name, text, new("x", next++, 0)) { Call = call };
    private ChatStep[] Ran(string command, bool failed = false, string tool = "Bash")
    {
        var call = $"c{next}";
        return [Step(StepKind.Command, command, tool, call), Step(StepKind.Result, "", "", call) with { Failed = failed }];
    }
    private static ChatText Text(params IEnumerable<ChatStep>[] steps) => new([.. steps.SelectMany(s => s)], false);
    private ChatStep[] Asked(string text = "Please fix it.") => [Step(StepKind.Prompt, text)];
    private ChatStep[] Said(string text) => [Step(StepKind.Reply, text)];
    private static string Words(IReadOnlyList<AgentClaim> claims) => string.Join(", ", claims.Select(c => $"{c.Kind} {c.State}"));

    [Theory]
    [InlineData("All tests pass.", "Tests")]
    [InlineData("All 160 tests pass now. The total is 90.00.", "Tests")]
    [InlineData("**All tests pass**, with no errors.", "Tests")]
    [InlineData("The build succeeds and the tests are green.", "Tests Build")]
    [InlineData("Build succeeded.", "Build")]
    [InlineData("The project compiles without warnings.", "Build")]
    [InlineData("I committed the fix and pushed it.", "Commit")]
    [InlineData("Committed and pushed to main.", "Commit Push")]
    [InlineData("I've committed the changes.", "Commit")]
    [InlineData("The changes have been pushed to origin/main.", "Push")]
    // A no, a question, a plan, a condition and others' words.
    [InlineData("The tests don't pass.", "")]
    [InlineData("The tests don’t pass yet.", "")]
    [InlineData("Not all tests pass.", "")]
    [InlineData("Do the tests pass?", "")]
    [InlineData("Once the tests pass, I'll commit.", "")]
    [InlineData("If the build succeeds, the tests pass.", "")]
    [InlineData("I'll make sure the tests pass.", "")]
    [InlineData("The tests should pass now.", "")]
    [InlineData("Most tests pass.", "")]
    [InlineData("The tests pass except one.", "")]
    [InlineData("Nothing was committed.", "")]
    [InlineData("I have not pushed it.", "")]
    [InlineData("The changes are uncommitted.", "")]
    [InlineData("You said “the tests pass”.", "")]
    [InlineData("> All tests pass.", "")]
    [InlineData("```\nAll tests pass.\n```", "")]
    [InlineData("The test passes null to the cart.", "")]
    [InlineData("I pushed the value onto the stack.", "")]
    [InlineData("We are committed to quality.", "")]
    [InlineData("The tests pass in CI.", "")]
    [InlineData("", "")]
    public void Only_plain_statements_count(string reply, string kinds) => Assert.Equal(kinds, string.Join(" ", AgentClaims.SaidIn(reply).Order()));

    [Theory]
    [InlineData("npm test", false, "Tests Ran")]
    [InlineData("npm test", true, "Tests Failed")]
    [InlineData("cd shop && npm test", true, "Tests Failed")]
    [InlineData("dotnet test -c Release 2>&1 | tail -5", false, "Tests Ran")]
    // Who knows which part failed.
    [InlineData("npm test | grep failed", true, "")]
    [InlineData("npm test && git status", true, "")]
    [InlineData("npm test || echo no", false, "Tests Ran")]
    [InlineData("git fetch || npm test", false, "")]
    [InlineData("cd shop && npm test; echo done", false, "")]
    [InlineData("python -m pytest -q", false, "Tests Ran")]
    [InlineData("CI=1 timeout 60 npx vitest run", false, "Tests Ran")]
    [InlineData("& 'C:\\Program Files\\dotnet\\dotnet.exe' test", false, "Tests Ran")]
    [InlineData("npm test\ndescription: Run the tests\ntimeout: 60000", true, "Tests Failed")]
    [InlineData("cmd: npm test\nworkdir: C:\\work", true, "Tests Failed")]
    // None of these runs a test.
    [InlineData("git status", false, "Tests NotSeen")]
    [InlineData("dotnet build", false, "Tests NotSeen")]
    [InlineData("echo \"npm test\"", false, "Tests NotSeen")]
    [InlineData("dotnet test --list-tests", false, "Tests NotSeen")]
    [InlineData("git commit -m \"$(cat <<'EOF'\nnpm test\nEOF\n)\"", false, "Tests NotSeen")]
    // And these could.
    [InlineData("./check.sh", false, "")]
    [InlineData("python build.py", false, "")]
    [InlineData("npm run everything", false, "")]
    [InlineData("echo \"not closed", false, "")]
    public void Tests_that_pass_are_looked_for_in_the_commands(string command, bool failed, string found) =>
        Assert.Equal(found, Words(AgentClaims.Of(Text(Asked(), Ran(command, failed), Said("All tests pass.")))));

    [Fact]
    public void Each_statement_leads_to_its_command_or_to_what_was_said()
    {
        var (first, test, commit, reply) = (Ran("npm test", true), Ran("npm test"), Ran("git -C shop commit -m x", true), Said("All tests pass. Committed and pushed."));
        var claims = AgentClaims.Of(Text(Asked(), first, test, commit, reply));
        Assert.Equal("Tests Ran, Commit Failed, Push NotSeen", Words(claims));
        Assert.Equal([test[0], commit[0], reply[0]], claims.Select(c => c.Step));
    }

    [Fact]
    public void What_is_not_known_is_left_out()
    {
        var said = Said("All tests pass.");
        string Look(params IEnumerable<ChatStep>[] steps) => Words(AgentClaims.Of(Text(steps)));
        Assert.Equal("Tests NotSeen", Look(Asked(), said));
        // It ran in an earlier turn.
        Assert.Equal("", Look(Asked(), Ran("npm test"), Said("Done."), Asked("Do they pass?"), said));
        // A helper, a server or the person may have done it.
        Assert.Equal("", Look(Asked(), Ran("description: Run the tests", tool: "Agent"), said));
        Assert.Equal("", Look(Asked(), Ran("x: y", tool: "mcp__ci__run"), said));
        Assert.Equal("", Look(Asked(), [Step(StepKind.Note, "/test", ChatStep.Typed)], said));
        Assert.Equal("Tests NotSeen", Look(Asked(), Ran("file_path: a.cs", tool: "Read"), said));
        // No result yet, or one that isn't the last word.
        Assert.Equal("", Look(Asked(), [Step(StepKind.Command, "npm test", "Bash", "a")], said));
        Assert.Equal("", Look(Asked(), [Step(StepKind.Command, "npm test", "Bash", "a"), Step(StepKind.Result, "", "", "a") with { GoesOn = true }], said));
        // It goes on working, or nobody asked yet.
        Assert.Equal("", Look(Asked(), said, Ran("git status")));
        Assert.Equal("", Look(said));
        Assert.Equal("", Look());
        // A script after the failure may have run them again.
        Assert.Equal("", Look(Asked(), Ran("npm test", true), Ran("./check.sh"), said));
        Assert.Empty(AgentClaims.Of(Text(Asked(), said) with { StartsMidway = true }));
        Assert.Empty(AgentClaims.Of(Text(Asked(), said) with { HasGaps = true }));
        // Part of the command is missing.
        Assert.Equal("", Look(Asked(), Ran("echo").Select(s => s with { IsCut = s.Kind == StepKind.Command }), said));
    }

    /// The names that the five apps give the tool that runs a command.
    [Theory]
    [InlineData("Bash")]
    [InlineData("PowerShell")]
    [InlineData("exec_command")]
    [InlineData("shell")]
    [InlineData("run_command")]
    [InlineData("Shell")]
    [InlineData("run_terminal_command")]
    public void Every_app_is_read(string tool) => Assert.Equal("Tests Failed", Words(AgentClaims.Of(Text(Asked(), Ran("npm test", true, tool), Said("The tests pass.")))));
}
