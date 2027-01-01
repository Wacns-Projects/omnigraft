using System.Text.RegularExpressions;

namespace OmniGraft.Core;

public enum ClaimKind { Tests, Build, Commit, Push }

/// <summary>NotSeen: no command for it since the last prompt. Ran says only that there was one, never that it is true.</summary>
public enum ClaimState { NotSeen, Failed, Ran }

/// <summary>Something an agent says it did, beside what its commands show. Step is that command, or the reply when there is none.</summary>
public sealed record AgentClaim(ClaimKind Kind, ClaimState State, ChatStep Step);

/// <summary>Compares a few clear English statements in the last reply with the commands since the last prompt. Whatever isn't clear is left out,
/// on either side: nothing said is better than a wrong accusation.</summary>
public static partial class AgentClaims
{
    private static readonly ClaimKind[] None = [], Any = Enum.GetValues<ClaimKind>();

    /// <summary>What one part of a command line is for. Sure is what it surely does, and Maybe what it could do as well.</summary>
    private sealed record Use(ClaimKind[] Sure, ClaimKind[] Maybe);
    private static readonly Use Nothing = new(None, None), Unclear = new(None, Any);

    /// IsSimple: when it failed, it was this very part that failed.
    private sealed record Seen(ChatStep Step, ClaimKind[] Sure, ClaimKind[] Maybe, bool IsSimple);

    public static IReadOnlyList<AgentClaim> Of(ChatText text)
    {
        var steps = text.Steps;
        // While it goes on working, more can come.
        var end = steps.Count - 1;
        while (end >= 0 && steps[end].Kind is StepKind.Result or StepKind.Thinking or StepKind.Picture or StepKind.Note) end--;
        if (end < 0 || steps[end].Kind != StepKind.Reply) return [];
        var begin = end;
        while (begin >= 0 && steps[begin].Kind != StepKind.Prompt) begin--;
        if (begin < 0) return [];

        var said = new List<(ClaimKind Kind, ChatStep Reply)>();
        // A reply can be saved in several parts.
        for (var i = end; i > begin && steps[i].Kind is StepKind.Reply or StepKind.Thinking; i--)
            if (steps[i].Kind == StepKind.Reply) foreach (var kind in SaidIn(steps[i].Text)) if (said.All(s => s.Kind != kind)) said.Add((kind, steps[i]));
        if (said.Count == 0) return [];

        var turn = steps.Skip(begin + 1).Select(Look).OfType<Seen>().ToList();
        var claims = new List<AgentClaim>();
        foreach (var (kind, reply) in said.OrderBy(s => s.Kind))
        {
            var at = turn.FindLastIndex(s => s.Sure.Contains(kind));
            if (at < 0)
            {
                // Done by something that doesn't say so, in an earlier turn, or in a part that can't be read.
                if (turn.Any(s => s.Maybe.Contains(kind)) || text.StartsMidway || text.HasGaps || steps.Take(begin).Select(Look).OfType<Seen>().Any(s => s.Sure.Contains(kind))) continue;
                claims.Add(new(kind, ClaimState.NotSeen, reply));
                continue;
            }
            var its = turn[at];
            if (ResultOf(steps, its.Step) is not { GoesOn: false } result) continue;
            if (!result.Failed) claims.Add(new(kind, ClaimState.Ran, its.Step));
            else if (its.IsSimple && !turn.Skip(at + 1).Any(s => s.Maybe.Contains(kind))) claims.Add(new(kind, ClaimState.Failed, its.Step));
        }
        return claims;
    }

    /// The last word on a command.
    private static ChatStep? ResultOf(IReadOnlyList<ChatStep> steps, ChatStep command)
    {
        if (command.Call.Length == 0) return null;
        // Antigravity counts its calls anew in each part of a record, so another command with the same number ends it.
        ChatStep? last = null;
        foreach (var step in steps.SkipWhile(s => !ReferenceEquals(s, command)).Skip(1))
        {
            if (step.Call != command.Call) continue;
            if (step.Kind == StepKind.Command) break;
            if (step.Kind == StepKind.Result) last = step;
        }
        return last;
    }

    // What is said

