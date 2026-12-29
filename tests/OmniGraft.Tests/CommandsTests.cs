using System.Diagnostics;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

[Collection(ProcessEnvironment.Name)]
public sealed class CommandsTests : IDisposable
{
    private readonly ScratchFolder _temp = new();
    private readonly Dictionary<string, string?> _before = [];

    public CommandsTests()
    {
        // Nothing of this PC may be found, or asked for its version.
        Set("LOCALAPPDATA", _temp.At("local"));
        Set("APPDATA", _temp.At("roaming"));
        Set("USERPROFILE", _temp.At("home"));
        Set("PATH", "");
    }

    private void Set(string name, string? value)
    {
        _before.TryAdd(name, Environment.GetEnvironmentVariable(name));
        Environment.SetEnvironmentVariable(name, value);
    }

    public void Dispose()
    {
        foreach (var (name, value) in _before) Environment.SetEnvironmentVariable(name, value);
        _temp.Dispose();
    }

    private IReadOnlyList<CommandCopy> Find(Provider app, params string[] folders)
    {
        var path = string.Join(';', folders);
        Set("PATH", path);
        // One for all users could be on this PC.
        return Commands.Find(app, path).Where(c => Files.IsInside(c.File, _temp.Root)).ToList();
    }

    private string Npm(string package, string version, string folder = "npm")
    {
        _temp.File("", folder, "claude");
        _temp.File("", folder, "claude.ps1");
        _temp.File($$"""{"name":"x","version":"{{version}}"}""", [folder, "node_modules", .. package.Split('/'), "package.json"]);
        return _temp.File("", folder, "claude.cmd");
    }

    [Fact]
    public void Every_copy_is_listed_with_the_one_that_Windows_uses_first()
    {
        var npm = Npm("@anthropic-ai/claude-code", "2.1.301");
        var winget = _temp.File("", "local", "Microsoft", "WinGet", "Links", "claude.exe");
        var other = _temp.File("", "tools", "claude.bat");
        // The same folder twice, once with quotes and a slash, one that doesn't exist and one that isn't whole.
        var found = Find(Provider.Claude, _temp.At("none"), _temp.At("npm"), $"\"{_temp.At("npm")}\\\"", _temp.At("tools"), "tools");
        Assert.Equal([(npm, CommandSource.Npm, true, true), (other, CommandSource.Unknown, true, false), (winget, CommandSource.WinGet, false, false)], found.Select(c => (c.File, c.Source, c.IsOnPath, c.WindowsUses)));
        Assert.Equal("2.1.301", found[0].Version);
        Assert.Equal([$"npm install -g --prefix '{_temp.At("npm")}' @anthropic-ai/claude-code@latest", null, "winget upgrade Anthropic.ClaudeCode"], found.Select(c => c.UpdateLine));
        Assert.Equal([$"npm uninstall -g --prefix '{_temp.At("npm")}' @anthropic-ai/claude-code", null, "winget uninstall Anthropic.ClaudeCode"], found.Select(c => c.RemoveLine));
        Assert.Empty(Find(Provider.Antigravity, _temp.At("npm")));
    }

    [Fact]
    public void Each_copy_of_npm_has_lines_for_its_own_folder()
    {
        // Signs that mean something to PowerShell, the curly one too.
        string[] folders = ["it's $home", "node\u2019s"];
        foreach (var folder in folders) Npm("@anthropic-ai/claude-code", "2.1.301", folder);
        var found = Find(Provider.Claude, [.. folders.Select(f => _temp.At(f))]);
        string[] quoted = [$"'{_temp.At("it''s $home")}'", $"'{_temp.At("node\u2019\u2019s")}'"];
        Assert.Equal(quoted.Select(q => $"npm uninstall -g --prefix {q} @anthropic-ai/claude-code"), found.Select(c => c.RemoveLine));
        Assert.Equal(quoted.Select(q => $"npm install -g --prefix {q} @anthropic-ai/claude-code@latest"), found.Select(c => c.UpdateLine));
        // The path never comes into the line for cmd.exe.
        Assert.All(found, c => Assert.Equal("npm install -g @anthropic-ai/claude-code@latest", c.UpdateForCmd));
    }

