using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

/// Kimi and Grok aren't updated while somebody works with them. No command is started here, and all folders are made up.
public sealed class CommandInUseTests : IDisposable
{
    private const string OpenKimi = "Kimi Code is open, such as in a terminal or as Kimi’s web page. Close it first, then update it.", OpenGrok = "Grok Build is open, such as in a terminal. Close it first, then update it.";
    private readonly ScratchFolder temp = new();
    private readonly MadeUpPrograms pc = new();

    public CommandInUseTests() => pc.Start(4000, 1, "explorer");
    public void Dispose() => temp.Dispose();

    private static CommandCopy Copy(Provider app, CommandSource source = CommandSource.Maker) => new(app, @$"C:\made up\{Apps.CliName(app)}.exe", source) { WindowsUses = true };
    private string? Why(Provider app, CommandSource source = CommandSource.Maker) => CommandInUse.Why(Copy(app, source), pc, temp.At("home"), temp.At("chosen"));

    /// Where each maker, npm and WinGet put the program, and where others have one of the same name.
    private string PlaceOf(string place, string file)
    {
        string At(params string[] parts) => temp.At([.. parts, file + ".exe"]);
        void Beside(string of, params string[] names) { Directory.CreateDirectory(Path.GetDirectoryName(of)!); foreach (var name in names) File.WriteAllText(Path.Combine(Path.GetDirectoryName(of)!, name + ".exe"), ""); }
        switch (place)
        {
            case "maker of Kimi": return At("home", ".kimi-code", "bin");
            case "account of Kimi": return At("accounts", "kimi", "work", "home", "bin");
            case "WinGet of Kimi": return At("WinGet", "Packages", "MoonshotAI.KimiCodeCLI_Microsoft.Winget.Source_8wekyb3d8bbwe");
            case "older Kimi in WinGet": return At("WinGet", "Packages", "MoonshotAI.KimiCLI_Microsoft.Winget.Source_8wekyb3d8bbwe");
            case "app of Kimi": return At("Programs", "kimi-desktop");
            case "maker of Grok": Beside(At("home", ".grok", "bin"), "grok", "agent"); return At("home", ".grok", "bin");
            case "chosen folder": Beside(At("chosen", "bin"), "grok", "agent"); return At("chosen", "bin");
            case "account of Grok": Beside(At("accounts", "grok", "work", "home", "bin"), "grok", "agent"); return At("accounts", "grok", "work", "home", "bin");
            case "WinGet of Grok": return At("WinGet", "Packages", "xAI.GrokBuild_Microsoft.Winget.Source_8wekyb3d8bbwe");
            case "npm of Grok": return At("npm", "node_modules", "@xai-official", "grok-win32-x64", "bin");
            case "pnpm of Grok": return At("pnpm", ".pnpm", "@xai-official+grok-win32-x64@1.0.116", "node_modules", "x");
            case "another grok": Beside(At("other", ".grok", "bin"), "grok"); return At("other", ".grok", "bin");
            case "a bin of others": Beside(At("tool", "bin"), "agent"); return At("tool", "bin");
            case "not said": return "";
            default: return At("elsewhere");
        }
    }

    [Theory]
    [InlineData(Provider.Kimi, "kimi", "maker of Kimi", true)]
    [InlineData(Provider.Kimi, "Kimi", "maker of Kimi", true)]
    [InlineData(Provider.Kimi, "kimi", "WinGet of Kimi", true)]
    [InlineData(Provider.Kimi, "kimi-code-2.11.1-windows-x64", "WinGet of Kimi", true)]
    [InlineData(Provider.Kimi, "kimi", "older Kimi in WinGet", false)]
    [InlineData(Provider.Kimi, "Kimi", "app of Kimi", false)]
    [InlineData(Provider.Kimi, "kimi", "elsewhere", false)]
    [InlineData(Provider.Kimi, "grok", "maker of Grok", false)]
    [InlineData(Provider.Grok, "grok", "maker of Grok", true)]
    [InlineData(Provider.Grok, "agent", "maker of Grok", true)]
    [InlineData(Provider.Grok, "gork", "maker of Grok", true)]
    [InlineData(Provider.Grok, "Agent", "chosen folder", true)]
    [InlineData(Provider.Grok, "grok", "account of Grok", true)]
    [InlineData(Provider.Grok, "agent", "account of Grok", true)]
    [InlineData(Provider.Grok, "grok", "WinGet of Grok", true)]
    [InlineData(Provider.Grok, "grok-1.0.116-windows-x86_64", "WinGet of Grok", true)]
    [InlineData(Provider.Grok, "grok", "npm of Grok", true)]
    [InlineData(Provider.Grok, "grok", "pnpm of Grok", true)]
    [InlineData(Provider.Grok, "grok", "another grok", false)]
    [InlineData(Provider.Grok, "grok-thin", "elsewhere", false)]
    [InlineData(Provider.Grok, "agent", "a bin of others", false)]
    [InlineData(Provider.Grok, "agent", "elsewhere", false)]
    [InlineData(Provider.Grok, "agent-host", "maker of Grok", false)]
    [InlineData(Provider.Grok, "kimi", "maker of Kimi", false)]
    public void A_session_is_told_by_the_file_of_the_program_whichever_copy_is_updated(Provider app, string name, string place, bool isOpen)
    {
        pc.Start(10, 1, name, facts: new(PlaceOf(place, name)));
        foreach (var source in Enum.GetValues<CommandSource>()) Assert.Equal(isOpen ? app == Provider.Kimi ? OpenKimi : OpenGrok : null, Why(app, source));
    }

