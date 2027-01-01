using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

public sealed class TabCompletionTests : IDisposable
{
    private readonly ScratchFolder temp = new();
    public void Dispose() => temp.Dispose();

    private static readonly IReadOnlyList<Completion.Form> Forms = Completion.Forms(Help.Text);

    private AccountStore Store()
    {
        var store = new AccountStore(temp.At("store"));
        foreach (var name in new[] { "work", "Web-shop", "1st" }) store.Add(Provider.Claude, name);
        store.Add(Provider.ChatGpt, "client");
        return store;
    }

    private void Hide(string value) => temp.File($$"""{"HideNames":{{value}}}""", "store", "settings.json");

    /// What is offered for a line as it is typed so far.
    private string Offered(string line)
    {
        var typed = TabCompletion.Read(line, line.Length, isBash: false);
        Assert.True(typed.IsCertain);
        var offers = Completion.After(Forms, [.. typed.Words.Skip(1)], typed.Last, withTags => TabCompletion.Accounts(temp.At("store"), withTags));
        return string.Join(' ', offers.All.Select(o => o.Text)) + (offers.IsFile ? " FILES" : "");
    }

    private static string Source(string name, [CallerFilePath] string here = "") => File.ReadAllText(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src", "OmniGraft.Cli", name));

    [Fact]
    public void Every_command_and_option_of_the_program_is_offered_and_no_other()
    {
        var program = Source("Program.cs");
        var switched = Regex.Match(program, @"switch \(command\)\s*\{(.*?)\n        default:", RegexOptions.Singleline).Groups[1].Value;
        var cases = Regex.Matches(switched, @"case ""([a-z]+)"":(.*?)(?=\n        case |\z)", RegexOptions.Singleline).ToDictionary(m => m.Groups[1].Value, m => m.Groups[2].Value);
        Assert.True(cases.Count > 25);
        // One written in another way would be missed here. Only the version is, below.
        Assert.Equal(cases.Count + 1, Regex.Matches(switched, @"^ {0,8}case ", RegexOptions.Multiline).Count);
        cases["resume"] += Regex.Match(Source("RunCommands.cs"), @"static int Resume\(.*?\n    \}", RegexOptions.Singleline).Value;
        static string Options(IEnumerable<string> all) => string.Join(' ', all.Distinct().Order(StringComparer.Ordinal));
        // "run", "with" and "temp" stand before the others, as what follows it isn't ours. The version has other spellings too.
        Assert.Equal(Options(cases.Keys.Concat(["run", "with", "temp", "help", "--version"])), Options(Forms.Select(f => f.Command)));
        foreach (var (command, code) in cases)
            Assert.Equal(command + ": " + Options(Regex.Matches(code, @"""(--[a-z-]+)""").Select(m => m.Groups[1].Value)),
                command + ": " + Options(Forms.Where(f => f.Command == command).SelectMany(f => f.Options).Select(o => o.Name)));
    }

    [Fact]
    public void Every_line_of_the_help_is_understood()
    {
        var lines = Help.Text.Split('\n').Select(l => l.TrimEnd()).SkipWhile(l => !l.StartsWith("Usage:")).TakeWhile(l => !l.StartsWith("<app>")).ToList();
        Assert.Equal(lines.Count(l => Regex.IsMatch(l, @"^ {2}\S")), Forms.Count);
        // Every other line is a heading, an option or goes on with an explanation.
        Assert.All(lines.Where(l => l.StartsWith(' ')), l => Assert.Matches(@"^( {2}[a-z-]| {6}--[a-z]| {37}\S)", l));
        Assert.Equal(lines.Sum(l => Regex.Match(l, @"^ {2,6}\S.*?(?= {2,}\S|$)") is { Success: true } m ? Regex.Matches(m.Value, @"--[a-z][a-z-]*").Count : 0),
            Forms.Sum(f => f.Options.Count) + Forms.Count(f => f.Command.StartsWith("--")));
        // A new kind of place needs a thought in Completion.After: whether something can be offered there.
        string[] known = ["", "app", "name", "other", "removed", "old", "new", "file", "folder", "tags", "text", "word", "id", "link", "percent", "limit", "minutes", "date", "model", "setting", "value", "region", "number", "service", "level"];
        Assert.Empty(Forms.SelectMany(f => f.Slots.Select(s => s.Kind).Concat(f.Options.Select(o => o.Kind ?? ""))).Except(known));
    }

    [Theory]
    [InlineData("omnigraft op", "open")]
    [InlineData("omnigraft RE", "rename remove restore resume resets")]
    [InlineData("omnigraft -", "--version")]
    [InlineData("omnigraft compl", "completion")]
    [InlineData("omnigraft nothing ", "")]
    [InlineData("omnigraft list ", "--json")]
    [InlineData("omnigraft list --json ", "")]
    [InlineData("omnigraft do", "doctor")]
    [InlineData("omnigraft doctor ", "--names")]
    [InlineData("omnigraft doctor --names ", "")]
    [InlineData("omnigraft open ", "claude chatgpt antigravity kimi grok")]
    [InlineData("omnigraft open c", "claude chatgpt")]
    [InlineData("omnigraft open co", "codex")]
    [InlineData("omnigraft open ag", "agy")]
    [InlineData("omnigraft open claude ", "default work Web-shop 1st")]
    [InlineData("omnigraft open claude w", "work Web-shop")]
    [InlineData("omnigraft open codex ", "default client")]
    [InlineData("omnigraft open agy ", "default")]
    [InlineData("omnigraft open claude work ", "")]
    [InlineData("omnigraft close claude work ", "--quit")]
    // A new name can't be one that is there.
    [InlineData("omnigraft add claude ", "")]
    [InlineData("omnigraft rename claude ", "work Web-shop 1st")]
    [InlineData("omnigraft rename claude work ", "")]
    // Kimi isn't here, as the command only answers that it can't read its limits yet.
    [InlineData("omnigraft usage ", "claude chatgpt antigravity grok --json --watch --every")]
    [InlineData("omnigraft usage --watch --every ", "")]
    [InlineData("omnigraft usage --watch --every 5 claude w", "work Web-shop")]
    [InlineData("omnigraft move claude work --before ", "default Web-shop 1st")]
    [InlineData("omnigraft resume claude work 123 --as d", "default")]
    [InlineData("omnigraft run ", "claude chatgpt antigravity kimi grok")]
    [InlineData("omnigraft run claude ", "default work Web-shop 1st")]
    [InlineData("omnigraft with Example ", "claude chatgpt kimi grok")]
    [InlineData("omnigraft with Example claude w", "work Web-shop")]
    [InlineData("omnigraft service claude work ", "--off")]
    [InlineData("omnigraft run claude -", " FILES")]
    [InlineData("omnigraft run claude work ", " FILES")]
    [InlineData("omnigraft run claude -- w", " FILES")]
    [InlineData("omnigraft import ", "claude-graft codex-switcher other-tools FILES")]
    [InlineData("omnigraft import claude-graft ", "")]
    [InlineData("omnigraft import codex-switcher ", "--with-logins")]
    [InlineData("omnigraft import a.omnigraft ", "--yes")]
    [InlineData("omnigraft export ", " FILES")]
    [InlineData("omnigraft export a claude ", "work Web-shop 1st --with-logins")]
    [InlineData("omnigraft hooks ", "remove")]
    [InlineData("omnigraft alias ", "claude chatgpt antigravity kimi grok omnigraft --json")]
    [InlineData("omnigraft alias omnigraft ", "--yes --remove")]
    [InlineData("omnigraft project claude --remove ", " FILES")]
    [InlineData("omnigraft tokens --model x --", "--today --week --month --from --to --model --project --by-model --by-project --by-day --json --csv --out")]
    [InlineData("omnigraft tokens --json --j", "")]
    // The command that unties a folder, with the name taken for a folder, would do the opposite.
    [InlineData("omnigraft project claude ", "default work Web-shop 1st --remove")]
    [InlineData("omnigraft project claude work ", " FILES")]
    [InlineData("omnigraft project claude work --", "")]
    [InlineData("omnigraft alias claude work ", "--remove")]
    [InlineData("omnigraft alias claude work claude-work --", "--yes")]
    // What would be refused together.
    [InlineData("omnigraft alias omnigraft --yes ", "")]
    [InlineData("omnigraft tags claude work --clear ", "")]
    [InlineData("omnigraft tags claude work x --", "--add --remove")]
    [InlineData("omnigraft note claude work x --", "")]
    [InlineData("omnigraft move claude work --before Web-shop --", "")]
    [InlineData("omnigraft move claude WORK --before ", "default Web-shop 1st")]
    [InlineData("omnigraft resume claude work 1 ", "--copy --as")]
    [InlineData("omnigraft resume claude work 1 --copy ", "")]
    [InlineData("omnigraft resume claude work 1 --as 1st --", "")]
    [InlineData("omnigraft resume claude work --", "--copy")]
    [InlineData("omnigraft resume codex client 1 ", "--copy")]
    [InlineData("omnigraft resume agy default 1 ", "")]
    [InlineData("omnigraft resume ", "claude chatgpt antigravity kimi grok")]
    [InlineData("omnigraft chat ", "claude chatgpt antigravity kimi grok")]
    [InlineData("omnigraft secrets ", "claude chatgpt antigravity kimi grok --json")]
    [InlineData("omnigraft usage --json --", "")]
    [InlineData("omnigraft usage --watch --", "--every")]
    [InlineData("omnigraft tokens --today --", "--model --project --by-model --by-project --by-day --json --csv --out")]
    [InlineData("omnigraft tokens --from 2026-01-01 --csv --", "--to --model --project --out")]
    [InlineData("omnigraft tokens --by-day --json --", "--today --week --month --from --to --model --project")]
    [InlineData("omnigraft login claude work --", "")]
    [InlineData("omnigraft login kimi x --", "--region")]
    [InlineData("omnigraft login kimi x --region ", "global mainland-cn")]
    [InlineData("omnigraft add kimi x --", "--folder")]
    [InlineData("omnigraft add kimi x --folder ", " FILES")]
    [InlineData("omnigraft add claude x --", "--folder")]
    [InlineData("omnigraft completion ", "powershell bash")]
    [InlineData("dir; omnigraft open claude w", "work Web-shop")]
    [InlineData("omnigraft tags claude work client,berlin ", "--add --remove")]
    public void Tab_offers_what_the_command_takes_there(string line, string offered)
    {
        Store();
        Assert.Equal(offered, Offered(line));
    }

    [Fact]
    public void The_tokens_of_every_app_can_be_asked_for()
    {
        Store().Add(Provider.Grok, "moon");
        Assert.Equal("claude chatgpt antigravity kimi grok", string.Join(' ', Offered("omnigraft tokens ").Split(' ').Where(w => !w.StartsWith('-'))));
        Assert.Contains("moon", Offered("omnigraft tokens grok "));
    }

    /// By what OmniGraft can do with an app, so that the app is offered as soon as it can do more.
    [Fact]
    public void An_app_is_offered_only_where_the_command_can_do_something_with_it()
    {
        var store = Store();
        foreach (var app in new[] { Provider.Kimi, Provider.Grok }) store.Add(app, "moon");
        foreach (var (commands, can) in new (string, Func<Provider, bool>)[]
        {
            ("close", AppParts.HasDesktop), ("web", AppParts.HasPage), ("usage limits check", AppParts.HasLimits), ("tokens", AppParts.HasTokens), ("resume chat", AppParts.HasConversations),
            ("open run login status shortcut project alias tags note move rename remove add", _ => true),
        })
            foreach (var command in commands.Split(' '))
                foreach (var app in Enum.GetValues<Provider>())
                {
                    var key = Providers.Key(app);
                    Assert.Equal((command, can(app) ? key : ""), (command, Offered($"omnigraft {command} {key}")));
                    // Behind an app that was typed anyway, neither its accounts nor options.
                    if (!can(app)) Assert.Equal((command, ""), (command, Offered($"omnigraft {command} {key} ") + Offered($"omnigraft {command} {key} moon ")));
                    else if (command is not ("add" or "status" or "chat") && app is Provider.Kimi or Provider.Grok) Assert.Contains("moon", Offered($"omnigraft {command} {key} "));
                }
    }

    [Fact]
    public void A_folder_that_is_only_read_is_offered_where_it_can_be_used()
    {
        temp.File(JsonSerializer.Serialize(new[] { new { Provider = "Claude", Name = "tool", LimitsOnly = true } }), "store", "accounts.json");
        Assert.Equal("default tool --json --watch --every", Offered("omnigraft usage claude "));
        Assert.Equal("default", Offered("omnigraft open claude "));
        Assert.Equal("default", Offered("omnigraft resume claude work 1 --as "));
        Assert.Equal("default tool", Offered("omnigraft move claude work --before "));
        Assert.Equal("--yes", Offered("omnigraft remove claude TOOL "));
        Assert.Equal("--delete-data --for-good --yes", Offered("omnigraft remove claude work "));
    }

    /// The command never deletes a folder that the person made.
    [Fact]
    public void Deleting_the_files_is_not_offered_for_a_folder_of_ones_own()
    {
        var store = Store();
        store.Add(Provider.Kimi, "ours");
        temp.File("", "mine", "tui.toml");
        store.UseFolder(Provider.Kimi, "side", temp.At("mine"));
        Assert.Equal("--yes", Offered("omnigraft remove kimi SIDE "));
        Assert.Equal("--delete-data --for-good --yes", Offered("omnigraft remove kimi ours "));
        // All else is, as with any other.
        foreach (var command in new[] { "open", "run", "login", "remove" }) Assert.Contains("side", Offered($"omnigraft {command} kimi "));
    }

    [Fact]
    public void Tags_are_those_of_all_accounts_and_only_its_own_to_take_away()
    {
        var store = Store();
        store.ChangeTags(Provider.Claude, "work", _ => ["Berlin", "a b"]);
        store.ChangeTags(Provider.ChatGpt, "client", _ => ["Rome", "-20%"]);
        store.ChangeTags(Provider.Claude, "default", _ => ["own", "second"]);
        Assert.Equal("a b Berlin own Rome second --add --remove --clear", Offered("omnigraft tags chatgpt client "));
        Assert.Equal("Rome", Offered("omnigraft tags codex client --remove "));
        Assert.Equal("own second", Offered("omnigraft tags claude default --remove "));
        Assert.Equal("a b", Offered("omnigraft tags claude work 'a "));
    }

    [Theory]
    [InlineData("true")]
    // Not known, so nothing is shown.
    [InlineData("\"yes\"")]
    [InlineData("tru")]
    public void Hidden_names_are_not_offered(string value)
    {
        Store().ChangeTags(Provider.Claude, "work", _ => ["Berlin"]);
        Hide(value);
        Assert.Equal("default", Offered("omnigraft open claude "));
        Assert.Equal("", Offered("omnigraft open claude w"));
        Assert.Equal("--add --remove --clear", Offered("omnigraft tags claude work "));
        Assert.Equal("list linux login limits", Offered("omnigraft l"));
        Hide("false");
        Assert.Equal("default work Web-shop 1st", Offered("omnigraft open claude "));
    }

    [Fact]
    public void A_file_that_another_program_holds_costs_no_time_and_a_damaged_one_says_nothing()
    {
        Store();
        foreach (var name in new[] { "accounts.json", "settings.json" })
        {
            Hide("false");
            using var held = new FileStream(temp.At("store", name), FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            var watch = Stopwatch.StartNew();
            Assert.Equal("default", Offered("omnigraft open claude "));
            Assert.InRange(watch.ElapsedMilliseconds, 0, 500);
        }
        foreach (var text in new[] { "", "[", "{}", "[null, 1, {}]", """[{"Provider":"Claude","Name":"a b"},{"Provider":"Claude","Name":"$(x)"},{"Provider":"9","Name":"nine"},{"Provider":"Claude","Name":7}]""" })
        {
            temp.File(text, "store", "accounts.json");
            Assert.Equal("default", Offered("omnigraft open claude "));
        }
    }

    [Theory]
    [InlineData("complete")]
    [InlineData("complete powershell")]
    [InlineData("complete powershell %%%")]
    [InlineData("complete powershell b21uaWdyYWZ0")]
    [InlineData("complete powershell 1")]
    [InlineData("complete powershell 1 %%%")]
    [InlineData("complete powershell 2 b21uaWdyYWZ0")]
    [InlineData("complete powershell load")]
    [InlineData("complete powershell load 2")]
    [InlineData("complete bash load 0")]
    [InlineData("complete zsh load 1")]
    [InlineData("complete bash x")]
    [InlineData("complete bash 2 5.3 omnigraft x x")]
    [InlineData("complete zsh a b")]
    [InlineData("complete --help")]
    public void Asking_for_nothing_sensible_gets_silence(string arguments)
    {
        var (code, said, wrong) = Run(Program, arguments.Split(' '), "");
        Assert.Equal((0, "", ""), (code, said, wrong));
    }

    [Fact]
    public void The_line_for_a_profile_is_one_line_of_plain_letters()
    {
        foreach (var (word, shell) in new[] { ("powershell", TabCompletion.PowerShell), ("pwsh", TabCompletion.PowerShell), ("bash", TabCompletion.Bash) })
        {
            var (code, said, wrong) = Run(Program, ["completion", word], "");
            Assert.Equal((0, TabCompletion.Line(shell) + Environment.NewLine, ""), (code, said, wrong));
            // Windows PowerShell reads a profile without a mark in the old encoding of the PC.
            Assert.Matches(@"^[ -~]+ # OmniGraft\z", TabCompletion.Line(shell));
        }
        Assert.Equal(2, Run(Program, ["completion"], "").Code);
        Assert.Contains("Command Prompt can't", Run(Program, ["completion", "cmd"], "").Wrong);
    }

    [Theory]
    [InlineData("a", "a")]
    [InlineData("1kb", "'1kb'")]
    [InlineData("it's", "'it''s'")]
    [InlineData("\u2018a\u2019 \u201Bb", "'\u2018\u2018a\u2019\u2019 \u201B\u201Bb'")]
    [InlineData("$(x)", "'$(x)'")]
    [InlineData("a\"b", null)]
    [InlineData("a b\\", null)]
    public void PowerShell_gets_one_plain_word(string text, string? written) => Assert.Equal(written, TabCompletion.ForPowerShell(text));

    [Theory]
    [InlineData("work", '\'', "'work'")]
    [InlineData("work", '"', "\"work\"")]
    [InlineData("it's", '"', "\"it's\"")]
    // Within these it would mean something.
    [InlineData("a $b", '"', "'a $b'")]
    [InlineData("a \u201Db", '"', "'a \u201Db'")]
    public void PowerShell_keeps_quotes_that_were_typed(string text, char quote, string written) => Assert.Equal(written, TabCompletion.ForPowerShell(text, quote));

    [Theory]
    // Git Bash would make a Windows path of these on the way to omnigraft.
    [InlineData("/client")]
    [InlineData("a=/b")]
    [InlineData("a:/b")]
    [InlineData("a /b")]
    [InlineData("a//b")]
    [InlineData("C:/x")]
    public void Bash_is_not_given_what_it_would_change(string text)
    {
        foreach (var quote in new[] { '\0', '\'', '"' }) Assert.Null(TabCompletion.ForBash(text, quote));
    }

    [Theory]
    [InlineData("omnigraft open |", true)]
    [InlineData("omnigraft open | --quit", true)]
    [InlineData("omnigraft open wo|", true)]
    [InlineData("omnigraft open 'wo|", true)]
    [InlineData("omnigraft open wo| --quit", true)]
    [InlineData("omnigraft open w|o", false)]
    [InlineData("omnigraft open |wo", false)]
    [InlineData("omnigraft open 'a b| c'", false)]
    [InlineData("omnigraft open 'a| b", false)]
    [InlineData("omnigraft open 'a\tb|", false)]
    [InlineData("omnigraft open 'a\nb|", false)]
    [InlineData("omnigraft open \"xa\"b|", false)]
    [InlineData("omnigraft open \"xa\"|b", false)]
    [InlineData("omnigraft open x\"a b\"|", false)]
    [InlineData("omnigraft open $x|", false)]
    public void Only_the_end_of_a_plain_word_is_completed(string line, bool isCertain)
    {
        var at = line.IndexOf('|');
        foreach (var isBash in new[] { false, true }) Assert.Equal(isCertain, TabCompletion.Read(line.Remove(at, 1), at, isBash).IsCertain);
    }

    [Fact]
    public void Lines_in_profiles_from_another_version_do_no_harm()
    {
        Store();
        static string Asked(string version, string line) => Convert.ToBase64String(Encoding.UTF8.GetBytes($"{version}\0{line.Length}\0\0{line}"));
        string[] now = ["complete", "powershell", "1", Asked("7.6", "omnigraft open claude ")];
        Assert.NotEqual("", Run(Program, now, "").Said);
        // More than this version knows about, from a later line of the same kind.
        Assert.Equal(Run(Program, now, "").Said, Run(Program, [.. now, "more"], "").Said);
        Assert.Equal((0, "", ""), Run(Program, ["complete", "powershell", "2", now[^1]], ""));
        Assert.Equal((0, "=work\n", ""), Run(Program, ["complete", "bash", "1", "5.3", "omnigraft open claude wo", "", "wo", "more"], ""));
        foreach (var shell in new[] { TabCompletion.PowerShell, TabCompletion.Bash })
        {
            var its = TabCompletion.Loaded(shell);
            Assert.Equal((0, its, ""), Run(Program, ["complete", shell, "load", "1", "more"], ""));
            Assert.Matches(@"\A[ -~\n]+\z", its);
        }
        // Two letters make one where a profile chose UTF-16.
        Assert.Equal(0, TabCompletion.Loaded(TabCompletion.PowerShell).Length % 2);
    }

    [Theory]
    [InlineData("omnigraft usage --json > fi")]
    [InlineData("omnigraft usage --json >")]
    [InlineData("omnigraft usage --json >> 'fi le")]
    [InlineData("omnigraft usage 2>fi")]
    [InlineData("omnigraft usage &> fi")]
    [InlineData("omnigraft usage < fi")]
    public void Bash_completes_the_file_behind_an_arrow(string line) => Assert.Equal("+default\n", Run(Program, ["complete", "bash", "1", "5.3", line, "", ""], "").Said);

    [Theory]
    [InlineData("omnigraft list > file.txt --j", "=--json\n")]
    [InlineData("omnigraft list 2>&1 >file.txt --j", "=--json\n")]
    [InlineData("omnigraft tags claude work <<< fi", "")]
    [InlineData("omnigraft tags claude work '>' fi", "")]
    public void The_file_behind_an_arrow_is_no_word_of_the_command(string line, string said)
    {
        Store();
        Assert.Equal(said, Run(Program, ["complete", "bash", "1", "5.3", line, "", line[(line.LastIndexOf(' ') + 1)..]], "").Said);
    }

    [Fact]
    public void Tags_that_part_at_two_signs_leave_no_backslash_behind()
    {
        Tag(["xa b", "xa&b", "xa'b", "xac", "yA1", "ya2", "z\\1", "z\\2"]);
        string Bash(string typed) => Run(Program, ["complete", "bash", "1", "5.3", "omnigraft tags claude work " + typed, "", typed], "").Said;
        static string Common(string said) => said.Split('\n', StringSplitOptions.RemoveEmptyEntries).Aggregate((a, b) => a[..a.Zip(b).TakeWhile(p => p.First == p.Second).Count()]);
        Assert.Equal("=xa", Common(Bash("xa")));
        Assert.Equal("=z\\\\", Common(Bash("z")));
        Tag(["xa b", "xa&b"]);
        Assert.Equal("=xa", Common(Bash("xa")));
        // Bash puts in the common start of all, which must not be shorter than what is typed.
        Tag(["yA1", "ya2"]);
        Assert.Equal("=ya2\n", Bash("ya"));
        Assert.Equal("", Bash("YA"));
    }

    [Theory]
    [InlineData("\\msys-dd50a72ab4668b33-pty0-to-master", true)]
    [InlineData("\\cygwin-e022582115c10879-pty12-to-master-nat", true)]
    [InlineData("\\msys-dd50a72ab4668b33-3456-pipe-0x1", false)]
    [InlineData("\\msys-dd50a72ab4668b33-pty0-from-master", false)]
    [InlineData("\\msys-dd50a72ab4668b33-0-to-master", false)]
    [InlineData("\\other-pty0-to-master", false)]
    [InlineData("", false)]
    public void A_window_of_Git_Bash_is_known_by_its_pipe(string name, bool isWindow) => Assert.Equal(isWindow, Completion.IsBashWindow(name));

    [Fact]
    public void The_instructions_name_each_step_and_its_way_back()
    {
        var powershell = Completion.Where(TabCompletion.PowerShell);
        foreach (var part in new[] { TabCompletion.OpenProfile, TabCompletion.AllowScripts, "Undefined", "PowerShell 7" }) Assert.Contains(part, powershell);
        foreach (var part in new[] { "~/.bashrc", ".bash_profile", ".bash_login", ".profile" }) Assert.Contains(part, Completion.Where(TabCompletion.Bash));
        foreach (var shell in new[] { TabCompletion.PowerShell, TabCompletion.Bash }) Assert.Contains("from the omnigraft command of this PC", Completion.Where(shell).ReplaceLineEndings(" "));
    }

    [Theory]
    [MemberData(nameof(PowerShells))]
    public void The_step_that_opens_the_profile_makes_its_folder_and_changes_no_file(string shell)
    {
        var script = temp.File($$"""
            $PROFILE = '{{temp.At("no such folder", "deeper", "profile.ps1")}}'
            function notepad($file) { "OPEN $(Test-Path (Split-Path $file)) $(Test-Path $file)" }
            {{TabCompletion.OpenProfile}} | Where-Object { $_ -is [string] }
            Set-Content $PROFILE 'mine'
            {{TabCompletion.OpenProfile}} | Where-Object { $_ -is [string] }
            Get-Content $PROFILE
            """, "open.ps1");
        var (_, said, wrong) = Run(shell, ["-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", script], "");
        Assert.Equal("", wrong);
        Assert.Contains("OPEN True False", said);
        Assert.Contains("OPEN True True", said);
        Assert.Contains("mine", said);
    }

    [Theory]
    [InlineData("a-b_1", '\0', "a-b_1")]
    [InlineData("a b!$(x)`y`", '\0', "a\\ b\\!\\$\\(x\\)\\`y\\`")]
    [InlineData("it's é", '\0', "it\\'s\\ é")]
    [InlineData("a $b", '\'', "a $b")]
    [InlineData("it's", '\'', null)]
    [InlineData("it's", '"', "it's")]
    [InlineData("a $b", '"', null)]
    [InlineData("a!", '"', null)]
    public void Bash_gets_one_plain_word(string text, char quote, string? written) => Assert.Equal(written, TabCompletion.ForBash(text, quote));

    /// What a person could have in a tag, and worse. A # at the start and commas are possible in tags that came from elsewhere.
    private static readonly string[] Nasty =
    [
        "x my tag", "x it's", "x $(New-Item canary) $(touch canary)", "x `touch canary`", "x;touch canary", "x'; New-Item canary; '", "x\u2019; New-Item canary; \u2018", "x\u2019 \u201Cb\u201D", "x & y | z > w < v",
        "x(a)[b]{c}", "x%PATH%", "x$env:PATH $HOME ${HOME}", "x, y", "x#y", "x:y=z@w", "x!! !y", "x~ * ?", "x\\y", "x日本語 é ß", "x\U0001F600", "x/c/Users", "x ''", "x&&touch canary", "x\\\\ $", "x`n`$y",
    ];

    [Fact]
    public void Nothing_is_offered_that_a_terminal_would_obey_or_hide()
    {
        foreach (var bad in new[] { "", "-x", "--x", "x\u001b[2J", "x\r\ny", "x\ty", "x\0", "x\u007f", "x\u009b", "x\u202Ey", "x\u200By", "x\u2028y", "x\ud800",
            "x\u3164y", "\u3164", "x\u034Fy", "x\u2800y", "x\u00A0y", "x\u3000y", "x\u115Fy", "x\u1160y", "x\u17B4y", "x\u180By", "x\uFFA0y", "x\uFE0Fy", "x\uFE00", "x\U000E0100y" }) Assert.False(TabCompletion.IsFit(bad), bad);
        Assert.All(Nasty.Append("x\u2764\uFE0F"), t => Assert.True(TabCompletion.IsFit(t), t));
    }

    private static string Program => Path.Combine(AppContext.BaseDirectory, "omnigraft.exe");

    private (int Code, string Said, string Wrong) Run(string program, IEnumerable<string> arguments, string input)
    {
        var start = new ProcessStartInfo(program, arguments) { RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true, StandardOutputEncoding = Encoding.UTF8, WorkingDirectory = temp.Folder("here") };
        start.Environment["OMNIGRAFT_HOME"] = temp.At("store");
        start.Environment["PATH"] = Path.GetDirectoryName(Program) + ";" + Environment.GetEnvironmentVariable("PATH");
        using var process = Process.Start(start)!;
        var wrong = process.StandardError.ReadToEndAsync();
        try { process.StandardInput.Write(input); process.StandardInput.Close(); } catch (IOException) { }
        var said = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        return (process.ExitCode, said, wrong.Result);
    }

    /// An omnigraft that only writes down what it was given, one line for each start.
    private string Recorder()
    {
        var source = temp.File("""
            static class Note { static void Main(string[] given) { System.IO.File.AppendAllText(System.Environment.GetEnvironmentVariable("NOTED"),
            string.Join(" ", System.Array.ConvertAll(given, g => System.Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(g)))) + "\n"); } }
            """, "note.cs");
        var made = Path.Combine(temp.Folder("recorder"), "omnigraft.exe");
        var compiler = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Microsoft.NET", "Framework64", "v4.0.30319", "csc.exe");
        Assert.Equal(0, Run(compiler, ["/nologo", "/out:" + made, source], "").Code);
        return Path.GetDirectoryName(made)!;
    }

    private string Noted => temp.At("noted.txt");
    private string[][] Starts() => !File.Exists(Noted) ? [] : [.. File.ReadAllLines(Noted).Select(l => l.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(g => Encoding.UTF8.GetString(Convert.FromBase64String(g))).ToArray())];

    private void Tag(IEnumerable<string> tags)
    {
        var store = File.Exists(temp.At("store", "accounts.json")) ? new AccountStore(temp.At("store")) : Store();
        // As a file from elsewhere could have them.
        var work = store.Saved().First(a => a.Name == "work");
        temp.File(JsonSerializer.Serialize(new[] { new { App = "claude", Folder = work.DataDir, work.Created, Tags = tags } }), "store", "tags.json");
    }

    public static TheoryData<string> PowerShells => [.. new[] { @"%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe", @"%ProgramFiles%\PowerShell\7\pwsh.exe" }.Select(Environment.ExpandEnvironmentVariables).Where(File.Exists)];

    [Theory]
    [MemberData(nameof(PowerShells))]
    public void PowerShell_completes_and_runs_only_what_was_there(string shell)
    {
        Tag(Nasty);
        // Each line is typed, Tab is pressed for each offer, and what came out is run.
        string[] typed = ["omnigraft tags claude work x", "omnigraft tags claude work 'x", "omnigraft tags claude work \"x", "omnigraft tags claude work x` "];
        var script = temp.File("\uFEFF" + $$"""
            $ErrorActionPreference = 'Stop'
            $env:NOTED = '{{Noted}}'; $real = $env:PATH; $only = '{{Recorder()}};' + $env:PATH
            $env:PATH = $only
            {{TabCompletion.Line(TabCompletion.PowerShell)}}
            if (Test-Path $env:NOTED) { 'STARTED' }
            $env:PATH = $real
            function Tab($line, $at = $line.Length) { [Management.Automation.CommandCompletion]::CompleteInput($line, $at, $null) }
            # The command offers nothing when it isn't ready within a second, as on a PC with much else to do. Then the person presses Tab again, and so does this.
            function Again($line) {
                foreach ($time in 1..5) {
                    $r = Tab $line
                    if (@($r.CompletionMatches | Where-Object { $line.Remove($r.ReplacementIndex, $r.ReplacementLength).Insert($r.ReplacementIndex, $_.CompletionText).TrimEnd() -cne $line.TrimEnd() }).Count) { break }
                }
                $r
            }
            # A profile can ask for this, and no program has run yet.
            Set-StrictMode -Version Latest
            'STRICT ' + (Again 'omnigraft doc').CompletionMatches[0].CompletionText
            Set-StrictMode -Off
            $global:LASTEXITCODE = 7
            foreach ($line in {{string.Join(", ", typed.Select(t => $"'{t.Replace("'", "''")}'"))}}) {
                $r = Again $line
                "COUNT $($r.CompletionMatches.Count)"
                $env:PATH = $only
                foreach ($m in $r.CompletionMatches) { Invoke-Expression ($line.Remove($r.ReplacementIndex, $r.ReplacementLength).Insert($r.ReplacementIndex, $m.CompletionText)); $global:LASTEXITCODE = 7 }
                $env:PATH = $real
            }
            "LAST $global:LASTEXITCODE"
            foreach ($line in 'omnigraft open cl', 'omnigraft open claude ', 'omnigraft list --j', 'omnigraft add claude ', 'omnigraft add claude ne', 'omnigraft tags claude work $x', 'omnigraft.exe hoo', 'omnigraft tags claude work a,b') { "$line => " + ((Again $line).CompletionMatches.CompletionText -join '|') }
            # What the line is after Tab. | is the cursor.
            $tab = "`t"
            foreach ($typed in {{string.Join(", ", Kept.Select(k => $"\"{k.Replace("`", "``").Replace("\"", "`\"").Replace("$", "`$").Replace("\t", "$tab").Replace("\n", "`n")}\""))}}) {
                $at = $typed.IndexOf('|'); $line = $typed.Remove($at, 1); $r = Tab $line $at
                if (@($r.CompletionMatches | Where-Object { $line.Remove($r.ReplacementIndex, $r.ReplacementLength).Insert($r.ReplacementIndex, $_.CompletionText)-replace ' (?= )' -replace ' $' -cne ($line -replace ' $') }).Count) { "CHANGED $typed $($r.CompletionMatches.CompletionText -join '#')" } else { 'KEPT' }
            }
            'QUOTED ' + ((Again "omnigraft open claude 'wo").CompletionMatches.CompletionText -join '|') + ' ' + ((Again 'omnigraft open claude "wo"').CompletionMatches.CompletionText -join '|')
            'BOTH ' + ((Again 'omnigraft import c').CompletionMatches.CompletionText -join '|')
            'FILES ' + ((Again 'omnigraft export fi').CompletionMatches.CompletionText -join '|')
            'ABOUT ' + (Again 'omnigraft doc').CompletionMatches[0].ToolTip
            """, "tab.ps1");
        temp.File("", "here", "file of mine.txt");
        temp.File("", "here", "client.omnigraft");
        var (_, said, wrong) = Run(shell, ["-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", script], "");
        Assert.Equal("", wrong);
        var lines = said.ReplaceLineEndings("\n").Split('\n');
        Assert.DoesNotContain("STARTED", lines);
        var fit = Nasty.Order(StringComparer.CurrentCultureIgnoreCase).ToList();
        string[][] expected = [.. fit.Concat(fit).Concat(fit).Concat(fit.Where(t => t.StartsWith("x "))).Select(t => new[] { "tags", "claude", "work", t })];
        Assert.Equal(expected.Select(e => string.Join('|', e)), Starts().Select(s => string.Join('|', s)));
        Assert.False(File.Exists(temp.At("here", "canary")));
        Assert.Contains("STRICT doctor", lines);
        Assert.Contains("LAST 7", lines);
        Assert.Contains("omnigraft open cl => claude", lines);
        Assert.Contains("omnigraft open claude  => default|work|Web-shop|'1st'", lines);
        Assert.Contains("omnigraft list --j => --json", lines);
        // Not the files that PowerShell offers otherwise.
        Assert.Contains("omnigraft add claude  =>  ", lines);
        Assert.Contains("omnigraft add claude ne => ne", lines);
        Assert.Equal("", string.Join("\n", lines.Where(l => l.StartsWith("CHANGED"))));
        Assert.Equal(Kept.Length, lines.Count(l => l == "KEPT"));
        Assert.Contains("QUOTED 'work' \"work\"", lines);
        Assert.Contains("BOTH claude-graft|codex-switcher|.\\client.omnigraft", lines);
        Assert.Contains("omnigraft.exe hoo => hooks", lines);
        Assert.Contains(lines, l => l.StartsWith("FILES ") && l.Contains("file of mine.txt'"));
        Assert.Contains("ABOUT " + Forms.Single(f => f.Command == "doctor").About, lines);
    }

    /// Where nothing fits, or it isn't certain what would. | is the cursor.
    private static readonly string[] Kept =
    [
        "omnigraft note claude work 'A\tB\tC\n$(New-Item canary)\tE\tF'|", "omnigraft note claude work 'a\tb'|", "omnigraft note claude work \"a\tb\"|", "omnigraft note claude work \"Call the| client about the invoice\"",
        "omnigraft note claude work \"Call the client\"|", "omnigraft note claude work \"Call the client|", "omnigraft note claude work 'it''s|'", "omnigraft add claude client|berlin", "omnigraft add claude |client", "omnigraft add claude client|", "omnigraft open claude w|foo --quit",
        "omnigraft open claude |work", "omnigraft tags claude work \"xa\"b|", "omnigraft tags claude work \"xa\"|b", "omnigraft tags claude work x\"y z\"|", "omnigraft tags claude work q,b|", "omnigraft tags claude work client,|", "omnigraft tags claude work client,berlin,|", "omnigraft tags claude work \"client\",|", "omnigraft tags claude work client, |",
        "omnigraft usage -limit:5h|", "omnigraft usage -limit:|", "omnigraft usage -limit:\"5 h|\"", "omnigraft usage --limit:5h|", "omnigraft tags claude work \"a $x\"|", "omnigraft tags claude work \"a`\"b|", "omnigraft add claude 'zz'|", "omnigraft nothing zz|", "omnigraft --% zz|", "omnigraft add claude |",
    ];

    public static TheoryData<string> Bashes => [.. new[] { @"%ProgramFiles%\Git\bin\bash.exe" }.Select(Environment.ExpandEnvironmentVariables).Where(File.Exists)];

    [Theory]
    [MemberData(nameof(Bashes))]
    public void Git_Bash_completes_and_runs_only_what_was_there(string shell)
    {
        string[] changed = ["x=/y", "x:/y", "x /y"];
        Tag([.. Nasty, .. changed, "/x"]);
        var recorder = Recorder();
        // What is typed, and the end of it that bash replaces: after a quote, or after a sign it parts words at.
        (string Line, string End)[] typed = [("omnigraft tags claude work x", "x"), ("omnigraft tags claude work 'x", "x"), ("omnigraft tags claude work \"x", "x"), ("omnigraft tags claude work x\\ ", "x\\ "), ("omnigraft tags claude work x:", "")];
        static string Quoted(string text) => "'" + text.Replace("'", "'\\''") + "'";
        var script = $$"""
            export NOTED={{Quoted(Noted)}}; real=$PATH; only=$(cygpath -u {{Quoted(recorder)}}):$PATH
            PATH=$only
            {{TabCompletion.Line(TabCompletion.Bash)}}
            [ -e "$NOTED" ] && echo STARTED
            PATH=$real
            tab() { COMP_LINE=$1$3; COMP_POINT=${#1}; COMPREPLY=(); _omnigraft omnigraft "$2" x 2>/dev/null; }
            run() { tab "$1" "$2" ""; local all=("${COMPREPLY[@]}") m; PATH=$only; for m in "${all[@]}"; do eval "${1%"$2"}$m$3"; done; PATH=$real; }
            {{string.Join("\n", typed.Select(t => $"run {Quoted(t.Line)} {Quoted(t.End)} {(t.Line.Contains(" '") ? "\"'\"" : t.Line.Contains('"') ? "'\"'" : "''")}"))}}
            show() { tab "$1" "$2" "$3"; echo "$1|$3 => ${COMPREPLY[*]}"; }
            show 'omnigraft open cl' cl; show 'omnigraft open claude ' ''; show 'omnigraft list --j' --j; show 'omnigraft add claude ' ''; show 'omnigraft tags claude work $x' '$x'
            show 'omnigraft tags claude work client,' client,; show 'omnigraft open claude w' w foo; show 'omnigraft tags claude work ' '' x; show 'omnigraft tags claude work /' /; show 'omnigraft open claude "work"' '"work"'; show 'omnigraft import c' c; show 'omnigraft import ' ''
            [ -n "$(omnigraft completion bash 2>&1 | grep -v '^_omnigraft')" ] && echo NOISE
            exit

            """.ReplaceLineEndings("\n");
        temp.File("", "here", "client.omnigraft");
        temp.Folder("here", "some files");
        var (_, said, wrong) = Run(shell, ["--noprofile", "--norc", "-s"], script);
        Assert.Equal("", wrong);
        var lines = said.Split('\n');
        Assert.DoesNotContain("STARTED", lines);
        var fit = Nasty.Order(StringComparer.CurrentCultureIgnoreCase).ToList();
        string[][] expected = [.. fit.Concat(fit.Where(t => !t.Contains('\''))).Concat(fit.Where(t => t.IndexOfAny(['"', '$', '`', '\\', '!']) < 0)).Concat(fit.Where(t => t.StartsWith("x "))).Concat(["x:y=z@w"]).Select(t => new[] { "tags", "claude", "work", t })];
        Assert.Equal(expected.Select(e => string.Join('|', e)), Starts().Select(s => string.Join('|', s)));
        Assert.DoesNotContain("NOISE", lines);
        Assert.False(File.Exists(temp.At("here", "canary")));
        Assert.Contains("omnigraft open cl| => claude", lines);
        Assert.Contains("omnigraft open claude | => default work Web-shop 1st", lines);
        Assert.Contains("omnigraft list --j| => --json", lines);
        Assert.Contains("omnigraft add claude | => ", lines);
        Assert.Contains("omnigraft tags claude work client,| => ", lines);
        Assert.Contains("omnigraft open claude w|foo => ", lines);
        Assert.Contains("omnigraft tags claude work |x => ", lines);
        Assert.Contains("omnigraft tags claude work /| => ", lines);
        Assert.Contains("omnigraft open claude \"work\"| => ", lines);
        Assert.Contains("omnigraft import c| => claude-graft codex-switcher client.omnigraft", lines);
        Assert.Contains("omnigraft import | => claude-graft codex-switcher other-tools client.omnigraft some\\ files/", lines);
    }

    /// Programs called omnigraft that do something else than expected: older and newer ones, broken ones, and others of that name.
    private string Odd(string does)
    {
        var source = temp.File($$"""
            using System; static class Odd { static int Main(string[] given) { var its = {{JsonSerializer.Serialize(TabCompletion.Loaded(does.StartsWith("bash") ? TabCompletion.Bash : TabCompletion.PowerShell))}};
            Console.Error.WriteLine("wrong"); switch ("{{does[(does.IndexOf(' ') + 1)..]}}") {
            case "silent": return 0; case "fails": return 3; case "talks": Console.WriteLine("There is no command called 'complete'."); return 2;
            case "newer": Console.Write(its.Replace("OmniGraft 1", "OmniGraft 2")); return 0;
            case "stops": Console.Write(its.Substring(0, its.Length / 2)); return 0;
            case "fails late": Console.Write(its.Replace("OmniGraft end", "")); return 3; }
            return 0; } }
            """, "odd.cs");
        var made = Path.Combine(temp.Folder("odd " + does), "omnigraft.exe");
        var compiler = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Microsoft.NET", "Framework64", "v4.0.30319", "csc.exe");
        var (code, said, _) = Run(compiler, ["/nologo", "/out:" + made, source], "");
        Assert.True(code == 0, said);
        return Path.GetDirectoryName(made)!;
    }
    private static readonly string[] Odds = ["silent", "fails", "talks", "newer", "stops", "fails late"];

    [Theory]
    [MemberData(nameof(PowerShells))]
    public void A_Tab_in_PowerShell_leaves_the_session_as_it_was(string shell)
    {
        Tag(["xa b"]);
        var script = temp.File("\uFEFF" + $$"""
            $env:NOTED = '{{Noted}}'; $real = $env:PATH; $windows = "$env:SystemRoot\System32"
            {{TabCompletion.Line(TabCompletion.PowerShell)}}
            Set-StrictMode -Version Latest; $ErrorActionPreference = 'Stop'
            $plain = [Console]::OutputEncoding
            function Check($what, $line, $expected) {
                foreach ($errors in 0, 1, 400) {
                    $global:Error.Clear(); foreach ($n in 1..$errors) { if ($errors) { Write-Error "own $n" -ErrorAction SilentlyContinue } }
                    $before = @($global:Error); $encoding = [Console]::OutputEncoding.WebName; $global:LASTEXITCODE = 7
                    $at = $line.IndexOf('|'); $typed = $line.Remove($at, 1); $r = [Management.Automation.CommandCompletion]::CompleteInput($typed, $at, $null)
                    $after = @($global:Error); $m = @($r.CompletionMatches)
                    $now = if ($m.Count -eq 1) { $typed.Remove($r.ReplacementIndex, $r.ReplacementLength).Insert($r.ReplacementIndex, $m[0].CompletionText).TrimEnd() } else { "$($m.Count) offers" }
                    $same = $before.Count -eq $after.Count -and !@(for ($i = 0; $i -lt $before.Count; $i++) { if (![object]::ReferenceEquals($before[$i], $after[$i])) { 1 } }).Count
                    if ($now -cne $expected -or !$same -or $global:LASTEXITCODE -ne 7 -or $ErrorActionPreference -ne 'Stop' -or [Console]::OutputEncoding.WebName -ne $encoding -or @(Get-Variable OmniGraft* -Scope Global).Count) { "BAD $what ($errors): $line -> $now, errors $($before.Count) $($after.Count) $(if ($after) { $after[0] }), exit $global:LASTEXITCODE" }
                    else { 'GOOD' }
                }
            }
            $env:PATH = $windows; Check 'missing' 'omnigraft tags claude work client,|' 'omnigraft tags claude work client,'; Check 'missing' 'omnigraft open claude wo|' 'omnigraft open claude wo'
            foreach ($odd in {{string.Join(", ", Odds.Select(o => $"'{Odd("powershell " + o)}'"))}}) {
                $env:PATH = "$odd;$windows"; Check $odd 'omnigraft tags claude work client,|' 'omnigraft tags claude work client,'; Check $odd 'omnigraft open claude "wo|"' 'omnigraft open claude "wo"'
            }
            # And then it is there.
            $env:PATH = $real
            Check 'there' 'omnigraft open claude wo|' 'omnigraft open claude work'; Check 'nothing' 'omnigraft add claude wo|' 'omnigraft add claude wo'
            $env:PATH = '{{Recorder()}};' + $windows; Check 'loaded' 'omnigraft open claude wo|' 'omnigraft open claude wo'
            $env:PATH = $real
            # Written once the encoding is back, as it holds for this too.
            $all = foreach ($encoding in [Text.Encoding]::Unicode, [Text.Encoding]::UTF8, [Text.Encoding]::GetEncoding(1252)) {
                [Console]::OutputEncoding = $encoding
                Check $encoding.WebName 'omnigraft open claude wo|' 'omnigraft open claude work'; Check $encoding.WebName 'omnigraft tags claude work client,|' 'omnigraft tags claude work client,'
                # As in a new window.
                {{TabCompletion.Line(TabCompletion.PowerShell)}}
                Check "new $($encoding.WebName)" 'omnigraft tags claude work xa|' "omnigraft tags claude work 'xa b'"
            }
            [Console]::OutputEncoding = $plain; $all
            'DONE'
            """, "session.ps1");
        var (_, said, wrong) = Run(shell, ["-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", script], "");
        Assert.Equal("", wrong);
        string[] lines = [.. said.ReplaceLineEndings("\n").Split('\n').Where(l => l.Length > 0)];
        Assert.Equal([], lines.Where(l => l.StartsWith("BAD")));
        Assert.Equal("DONE", lines[^1]);
        // Loaded once: later Tabs only ask.
        Assert.Equal(3, Starts().Length);
        Assert.All(Starts(), s => Assert.Equal(["complete", "powershell", "1"], s[..3]));
    }

    /// What a person can have set up, one at a time, each in a window of its own.
    public static TheoryData<string, string> Habits
    {
        get
        {
            var all = new TheoryData<string, string>();
            foreach (string shell in ((IEnumerable<object[]>)PowerShells).Select(s => (string)s[0]))
                foreach (var habit in new[] { "$global:WhatIfPreference = $true", "$global:ConfirmPreference = 'Low'", "$global:OmniGraftLooks = 1", "function global:omnigraft { 'RAN' >> ran.txt; Write-Host RAN }", "Set-Alias omnigraft Write-Host -Scope Global", "" }) all.Add(shell, habit);
            return all;
        }
    }

    [Theory]
    [MemberData(nameof(Habits))]
    public void A_Tab_in_PowerShell_works_with_what_a_person_has_set_up(string shell, string habit)
    {
        Tag(["xa b"]);
        var script = temp.File("\uFEFF" + $$"""
            {{habit}}
            {{TabCompletion.Line(TabCompletion.PowerShell)}}
            $real = $env:PATH
            function Tab($line) { $r = [Management.Automation.CommandCompletion]::CompleteInput($line, $line.Length, $null); "$line => " + ((@($r.CompletionMatches) | ForEach-Object { $line.Remove($r.ReplacementIndex, $r.ReplacementLength).Insert($r.ReplacementIndex, $_.CompletionText).TrimEnd() }) -join '#') }
            $env:PATH = "$env:SystemRoot\System32"
            Tab 'omnigraft open claude wo'; Tab 'omnigraft remove claude work'
            $env:PATH = '{{Odd("powershell talks")}};' + $env:PATH
            Tab 'omnigraft remove claude work'
            $env:PATH = $real
            Tab 'omnigraft remove claude wo'; Tab 'omnigraft add claude wo'; Tab 'omnigraft add claude wo'; Tab 'omnigraft tags claude work client,'; Tab '& "C:\a b\omnigraft.exe" add claude "w o'
            "ERRORS $($Error.Count)"
            """, "habit.ps1");
        var (_, said, wrong) = Run(shell, ["-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", script], "");
        Assert.Equal("", wrong);
        string[] kept = ["omnigraft open claude wo", "omnigraft remove claude work", "omnigraft remove claude work"], last = ["omnigraft add claude wo", "omnigraft add claude wo", "omnigraft tags claude work client,", "& \"C:\\a b\\omnigraft.exe\" add claude \"w o"];
        Assert.Equal([.. kept.Select(k => $"{k} => {k}"), "omnigraft remove claude wo => omnigraft remove claude work", .. last.Select(k => $"{k} => {k}"), "ERRORS 0"], said.ReplaceLineEndings("\n").Split('\n', StringSplitOptions.RemoveEmptyEntries));
        Assert.False(File.Exists(temp.At("here", "ran.txt")));
    }

    [Theory]
    [MemberData(nameof(PowerShells))]
    public void A_Tab_makes_no_exit_code_where_no_program_has_run(string shell)
    {
        Store();
        var script = temp.File($$"""
            {{TabCompletion.Line(TabCompletion.PowerShell)}}
            $real = $env:PATH
            function Tab($line) { $null = [Management.Automation.CommandCompletion]::CompleteInput($line, $line.Length, $null); "$(Test-Path Variable:global:LASTEXITCODE)" }
            $env:PATH = "$env:SystemRoot\System32"; Tab 'omnigraft open claude wo'
            $env:PATH = $real; $global:WhatIfPreference = $true; Tab 'omnigraft open claude wo'; Tab 'omnigraft open claude wo'; Tab 'omnigraft add claude wo'
            $global:WhatIfPreference = $false; cmd /c exit 5; "$LASTEXITCODE"; Tab 'omnigraft open claude wo'; "$LASTEXITCODE"
            """, "code.ps1");
        var (_, said, wrong) = Run(shell, ["-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", script], "");
        Assert.Equal(("", "False False False False 5 True 5"), (wrong, string.Join(' ', said.ReplaceLineEndings("\n").Split('\n', StringSplitOptions.RemoveEmptyEntries))));
    }

    [Theory]
    [MemberData(nameof(PowerShells))]
    public void In_constrained_language_the_line_leaves_all_to_PowerShell(string shell)
    {
        Store();
        temp.File("", "here", "wofile.txt");
        var script = temp.File($$"""
            $ExecutionContext.SessionState.LanguageMode = 'ConstrainedLanguage'
            {{TabCompletion.Line(TabCompletion.PowerShell)}}
            Write-Error own -ErrorAction SilentlyContinue
            foreach ($n in 1..2) { (TabExpansion2 'omnigraft open claude wo' 24).CompletionMatches | ForEach-Object { $_.CompletionText } }
            "$($ExecutionContext.SessionState.LanguageMode) $($Error.Count) $($Error[0])"
            """, "locked.ps1");
        var (_, said, wrong) = Run(shell, ["-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", script], "");
        Assert.Equal(("", @".\wofile.txt .\wofile.txt ConstrainedLanguage 1 own"), (wrong, string.Join(' ', said.ReplaceLineEndings("\n").Split('\n', StringSplitOptions.RemoveEmptyEntries))));
    }

    [Theory]
    [InlineData("omnigraft() { echo RAN >> ran.txt; echo RAN; }")]
    [InlineData("shopt -s expand_aliases; alias omnigraft='echo RAN >> ran.txt; omnigraft'")]
    [InlineData("shopt -s expand_aliases; alias omnigraft='winpty omnigraft'")]
    public void A_Tab_in_Git_Bash_runs_no_function_or_alias_of_that_name(string habit)
    {
        Store();
        foreach (string shell in ((IEnumerable<object[]>)Bashes).Select(s => (string)s[0]))
        {
            var (_, said, wrong) = Run(shell, ["--noprofile", "--norc", "-s"], $$"""
                {{habit}}
                {{TabCompletion.Line(TabCompletion.Bash)}}
                for n in 1 2; do COMP_LINE='omnigraft open claude wo'; COMP_POINT=24; COMPREPLY=(); _omnigraft x wo x; echo "${COMPREPLY[*]}"; done
                exit

                """.ReplaceLineEndings("\n"));
            Assert.Equal(("work\nwork\n", ""), (said, wrong));
            Assert.False(File.Exists(temp.At("here", "ran.txt")));
        }
    }

    [Theory]
    [MemberData(nameof(Bashes))]
    public void A_Tab_in_Git_Bash_leaves_the_session_as_it_was(string shell)
    {
        Store();
        static string Quoted(string text) => "'" + text + "'";
        var script = $$"""
            export NOTED={{Quoted(Noted)}}; real=$PATH
            {{TabCompletion.Line(TabCompletion.Bash)}}
            set -eu -o pipefail
            sleep 60 & mine=$!
            check() {
              COMP_LINE=$2; COMP_POINT=${#2}; COMPREPLY=(old); _omnigraft omnigraft "$3" x
              [ "${COMPREPLY[*]-}|$!" = "$4|$mine" ] && echo GOOD || echo "BAD $1: ${COMPREPLY[*]-} $! $mine"
            }
            PATH=/usr/bin; check missing 'omnigraft open claude wo' wo ''
            for odd in {{string.Join(" ", Odds.Select(o => Quoted(Odd("bash " + o))))}}; do PATH=$(cygpath -u "$odd"):/usr/bin; check "$odd" 'omnigraft open claude wo' wo ''; done
            PATH=$real; check there 'omnigraft open claude wo' wo work; check nothing 'omnigraft add claude wo' wo ''
            PATH=$(cygpath -u {{Quoted(Recorder())}}):/usr/bin; check loaded 'omnigraft open claude wo' wo ''
            kill $mine; echo DONE
            exit

            """.ReplaceLineEndings("\n");
        var (_, said, wrong) = Run(shell, ["--noprofile", "--norc", "-s"], script);
        Assert.Equal("", wrong);
        string[] lines = [.. said.Split('\n').Where(l => l.Length > 0)];
        Assert.Equal([.. Enumerable.Repeat("GOOD", 4 + Odds.Length), "DONE"], lines);
        Assert.Equal(["complete", "bash", "1"], Assert.Single(Starts())[..3]);
    }

    /// Keys pressed in a real window of bash, as far as a program can: perl holds the other end of its terminal.
    [Theory]
    [MemberData(nameof(Bashes))]
    public void In_a_window_of_Git_Bash_the_steps_are_shown_and_Tab_fills_in(string shell)
    {
        Tag(["xa b", "xa&b"]);
        temp.File(TabCompletion.Line(TabCompletion.Bash) + "\n", "here", "init.sh");
        temp.File("", "here", "fileone.txt");
        var script = temp.File("""
            use POSIX;
            my %old = map { $_ => 1 } glob("/dev/pty*");
            open(M, "+</dev/ptmx") or die;
            my ($s) = grep { !$old{$_} } glob("/dev/pty*"); $s ||= "/dev/pty0";
            select((select(M), $| = 1)[0]);
            my $p = fork;
            if (!$p) { POSIX::setsid(); open(STDIN, "<", $s); open(STDOUT, ">", $s); open(STDERR, ">", $s); close M; exec "/usr/bin/bash", "--noprofile", "--norc", "-i"; }
            sub some { my ($o, $t) = ("", shift); while (1) { my $r = ""; vec($r, fileno(M), 1) = 1; last unless select($r, undef, undef, $t); last unless sysread(M, my $x, 65536); $o .= $x; } $o }
            sub upto { my ($what, $t) = @_; my ($o, $end) = ("", time + $t); while (time < $end) { $o .= some(0.3); last if $o =~ $what; } $o }
            upto(qr/\$ /, 40);
            syswrite(M, "PS1='READY '; bind 'set enable-bracketed-paste off'; bind 'set bell-style none'; . ./init.sh; echo LOA''DED\n");
            upto(qr/LOADED\r?\n.*READY /s, 60);
            syswrite(M, "omnigraft completion bash; echo STEPS''END\n");
            print upto(qr/STEPSEND\r?\n.*READY /s, 30);
            # Then to the start of the line, to have it written instead of run.
            for my $l ("omnigraft open claude wo\t", "omnigraft open claude wfoo\x02\x02\x02\t", "omnigraft add claude ne\t", "omnigraft tags claude work xa\t\t", "omnigraft tags claude work xa\\ \t") {
                for my $k (split /(\t)/, $l) { syswrite(M, $k); some($k eq "\t" ? 3 : 0.3); }
                syswrite(M, "\x01printf '<%s>' \n");
                upto(qr/>.*READY /s, 15) =~ /((<[^>]*>)+)READY/ and print "\nGOT $1\n";
            }
            syswrite(M, "sleep 50 & mine=\$!; false\n"); some(1);
            syswrite(M, "omnigraft open claude wo"); syswrite(M, "\t"); some(3);
            syswrite(M, "\x01printf '<%s>' \$? \$((\$! == mine)); : \n"); upto(qr/>.*READY /s, 15) =~ /((<[^>]*>)+)[^<>]*READY/ and print "\nGOT $1\n";
            syswrite(M, "omnigraft usage --json > fileo"); syswrite(M, "\t"); some(3);
            syswrite(M, "\x05'\x01printf '<%s>' '\n"); upto(qr/one.*READY /s, 15) =~ /(<omnigraft [^\r\n]*one.txt *>)READY/ and print "\nGOT $1\n";
            syswrite(M, "exit\n"); some(1); kill 9, $p;
            """.ReplaceLineEndings("\n"), "window.pl");
        var (_, said, _) = Run(Path.Combine(Path.GetDirectoryName(shell)!, "..", "usr", "bin", "perl.exe"), [script], "");
        Assert.Contains("notepad ~/.bashrc", said);
        string[] got = [.. said.Split('\n').Select(l => l.Trim()).Where(l => l.StartsWith("GOT "))];
        Assert.Equal(["GOT <omnigraft><open><claude><work>", "GOT <omnigraft><open><claude><wfoo>", "GOT <omnigraft><add><claude><ne>", "GOT <omnigraft><tags><claude><work><xa>", "GOT <omnigraft><tags><claude><work><xa b>", "GOT <1><1>", "GOT <omnigraft usage --json > fileone.txt >"], got);
    }

    /// The same for PowerShell, whose own reader of keys then takes what the function gives. The keys wait in a console that has no window.
    [Theory]
    [MemberData(nameof(PowerShells))]
    public void With_real_keys_in_PowerShell_Tab_fills_in(string shell)
    {
        Tag(["xa b"]);
        string[] typed = ["omnigraft open claude wo", "omnigraft add claude ne", "omnigraft tags claude work client,", "omnigraft tags claude work xa", "omnigraft usage -limit:5h"];
        var got = temp.At("got.txt");
        var script = temp.File("\uFEFF" + $$"""
            {{TabCompletion.Line(TabCompletion.PowerShell)}}
            Set-PSReadLineOption -HistorySaveStyle SaveNothing
            Set-PSReadLineKeyHandler -Chord Tab -Function TabCompleteNext
            # Writes down what stands there now.
            Set-PSReadLineKeyHandler -Chord Ctrl+g -ScriptBlock { $l = $null; $c = $null; [Microsoft.PowerShell.PSConsoleReadLine]::GetBufferState([ref]$l, [ref]$c); [IO.File]::AppendAllText('{{got}}', "$l`n"); [Microsoft.PowerShell.PSConsoleReadLine]::RevertLine() }
            Add-Type @'
            using System; using System.Runtime.InteropServices;
            public static class Keys {
                [StructLayout(LayoutKind.Explicit, CharSet = CharSet.Unicode)] struct Key { [FieldOffset(0)] public short Kind; [FieldOffset(4)] public int Down; [FieldOffset(8)] public short Times; [FieldOffset(10)] public short Code; [FieldOffset(12)] public short Scan; [FieldOffset(14)] public char Sign; [FieldOffset(16)] public int With; }
                [DllImport("kernel32.dll")] static extern IntPtr GetStdHandle(int which);
                [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool WriteConsoleInputW(IntPtr input, Key[] keys, int count, out int written);
                public static void Press(string text) { foreach (var c in text) { int n; var code = (short)(c == '\t' ? 9 : c == '\r' ? 13 : c == '\x1b' ? 27 : c == '\a' ? 71 : 0);
                    var key = new Key { Kind = 1, Down = 1, Times = 1, Code = code, Sign = c, With = c == '\a' ? 8 : 0 }; WriteConsoleInputW(GetStdHandle(-10), new[] { key }, 1, out n); key.Down = 0; WriteConsoleInputW(GetStdHandle(-10), new[] { key }, 1, out n); } }
            }
            '@
            foreach ($line in {{string.Join(", ", typed.Select(t => $"'{t}'"))}}) { [Keys]::Press($line + "`t`a") }
            [Keys]::Press("Get-Item nowhere -ErrorAction SilentlyContinue`rcmd /c exit 7`romnigraft add claude ne`t$([char]27)")
            [Keys]::Press("[IO.File]::AppendAllText('{{got}}', `"`$? `$LASTEXITCODE `$(`$Error.Count) `$(`$Error[0].TargetObject)`")`rexit`r")
            $Error.Clear()
            """.ReplaceLineEndings("\r\n").Replace("\n            '@", "\n'@"), "keys.ps1");
        var start = new ProcessStartInfo(shell, ["-NoProfile", "-NoLogo", "-ExecutionPolicy", "Bypass", "-NoExit", "-File", script]) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = temp.Folder("here") };
        start.Environment["OMNIGRAFT_HOME"] = temp.At("store");
        start.Environment["PATH"] = Path.GetDirectoryName(Program) + ";" + Environment.GetEnvironmentVariable("PATH");
        using var process = Process.Start(start)!;
        if (!process.WaitForExit(90_000)) process.Kill(entireProcessTree: true);
        string[] lines = File.Exists(got) ? [.. File.ReadAllLines(got).Select(l => l.TrimEnd())] : [];
        Assert.Equal(["omnigraft open claude work", "omnigraft add claude ne", "omnigraft tags claude work client,", "omnigraft tags claude work 'xa b'", "omnigraft usage -limit:5h", $"False 7 1 {temp.At("here", "nowhere")}"], lines);
    }

    [Fact]
    public void Both_PowerShells_and_Git_Bash_are_tried_where_all_tests_run()
    {
        if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") is null) return;
        Assert.Equal((2, 1), (((IEnumerable<object[]>)PowerShells).Count(), ((IEnumerable<object[]>)Bashes).Count()));
    }
}
