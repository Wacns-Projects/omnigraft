namespace OmniGraft.Core;

/// <summary>Which words the terminal options of an account take for themselves. Any other word would be the first message, which the app sends as soon as it opens. Only what an app is known
/// to take counts, so a word behind an option that isn't known here may be a message. As on code.claude.com/docs/en/cli-reference and moonshotai.github.io/kimi-code, and in the public source of
/// Codex and Grok, seen on 28 December 2026.</summary>
internal static class OptionWords
{
    private enum Takes { None, One, OneOrNone, Several }

    private static readonly Dictionary<Provider, (string[] One, string[] OneOrNone, string[] Several, string[] Send)> Known = new()
    {
        [Provider.Claude] = (["--advisor", "--agent", "--agents", "--append-subagent-system-prompt", "--append-subagent-system-prompt-file", "--append-system-prompt", "--append-system-prompt-file", "--autocompact", "--debug-file",
                "--effort", "--fallback-model", "--model", "--name", "-n", "--permission-mode", "--permission-prompt-tool", "--plugin-dir", "--remote-control-session-name-prefix", "--setting-sources", "--settings",
                "--system-prompt", "--system-prompt-file", "--system-prompt-snapshot", "--teammate-mode"],
            ["--worktree", "-w"], ["--add-dir", "--allowedTools", "--allowed-tools", "--betas", "--disallowedTools", "--disallowed-tools", "--mcp-config", "--tools"], ["--print", "-p"]),
        [Provider.ChatGpt] = (["--add-dir", "--ask-for-approval", "-a", "--cd", "-C", "--config", "-c", "--disable", "--enable", "--env", "--local-provider", "--model", "-m", "--profile", "-p", "--remote", "--remote-auth-token-env",
                "--sandbox", "-s"],
            [], ["--image", "-i"], []),
        [Provider.Kimi] = (["--add-dir", "--agent", "--agent-file", "--model", "-m", "--skills-dir", "--worktree-base"], ["--worktree", "-w"], [], ["--prompt", "-p"]),
        [Provider.Grok] = (["--agent", "--agents", "--allow", "--allowedTools", "--append-system-prompt", "--cwd", "--debug-file", "--deny", "--disallowedTools", "--disallowed-tools", "--effort", "--leader-socket", "--max-turns",
                "--model", "-m", "--permission-mode", "--reasoning-effort", "--ref", "--rules", "--sandbox", "--system-prompt", "--system-prompt-override", "--tools", "--worktree-ref"],
            ["--worktree", "-w"], [], ["--single", "--print", "-p", "--prompt-json", "--prompt-file"]),
    };

    public static bool MayHoldMessage(Provider app, IReadOnlyList<string> options)
    {
        for (var i = 0; i < options.Count; i++)
        {
            var word = options[i];
            if (!word.StartsWith('-')) return true;
            // A value can stand in the same word: --model=x, and -mx for the letter of a short one.
            var end = word.StartsWith("--", StringComparison.Ordinal) ? word.IndexOf('=') : word.Length > 2 ? 2 : -1;
            var (takes, sends) = Of(app, end < 0 ? word : word[..end]);
            if (sends) return true;
            if (end >= 0)
            {
                if (takes == Takes.None) return true;
                continue;
            }
            if (takes == Takes.None) continue;
            // An app can take the next option for the value, and then what stands behind that one is left over.
            if (!HasValue(i + 1)) { if (takes != Takes.OneOrNone) return true; continue; }
            i++;
            while (takes == Takes.Several && HasValue(i + 1)) i++;
        }
        return false;

        bool HasValue(int at) => at < options.Count && !options[at].StartsWith('-');
    }

    private static (Takes Takes, bool Sends) Of(Provider app, string option) => !Known.TryGetValue(app, out var its) ? (Takes.None, false)
        : (its.One.Contains(option) ? Takes.One : its.OneOrNone.Contains(option) ? Takes.OneOrNone : its.Several.Contains(option) ? Takes.Several : Takes.None, its.Send.Contains(option));
}