    [Fact]
    public void A_copy_of_npm_inside_a_Node_from_WinGet_belongs_to_npm()
    {
        var folder = Path.Combine("local", "Microsoft", "WinGet", "Packages", "OpenJS.NodeJS", "node");
        Npm("@anthropic-ai/claude-code", "2.1.301", folder);
        var other = _temp.File("", "local", "Microsoft", "WinGet", "Packages", "Anthropic.ClaudeCode", "claude.exe");
        Assert.Equal([CommandSource.Npm, CommandSource.WinGet], Find(Provider.Claude, _temp.At(folder), Path.GetDirectoryName(other)!).Select(c => c.Source));
    }

    [Theory]
    [InlineData("", 0x80000000)]
    [InlineData("MZ", 0x80000000)]
    [InlineData("MZ", 0x7FFFFFFF)]
    public void A_file_that_is_no_program_hides_no_other_copy(string start, uint position)
    {
        var bytes = new byte[200];
        System.Text.Encoding.ASCII.GetBytes(start).CopyTo(bytes, 0);
        BitConverter.GetBytes(position).CopyTo(bytes, 0x3C);
        var script = _temp.File("", "tools", "claude.cmd");
        File.WriteAllBytes(script, bytes);
        var npm = Npm("@anthropic-ai/claude-code", "2.1.301");
        Assert.Equal([(script, null), (npm, "2.1.301")], Find(Provider.Claude, _temp.At("tools"), _temp.At("npm")).Select(c => (c.File, c.Version)));
    }

    [Fact]
    public void A_copy_that_only_OmniGraft_uses_is_updated_by_its_whole_path()
    {
        var own = _temp.File("", "local", "agy", "bin", "agy.exe");
        var first = _temp.File("", "tools", "agy.exe");
        var found = Find(Provider.Antigravity, _temp.At("tools"));
        Assert.Equal([(first, CommandSource.Unknown, true, false), (own, CommandSource.Maker, false, true)], found.Select(c => (c.File, c.Source, c.WindowsUses, c.OmniGraftUses)));
        Assert.Equal($"& \"{own}\" update", found[1].UpdateLine);
        Assert.Equal("agy update", Find(Provider.Antigravity, Path.GetDirectoryName(own)!)[0].UpdateLine);
    }

    [Fact]
    public void Claude_from_npm_can_be_run_too()
    {
        Npm("@anthropic-ai/claude-code", "2.1.301");
        Assert.Null(Apps.ClaudeOfNpm(_temp.At("npm")));
        var exe = _temp.File("", "npm", "node_modules", "@anthropic-ai", "claude-code", "bin", "claude.exe");
        Assert.Equal(exe, Apps.ClaudeOfNpm(_temp.At("npm")));
    }

    [Fact]
    public void The_codex_of_the_installer_is_one_copy_with_the_version_of_its_folder()
    {
        var release = _temp.File("", "packages", "releases", "0.163.0-x86_64-pc-windows-msvc", "bin", "codex.exe");
        var shown = _temp.At("local", "Programs", "OpenAI", "Codex", "bin");
        Directory.CreateDirectory(Path.GetDirectoryName(shown)!);
        Files.CreateJunction(shown, Path.GetDirectoryName(release)!);
        _temp.File("", "local", "OpenAI", "Codex", "bin", "a1", "codex.exe");
        var copy = Assert.Single(Find(Provider.ChatGpt, shown, Path.GetDirectoryName(release)!));
        Assert.Equal((CommandSource.Maker, "0.163.0", true, true), (copy.Source, copy.Version, copy.WindowsUses, copy.OmniGraftUses));
        Assert.Equal(Commands.InstallLine(Provider.ChatGpt), copy.UpdateLine);
        Assert.Null(copy.RemoveLine);
    }