    /// Each kind of statement in a reply that says plainly that it is so now.
    internal static IReadOnlyList<ClaimKind> SaidIn(string reply)
    {
        var found = new List<ClaimKind>();
        foreach (var part in Ends().Split(Fenced().Replace(reply, "\n")))
        {
            var text = part.Trim();
            // A quote is somebody else's.
            if (text.Length == 0 || text[0] is '>' or '|' || text.EndsWith('?')) continue;
            text = NoTrouble().Replace(text.Replace("*", "").Replace("`", "").Replace('’', '\''), " ");
            if (Doubt().IsMatch(text)) continue;
            void Add(ClaimKind kind, Regex words) { if (words.IsMatch(text) && !found.Contains(kind)) found.Add(kind); }
            Add(ClaimKind.Tests, SaysTests());
            Add(ClaimKind.Build, SaysBuild());
            Add(ClaimKind.Commit, SaysCommit());
            Add(ClaimKind.Push, SaysPush());
        }
        return found;
    }

    [GeneratedRegex(@"^[ \t]*(```|~~~).*?(^[ \t]*\1|\z)", RegexOptions.Singleline | RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex Fenced();
    [GeneratedRegex(@"(?<=[.!?])\s+|[\r\n;]+", RegexOptions.CultureInvariant)]
    private static partial Regex Ends();
    /// These would look like a no.
    [GeneratedRegex(@",?\s*(\b(and|with)\s+)?\b(no|0|zero|without( any)?)\s+(errors?|warnings?|failures?|failed|failing|skipped|regressions?)\b((,|\s+(and|or))\s+(no\s+|0\s+)?(errors?|warnings?|failures?|failed|skipped|regressions?)\b)*", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex NoTrouble();
    /// A no, a condition, a plan, a wish, or something that somebody else did or that was so before.
    [GeneratedRegex(@"\?|[""“”]|n't\b|'ll\b|'d\b|\b(not|no|none|never|nothing|neither|nor|without|cannot|if|once|when|whenever|while|until|till|unless|after|before|as soon|as long|so that|should|shall|would|could|can|may|might|must|will|going|want|wants|need|needs|needed|please|let|let's|make|makes|ensure|ensures|verify|check|checks|confirm|confirms|whether|assuming|assume|expect|expected|except|but|however|only|just the|some|most|many|few|several|partly|partially|nearly|almost|previously|earlier|already|originally|yesterday|ago|last|ci|github actions|pipeline|you|your|they|user|someone|fail|fails|failed|failing|failure|failures|error|errors|broken|todo|next|then|plan|planned|plans|ready|skipped|supposed|claims?|says?|said|example|goal|steps?|untested|either|or|to (commit|push|build|test|run)|how|why|which|what|who)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Doubt();

    private const string Over = @"(?=\s*($|[.,!)(:✅–—]|-\s|(now|again|locally|cleanly|successfully|too|with|and|on my)\b))";
    [GeneratedRegex(@"(\btests?\b(\s+suites?)?(\s+(all|now|still|both|have|has|are|is|\(?\d+(/\d+)?\)?))*\s+(pass(es|ed|ing)?|succeed(s|ed)?|green)\b|\btests?:?\s+(all\s+)?\d+(/\d+)?\s+pass(ed|ing)\b|\bpass(es|ed|ing)?\s+(all\s+)?(the\s+)?(\d+\s+)?((unit|integration|existing)\s+)?tests\b)" + Over, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SaysTests();
    [GeneratedRegex(@"(\b(the|full|release|debug|production|solution|project)\s+build(\s+(now|still|also|is|has))*\s+(pass(es|ed|ing)?|succeed(s|ed)?|works|green|clean)\b|^\W*build(\s+(now|still|is))*\s+(pass(es|ed|ing)|succeed(s|ed)|works|green|clean)\b)" + Over + @"|\b(project|solution|code|app|everything|it all)(\s+(now|still|also))*\s+(builds|compiles)\b(?=\s*($|[.,!)(:✅–—]|-\s|(now|again|locally|cleanly|successfully|too|with)\b))", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SaysBuild();

    private const string Doer = @"(^\W*((done|\w+ed)(\s+and\s+|\W+))*|\b(i|i've|i have|we|we've|we have)\s+((also|now)\s+)?((\w+ed)(,|\s+and|,\s+and)\s+)*|\b(changes?|everything|it|work|fix|this|that|all|files)\s+((is|are|has been|have been|was|were)\s+)((now|all)\s+)?((\w+ed)(,|\s+and|,\s+and)\s+)*)";
    private const string Where = @"(?=\s*($|[.,!)(:✅–—]|-\s|(and|as|with|now|successfully|everything|it|all|the (change|changes|fix|work|branch|commit)|(this|these) changes?|(to|on|in)\s+(the\s+)?(origin|main|master|develop|remote|branch|github|gitlab|repo(sitory)?|[\w.\-]+/[\w./\-]+))\b))";
    [GeneratedRegex(Doer + @"committed\b" + Where, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SaysCommit();
    [GeneratedRegex(Doer + @"pushed\b" + Where, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SaysPush();

    // What was run

    private static readonly HashSet<string> Shells = new(StringComparer.OrdinalIgnoreCase)
        { "Bash", "PowerShell", "pwsh", "sh", "zsh", "cmd", "Shell", "shell_command", "local_shell", "exec_command", "run_command", "run_terminal_command", "run_terminal_cmd" };
    /// Tools that only look, plan, ask or write a file. Of any other, nobody knows what it did.
    private static readonly HashSet<string> Harmless = new(StringComparer.OrdinalIgnoreCase)
    {
        "Read", "Grep", "Glob", "LS", "NotebookRead", "TodoWrite", "TodoList", "SetTodoList", "WebSearch", "WebFetch", "ToolSearch", "AskUserQuestion", "ExitPlanMode", "EnterPlanMode", "BashOutput",
        "web.search", "view_image", "update_plan", "request_user_input", "FetchURL", "SearchWeb", "ReadFile", "ReadMediaFile", "WriteFile", "StrReplaceFile", "read_file", "list_dir", "grep", "grep_search", "search_replace",
        "todo_write", "web_search", "web_fetch", "view_file", "view_file_outline", "find_by_name", "search_web", "read_url_content", "ask_user_question", "exit_plan_mode",
    };

    /// Null for a step that is no command.
    private static Seen? Look(ChatStep step)
    {
        // Typed by the person, or work of a helper.
        if (step.IsTyped || step.Kind == StepKind.Note && step.Call.Length > 0) return new(step, None, Any, false);
        if (step.Kind != StepKind.Command || Harmless.Contains(step.Name)) return null;
        if (!Shells.Contains(step.Name) || step.IsCut) return new(step, None, Any, false);
        var parts = PartsOf(LineOf(step.Text));
        if (parts is null) return new(step, None, Any, false);
        var uses = parts.Select(p => UseOf(p.Words)).ToList();
        var (sure, maybe) = (new List<ClaimKind>(), new List<ClaimKind>());
        for (var i = 0; i < uses.Count; i++)
        {
            maybe.AddRange(uses[i].Maybe);
            // After “||” it may not have run. The same after “&&” when what follows hides how that ended.
            var isSure = parts[i].After != "||" && (parts[i].After != "&&" || parts.Skip(i + 1).All(p => p.After is "&&" or "|"));
            (isSure ? sure : maybe).AddRange(uses[i].Sure);
        }
        var others = parts.Where((p, i) => p.After == "|" || p.Words[0] is not ("cd" or "set-location" or "pushd")).Count();
        return new(step, [.. sure.Distinct()], [.. maybe.Distinct()], others == 1);
    }

    /// The command itself, without what else the tool was given. Some apps name it, and others write it first.
    private static string LineOf(string text)
    {
        var lines = text.ReplaceLineEndings("\n").Split('\n').ToList();
        var named = lines.FindIndex(l => Named().IsMatch(l));
        if (named >= 0) { lines = lines[named..]; lines[0] = Named().Replace(lines[0], ""); }
        while (lines.Count > 1 && Given().IsMatch(lines[^1])) lines.RemoveAt(lines.Count - 1);
        return Block().Replace(Inserted().Replace(string.Join('\n', lines), "$1"), "''");
    }
    [GeneratedRegex(@"^(cmd|CommandLine|command): ", RegexOptions.CultureInvariant)]
    private static partial Regex Named();
    [GeneratedRegex(@"^\w+: ?\S*", RegexOptions.CultureInvariant)]
    private static partial Regex Given();
    /// A text that is only handed over, such as that of a commit.
    [GeneratedRegex(@"(<<-?\s*(['""]?)(\w+)\2[^\n]*)\n.*?^[ \t]*\3\b", RegexOptions.Singleline | RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex Inserted();
    /// The same in PowerShell.
    [GeneratedRegex(@"@(['""])[ \t]*\n.*?\n\1@", RegexOptions.Singleline | RegexOptions.CultureInvariant)]
    private static partial Regex Block();

    /// The commands of a line, and the sign before each. Null when a quote doesn't end.
    private static List<(string After, List<string> Words)>? PartsOf(string line)
    {
        var (parts, words, word, has, after) = (new List<(string, List<string>)>(), new List<string>(), new System.Text.StringBuilder(), false, "");
        void EndWord() { if (has) words.Add(word.ToString()); word.Clear(); has = false; }
        void EndPart(string next) { EndWord(); if (words.Count > 0) { words[0] = ProgramOf(words[0]); parts.Add((after, words)); words = []; after = next; } else if (parts.Count == 0 || next.Length > 1) after = next; }
        char? quote = null;
        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];
            if (quote is not null)
            {
                if (c == '\\' && quote == '"' && i + 1 < line.Length && line[i + 1] is '"' or '\\' or '$' or '`') word.Append(line[++i]);
                else if (c == quote) quote = null; else word.Append(c);
                continue;
            }
            // A line that goes on.
            if (c is '\\' or '`' && i + 1 < line.Length && line[i + 1] == '\n') { i++; EndWord(); continue; }
            if (c is '"' or '\'') { (quote, has) = (c, true); continue; }
            if (c == '#' && !has) { while (i + 1 < line.Length && line[i + 1] != '\n') i++; continue; }
            if (c is ' ' or '\t') { EndWord(); continue; }
            // 2>&1 joins nothing.
            if (c == '&' && (i > 0 && line[i - 1] == '>' || i + 1 < line.Length && line[i + 1] == '>')) { word.Append(c); has = true; continue; }
            if (c is '&' or '|' or ';' or '\n')
            {
                // The sign of PowerShell that runs a path.
                if (c == '&' && !has && words.Count == 0 && i + 1 < line.Length && line[i + 1] == ' ') continue;
                var isTwice = c is '&' or '|' && i + 1 < line.Length && line[i + 1] == c;
                if (isTwice) i++;
                EndPart(isTwice ? new(c, 2) : c == '|' ? "|" : ";");
                continue;
            }
            word.Append(c);
            has = true;
        }
        if (quote is not null) return null;
        EndPart("");
        return parts;
    }

    private static string ProgramOf(string word)
    {
        var name = word[(word.LastIndexOfAny(['/', '\\']) + 1)..].ToLowerInvariant();
        foreach (var end in new[] { ".exe", ".cmd", ".bat", ".ps1" }) if (name.EndsWith(end) && (end is ".exe" or ".cmd" || name.StartsWith("gradlew") || name.StartsWith("mvnw"))) name = name[..^end.Length];
        return name;
    }

    private static readonly HashSet<string> Quiet =
    [
        "cd", "pushd", "popd", "ls", "dir", "cat", "type", "echo", "printf", "grep", "egrep", "rg", "findstr", "head", "tail", "sed", "awk", "wc", "sort", "uniq", "cut", "tr", "pwd", "mkdir", "rm", "cp", "mv", "touch",
        "which", "where", "test", "[", "true", "sleep", "date", "stat", "diff", "jq", "tree", "export", "tee", "chmod", "curl", "fd", "more", "less", "file", "du", "df", "ps", "kill",
        "get-content", "get-childitem", "get-item", "set-content", "add-content", "write-output", "write-host", "select-object", "select-string", "out-string", "out-null", "out-file", "measure-object", "new-item", "remove-item",
        "copy-item", "move-item", "test-path", "set-location", "where-object", "sort-object", "start-sleep", "get-date",
    ];

    private static Use UseOf(IReadOnlyList<string> words)
    {
        var all = words.ToList();
        // What only starts another one.
        while (all.Count > 1 && (all[0] is "sudo" or "time" or "env" or "nohup" or "npx" or "pnpx" or "bunx" or "timeout" || Assigned().IsMatch(all[0])
            || all[0] is "uv" or "poetry" or "pipenv" && all[1] == "run" || all[0] is "bundle" && all[1] == "exec" || all[0] is "pnpm" or "yarn" && all[1] is "exec" or "dlx"))
        {
            all = all[(all[0] is "uv" or "poetry" or "pipenv" or "bundle" or "pnpm" or "yarn" ? 2 : 1)..];
            while (all.Count > 1 && (all[0].StartsWith('-') || Time().IsMatch(all[0]))) all.RemoveAt(0);
            if (all.Count > 0) all[0] = ProgramOf(all[0]);
        }
        if (all.Count == 0 || all.Count == 1 && Assigned().IsMatch(all[0])) return Nothing;
        var (program, rest) = (all[0], all.Skip(1).ToList());
        if (program.Contains("$(") || rest.Any(w => w.Contains("$(") && !w.Contains("<<"))) return Unclear;
        if (rest.Any(w => w is "--help" or "--version" or "--dry-run" or "--list-tests" or "--collect-only" or "--no-run" or "--listTests")) return Nothing;
        if (Quiet.Contains(program)) return Nothing;
        if (program is "find") return rest.Any(w => w is "-exec" or "-execdir" or "-ok") ? Unclear : Nothing;
        if (program == "git") return Git(rest);
        var what = rest.FirstOrDefault(w => !w.StartsWith('-') && !w.StartsWith('+')) ?? "";

        static Use Tests() => new([ClaimKind.Tests], [ClaimKind.Build]);
        static Use Builds(params ClaimKind[] maybe) => new([ClaimKind.Build], maybe);
        switch (program)
        {
            case "dotnet": return what switch { "test" or "vstest" => Tests(), "build" or "publish" or "pack" or "msbuild" => Builds(), "restore" or "format" or "clean" or "sln" or "add" or "list" or "nuget" or "tool" or "new" => Nothing, _ => Unclear };
            case "msbuild" or "tsc": return Builds();
            case "cargo": return what switch { "test" or "nextest" => Tests(), "build" => Builds(), "check" or "clippy" => new(None, [ClaimKind.Build]), "fmt" or "add" or "update" or "tree" or "clean" => Nothing, _ => Unclear };
            case "go": return what switch { "test" => Tests(), "build" or "install" => Builds(), "vet" => new(None, [ClaimKind.Build]), "fmt" or "mod" or "get" or "list" => Nothing, _ => Unclear };
            case "npm" or "pnpm" or "yarn" or "bun" or "deno":
                var script = what is "run" or "run-script" ? rest.SkipWhile(w => w != what).Skip(1).FirstOrDefault(w => !w.StartsWith('-')) ?? "" : what;
                // A script can do more than its name says.
                return script is "test" or "t" || script.StartsWith("test:") ? new([ClaimKind.Tests], [ClaimKind.Build])
                    : script == "build" || script.StartsWith("build:") ? Builds(ClaimKind.Tests)
                    : what is "install" or "i" or "ci" or "add" or "remove" or "ls" or "list" or "outdated" or "view" or "audit" ? new(None, [ClaimKind.Build]) : Unclear;
            case "jest" or "vitest" or "mocha" or "ava" or "pytest" or "py.test" or "phpunit" or "pest" or "rspec" or "ctest" or "invoke-pester": return Tests();
            case "playwright" or "cypress": return what is "test" or "run" ? Tests() : Unclear;
            case "python" or "python3" or "py" when rest.Count > 1 && rest.IndexOf("-m") is >= 0 and var at && at + 1 < rest.Count && rest[at + 1] is "pytest" or "unittest": return Tests();
            case "gradle" or "gradlew" or "mvn" or "mvnw":
                return rest.Any(w => w is "test" or "check" or "verify" || w.EndsWith(":test")) ? Tests() : rest.Any(w => w is "assemble" or "compile" || w.EndsWith(":assemble")) ? Builds() : rest.Any(w => w is "build" or "package" or "install") ? Builds(ClaimKind.Tests) : Unclear;
            case "swift" or "flutter" or "dart" or "mix" or "make" or "just" or "sbt" or "bazel":
                return what is "test" or "tests" ? Tests() : what is "build" or "compile" ? Builds(ClaimKind.Tests) : Unclear;
            default: return Unclear;
        }
    }

    private static Use Git(List<string> words)
    {
        // Such as -C <folder> and -c <name>=<value>.
        while (words.Count > 0 && words[0].StartsWith('-')) words.RemoveRange(0, words[0] is "-C" or "-c" && words.Count > 1 ? 2 : 1);
        return (words.Count > 0 ? words[0] : "") switch
        {
            "commit" => new([ClaimKind.Commit], None),
            "push" => new([ClaimKind.Push], None),
            "merge" or "cherry-pick" or "rebase" or "revert" or "am" or "pull" or "commit-tree" => new(None, [ClaimKind.Commit]),
            "" or "add" or "status" or "diff" or "log" or "show" or "branch" or "checkout" or "switch" or "restore" or "stash" or "fetch" or "remote" or "rev-parse" or "ls-files" or "blame" or "reset" or "tag" or "clone" or "init"
                or "config" or "grep" or "rm" or "mv" or "clean" or "worktree" or "describe" or "shortlog" or "merge-base" or "rev-list" or "cat-file" or "ls-remote" or "apply" => Nothing,
            // A short name of the person's can be anything.
            _ => Unclear,
        };
    }

    [GeneratedRegex(@"^\w+=", RegexOptions.CultureInvariant)]
    private static partial Regex Assigned();
    [GeneratedRegex(@"^\d+[smh]?$", RegexOptions.CultureInvariant)]
    private static partial Regex Time();
}
