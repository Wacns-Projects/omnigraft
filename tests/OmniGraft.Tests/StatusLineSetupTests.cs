using System.Diagnostics;
using System.Text;
using System.Text.Json;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

public sealed class StatusLineSetupTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("omnigraft-test-").FullName;
    public void Dispose() => Files.DeleteTree(root);

    /// As the tool gets it: the file, read as JSON.
    private static string CommandIn(string file)
    {
        using var all = JsonDocument.Parse(file);
        var line = all.RootElement.GetProperty("statusLine");
        Assert.Equal("command", line.GetProperty("type").GetString());
        return line.GetProperty("command").GetString()!;
    }

    private async Task<string> Run(string program, string arguments)
    {
        using var process = Process.Start(new ProcessStartInfo(program, arguments) { CreateNoWindow = true, WorkingDirectory = root, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true })!;
        var (said, error) = (process.StandardOutput.ReadToEndAsync(), process.StandardError.ReadToEndAsync());
        try
        {
            await process.StandardInput.WriteAsync("other\nstatusline came\n");
            process.StandardInput.Close();
        }
        catch (IOException) { } // It ended before it read anything, and what it said tells why.
        await process.WaitForExitAsync();
        return (await said).Trim() + (await error).Trim();
    }

    /// As programs put one argument on the command line, with a backslash before each quote.
    private static string Argument(string text) => $"\"{text.Replace("\"", "\\\"")}\"";

    /// A program that says every line of its input with its argument in it stands for omnigraft.exe.
    [Theory]
    [InlineData("plain")]
    [InlineData("a b")]
    [InlineData("a  b & (c) ^d!")]
    [InlineData("it's, x;y=z")]
    [InlineData("Zoë Ünal")]
    [InlineData("日本 語")]
    [InlineData("%OS% 100% x")]
    [InlineData("a@b +~[x]{y}`$z #")]
    public async Task The_shell_of_each_tool_starts_OmniGraft_in_any_folder(string name)
    {
        var folder = Directory.CreateDirectory(Path.Combine(root, name, "cli")).FullName;
        var program = Path.Combine(folder, "omnigraft.exe");
        File.Copy(Path.Combine(Environment.SystemDirectory, "findstr.exe"), program);

        var agy = CommandIn(StatusLineSetup.Lines(Assert.Single(StatusLineSetup.Commands(Provider.Antigravity, program, false)).Text, StatusLineState.NoFile));
        Assert.DoesNotContain('"', agy);
        foreach (var way in new[] { $"/c {Argument(agy)}", $"/c {agy}", $"/d /s /c \"{agy}\"" }) Assert.Equal("statusline came", await Run("cmd.exe", way));

        var claude = StatusLineSetup.Commands(Provider.Claude, program, true);
        string For(string when) => CommandIn(StatusLineSetup.Lines((claude.FirstOrDefault(c => c.When.StartsWith(when, StringComparison.Ordinal)) ?? claude[0]).Text, StatusLineState.NoFile));
        Assert.Equal("statusline came", await Run("powershell.exe", "-NoProfile -NonInteractive -EncodedCommand " + Convert.ToBase64String(Encoding.Unicode.GetBytes(For("Without")))));
        var bash = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Git", "bin", "bash.exe");
        if (File.Exists(bash)) Assert.Equal("statusline came", await Run(bash, "-c " + Argument(For("With Git"))));
    }

    /// Every two of the signs that mean something to cmd beside each other, within a name and at its end, and all of them in one.
    [Fact]
    public async Task No_part_of_a_folder_is_a_command_for_agy()
    {
        const string signs = "%&()^ ";
        var pairs = signs.SelectMany(a => signs.Select(b => $"{a}{b}")).ToList();
        // Windows takes a space off the end of a name.
        var names = pairs.Select(p => $"R{p}D").Concat(pairs.Where(p => p[1] != ' ').Select(p => $"R{p}")).Concat(signs.Trim().Select(s => $"R{s}"))
            .Concat(["R" + string.Concat(pairs) + "D", "%OS%&D", "%OS%(x)%OS%", "%OS%^%OS%", "%%OS%%"])
            // As it is installed, the program is some folders further down.
            .Concat(signs.Trim().Select(s => @$"R{s}\cli")).Concat([@"R%&\cli", @"%OS%\cli", @"R%\R%\cli", "R,;=!D"]).ToList();
        var wrong = new List<string>();
        foreach (var name in names)
        {
            var program = Path.Combine(Directory.CreateDirectory(Path.Combine(root, name)).FullName, "omnigraft.exe");
            File.Copy(Path.Combine(Environment.SystemDirectory, "findstr.exe"), program);
            var agy = Assert.Single(StatusLineSetup.Commands(Provider.Antigravity, program, false)).Text;
            var said = await Task.WhenAll(new[] { $"/c {Argument(agy)}", $"/c {agy}", $"/d /s /c \"{agy}\"" }.Select(way => Run("cmd.exe", way)));
            wrong.AddRange(said.Where(s => s != "statusline came").Select(s => $"{name}: {s}"));
        }
        Assert.Empty(wrong);
    }

    [Fact]
    public void There_is_no_way_for_agy_into_a_folder_of_the_network()
    {
        Assert.Empty(StatusLineSetup.Commands(Provider.Antigravity, @"\\server\a b\omnigraft.exe", false));
        Assert.Equal(2, StatusLineSetup.Commands(Provider.Claude, @"\\server\a b\omnigraft.exe", false).Count);
        Assert.Null(StatusLineSetup.Of(Account.Default(Provider.ChatGpt), "x", new(), false, DateTimeOffset.UtcNow));
    }

    [Theory]
    [InlineData(Provider.Claude)]
    [InlineData(Provider.Antigravity)]
    public void The_lines_fit_what_the_file_has_already(Provider app)
    {
        const string program = @"C:\Users\Zoë Ünal\omnigraft.exe";
        var account = new Account { Provider = app, Name = "work", HomeDir = root, DataDir = root };
        var file = StatusLineSetup.FileOf(account)!;
        Assert.StartsWith(root, file);
        StatusLineSetup Look(string? text)
        {
            if (text is not null) { Directory.CreateDirectory(Path.GetDirectoryName(file)!); File.WriteAllText(file, text); }
            var setup = StatusLineSetup.Of(account, program, new(), true, DateTimeOffset.UtcNow)!;
            // It is only read.
            Assert.Equal(text?.TrimStart('\uFEFF'), File.Exists(file) ? File.ReadAllText(file) : null);
            return setup;
        }
        var wanted = StatusLineSetup.Commands(app, program, true)[0].Text;

        var none = Look(null);
        Assert.Equal((StatusLineState.NoFile, wanted), (none.State, CommandIn(none.Texts[0].Text)));
        foreach (var blank in new[] { "", "\n", " \r\n\t", "\uFEFF", "\uFEFF\r\n", "{}", " { } " }) Assert.Equal((StatusLineState.Blank, wanted), (Look(blank).State, CommandIn(Look(blank).Texts[0].Text)));

        // Right after the first brace.
        const string others = """{"model":"made-up","padding":[1]}""";
        var some = Look(others);
        Assert.Equal(StatusLineState.None, some.State);
        Assert.Equal(wanted, CommandIn("{" + some.Texts[0].Text + others[1..]));

        // In place of the one that is there.
        const string another = """{"a":1,"statusLine":{"type":"command","command":"mine.sh"},"b":2}""";
        var other = Look(another);
        Assert.Equal(StatusLineState.Other, other.State);
        Assert.Equal(wanted, CommandIn(another.Replace("""  "statusLine":{"type":"command","command":"mine.sh"}""".Trim(), other.Texts[0].Text)));

        foreach (var text in other.Texts) Assert.Equal(StatusLineState.Ours, Look("{" + text.Text + "}").State);
        Assert.Equal(StatusLineState.Moved, Look("""{"statusLine":{"type":"command","command":"C:/old/omnigraft.exe statusline"}}""").State);
        foreach (var strange in new[] { """{"statusLine":null}""", """{"statusLine":true}""", """{"statusLine":{"command":5}}""" }) Assert.Equal(StatusLineState.Other, Look(strange).State);
        foreach (var bad in new[] { "{", "[]", """{"a":1,}""", "// no\n{}" }) Assert.Equal(StatusLineState.Unreadable, Look(bad).State);

        Assert.Equal(app == Provider.Claude, Look("""{"disableAllHooks":true}""").Blocked is not null);
        Assert.Equal(app == Provider.Antigravity, Look("""{"statusLine":{"command":"x","enabled":false}}""").Blocked is not null);
    }

    [Fact]
    public void The_example_is_made_like_the_real_line()
    {
        var now = new DateTimeOffset(new DateTime(2026, 12, 23, 12, 0, 0, DateTimeKind.Local));
        Assert.Matches(@"^5-hour 64% left, .+ \| Weekly 71% left, .+ \| \$1\.84 at API prices$", StatusLine.Example(Provider.Claude, new(), now));
        Assert.Matches(@"^Gemini 5-hour 64% left, .+ \| Gemini weekly 71% left, .+ \| \$0\.42 at API prices$", StatusLine.Example(Provider.Antigravity, new(), now));
    }
}