    [Fact]
    public void The_codex_inside_the_app_is_listed_only_when_OmniGraft_uses_it()
    {
        var inside = _temp.File("", "local", "OpenAI", "Codex", "bin", "a1", "codex.exe");
        var copy = Assert.Single(Find(Provider.ChatGpt));
        Assert.Equal((inside, CommandSource.App, false, true), (copy.File, copy.Source, copy.IsOnPath, copy.OmniGraftUses));
        Assert.Null(copy.UpdateLine);
        Assert.Null(copy.Version);
        Assert.Throws<GraftException>(() => Commands.Updating(copy, ""));
    }

    /// The makers' pages, seen on 24 December 2026.
    [Theory]
    [InlineData(Provider.Claude, "irm https://claude.ai/install.ps1 | iex")]
    [InlineData(Provider.ChatGpt, "powershell -ExecutionPolicy ByPass -c \"irm https://chatgpt.com/codex/install.ps1 | iex\"")]
    [InlineData(Provider.Antigravity, "irm https://antigravity.google/cli/install.ps1 | iex")]
    public void The_lines_that_install_are_the_makers_own(Provider app, string line) => Assert.Equal(line, Commands.InstallLine(app));

    [Fact]
    public void An_update_runs_exactly_that_copy_and_waits_for_a_key()
    {
        // Signs that would begin another command or be replaced, if the path were part of the line.
        var file = _temp.File("@echo ran [%~1] [%npm_config_prefix%] [%USERPROFILE%]", "a & b %PATHEXT%", "agy.cmd");
        var said = Run(Commands.Updating(new(Provider.Antigravity, file, CommandSource.Maker), Environment.SystemDirectory));
        // Only npm's own copies get a folder for npm. The PC can have one of its own.
        Assert.Contains($"ran [update] [{Environment.GetEnvironmentVariable("npm_config_prefix")}] [{_temp.At("home")}]", said);
        // What 'pause' says is in the language of Windows, but it is always there.
        Assert.True(said.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Length > 1);
    }

    [Fact]
    public void Npm_updates_the_folder_the_copy_is_in()
    {
        // Stands in for npm.
        _temp.File("@echo ran [%*] [%npm_config_prefix%]", "node", "npm.cmd");
        var copy = new CommandCopy(Provider.ChatGpt, _temp.At("other place", "codex.cmd"), CommandSource.Npm);
        Assert.Contains($"ran [install -g @openai/codex] [{_temp.At("other place")}]", Run(Commands.Updating(copy, _temp.At("node"))));
    }

    [Fact]
    public void The_line_of_Codex_reaches_PowerShell_whole()
    {
        _temp.File("@echo ran [%*]", "node", "powershell.cmd");
        var copy = new CommandCopy(Provider.ChatGpt, _temp.At("codex.exe"), CommandSource.Maker);
        // Not run: only what would be.
        Assert.Equal($"/d /s /c \"{Commands.InstallLine(Provider.ChatGpt)} & echo. & pause\"", Commands.Updating(copy, "").Arguments);
        // Between its quotes the bar is no pipe.
        Assert.Contains("| iex\"]", Run(Commands.Updating(copy, _temp.At("node"))));
    }

    [Theory]
    [InlineData(Provider.ChatGpt)]
    [InlineData(Provider.Claude)]
    [InlineData(Provider.Antigravity)]
    [InlineData(Provider.Kimi)]
    [InlineData(Provider.Grok)]
    public void An_installation_hands_PowerShell_the_line_of_the_maker(Provider app)
    {
        _temp.File("@echo ran [%*]", "node", "powershell.cmd");
        var line = Commands.InstallRuns(app);
        Assert.Contains(Commands.InstallLine(app), line);
        var start = Commands.Installing(app, _temp.At("node"));
        // What the question shows is what runs.
        Assert.Equal($"/d /s /c \"{line} & echo. & pause\"", start.Arguments);
        Assert.Contains($"ran [{line["powershell ".Length..]}]", Run(start));
    }

    private static string Run(ProcessStartInfo start)
    {
        (start.CreateNoWindow, start.RedirectStandardOutput, start.RedirectStandardInput) = (true, true, true);
        using var process = Process.Start(start)!;
        process.StandardInput.Close();
        var said = process.StandardOutput.ReadToEnd();
        Assert.True(process.WaitForExit(20_000));
        return said;
    }
}