    [Theory]
    [InlineData(Provider.Kimi, "kimi", "kimi upgrade")]
    [InlineData(Provider.Grok, "grok", "grok update")]
    [InlineData(Provider.Grok, "agent", "grok update")]
    [InlineData(Provider.Grok, "gork", "grok update")]
    [InlineData(Provider.Grok, "grok-1.0.116-windows-x86_64", "grok update")]
    public void Without_a_word_from_Windows_nothing_is_updated_and_the_person_can_go_on(Provider app, string name, string line)
    {
        pc.Start(10, 1, name, facts: new(PlaceOf("not said", name)));
        var title = app == Provider.Kimi ? "Kimi Code" : "Grok Build";
        Assert.Equal($"A program called {name} runs as administrator or for somebody else, and Windows doesn’t say whether it is {title}. Nothing was updated. Close it first, or, if it is something else, run this in PowerShell: {line}", Why(app));
        Assert.Null(Why(app == Provider.Kimi ? Provider.Grok : Provider.Kimi));
    }

    [Fact]
    public void An_update_waits_until_every_session_is_closed()
    {
        Assert.Null(Why(Provider.Kimi));
        foreach (var number in new[] { 10, 11 }) pc.Start(number, 1, "kimi", facts: new(PlaceOf("maker of Kimi", "kimi")));
        Assert.Equal(OpenKimi, Why(Provider.Kimi));
        pc.End(10);
        Assert.Equal(OpenKimi, Why(Provider.Kimi));
        pc.End(11);
        Assert.Null(Why(Provider.Kimi));
    }

    /// The same way as in the app, with the folders of this PC's user.
    [Fact]
    public void Nothing_is_started_beside_an_open_session()
    {
        Assert.NotNull(Commands.Updating(Copy(Provider.Kimi), "", pc));
        pc.Start(10, 1, "kimi", facts: new(Apps.OwnPlace(Provider.Kimi)));
        Assert.Equal(OpenKimi, Assert.Throws<GraftException>(() => Commands.Updating(Copy(Provider.Kimi), "", pc)).Message);
        // The others keep the question that says to close them.
        pc.Start(11, 1, "claude");
        Assert.NotNull(Commands.Updating(Copy(Provider.Claude), "", pc));
    }

    [Fact]
    public void What_OmniGraft_reads_with_is_no_session()
    {
        pc.Start(10, 1, "grok", facts: new(PlaceOf("maker of Grok", "grok")));
        pc.Readers.Add(10);
        Assert.Null(Why(Provider.Grok));
    }

    /// It can stay after the last session. Only Grok's own update tells it to start anew, and for the others its file is in use.
    [Theory]
    [InlineData("grok", "maker of Grok")]
    [InlineData("agent", "maker of Grok")]
    [InlineData("grok-1.0.116-windows-x86_64", "WinGet of Grok")]
    public void The_server_that_Grok_leaves_running_is_in_the_way_of_all_but_its_own_update(string name, string place)
    {
        pc.Start(10, 1, name, facts: new(PlaceOf(place, name)));
        pc.Words[10] = [@"C:\grok.exe", "agent", "leader", "--no-exit-on-disconnect"];
        Assert.Null(Why(Provider.Grok));
        foreach (var source in new[] { CommandSource.WinGet, CommandSource.Npm })
            Assert.Equal("Grok Build still runs in the background. Run this in a terminal first: grok leader kill. For an account that you added, use a terminal of that account. Then update it.", Why(Provider.Grok, source));
        // An open session is said first, wherever it stands in the list.
        pc.Start(11, 1, "grok", facts: new(PlaceOf(place, "grok")));
        Assert.Equal(OpenGrok, Why(Provider.Grok, CommandSource.WinGet));
        Assert.Equal(OpenGrok, Why(Provider.Grok));
    }

    [Fact]
    public void Only_the_server_itself_counts_as_one()
    {
        Assert.True(CommandInUse.IsLeader([@"C:\grok.exe", "agent", "leader", "--no-exit-on-disconnect"]));
        Assert.False(CommandInUse.IsLeader([@"C:\grok.exe", "agent", "stdio"]));
        Assert.False(CommandInUse.IsLeader([@"C:\grok.exe", "-p", "agent leader"]));
        Assert.False(CommandInUse.IsLeader(null));
    }

    [Fact]
    public void Kimi_from_npm_runs_in_Node()
    {
        pc.Start(10, 1, "node");
        Assert.Null(Why(Provider.Kimi));
        pc.OpenApps[10] = (Provider.Kimi, "");
        Assert.Equal(OpenKimi, Why(Provider.Kimi));
        Assert.Null(Why(Provider.Grok));
        // One that runs as administrator doesn't say what it is.
        pc.OpenApps.Clear();
        pc.Unclear.Add(10);
        Assert.Equal("A program called node runs as administrator or for somebody else, and Windows doesn’t say whether it is Kimi Code. Nothing was updated. Close it first, or, if it is something else, run this in PowerShell: kimi upgrade", Why(Provider.Kimi));
        Assert.Null(Why(Provider.Grok));
    }

    [Fact]
    public void Without_a_list_of_programs_nothing_is_updated()
    {
        pc.Running.Clear();
        Assert.Equal("Windows doesn’t say which programs run, so OmniGraft can’t tell whether Grok Build is open. Nothing was updated. If you know that it isn’t open, run this in PowerShell: grok update", Why(Provider.Grok));
    }
}
