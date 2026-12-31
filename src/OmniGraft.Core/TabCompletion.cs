using System.Globalization;
using System.Text;
using System.Text.Json;

namespace OmniGraft.Core;

/// <summary>Tab in PowerShell and Git Bash. The shell asks 'omnigraft complete' what fits, and puts one of the answers into the line. So an answer is always
/// written as the shell takes it for one plain word: a name or tag must never run something.</summary>
public static class TabCompletion
{
    /// Only for the lines below, not for a person.
    public const string Command = "complete";
    public const string PowerShell = "powershell", Bash = "bash";

    /// Of the questions and answers below. A line in a profile is never replaced, so another version gets no answer, and then the line changes nothing.
    public const string Version = "1";
    /// What the line asks for at the first Tab.
    public const string Load = "load";

    /// Makes the folder, without which Notepad can't save, and never the file, as that could empty one.
    public const string OpenProfile = "md (Split-Path $PROFILE) -Force; notepad $PROFILE";
    public const string AllowScripts = "Set-ExecutionPolicy -Scope CurrentUser RemoteSigned", UndoAllowScripts = "Set-ExecutionPolicy -Scope CurrentUser Undefined";

    /// The line for the profile. It starts nothing by itself. The first Tab behind omnigraft in a terminal asks omnigraft for the function that knows the rest, see Loaded,
    /// which takes the place of this one. So every update corrects it, and here is only what has to be right for good: without a whole answer of this version
    /// nothing changes, and the next Tab asks again. Only a program is asked, not a function or an alias of that name, which could do anything. The function comes as plain text, which virus protection can read, not in Base64.
    public static string Line(string shell) => shell switch
    {
        PowerShell => "Register-ArgumentCompleter -Native -CommandName omnigraft -ScriptBlock { param($word, $line, $at) " + Before + "try { $f = $null; try { "
            + "$t = [Text.Encoding]::ASCII.GetString([Console]::OutputEncoding.GetBytes((omnigraft.exe complete powershell " + Load + " " + Version + " 2>$null) -join \"`n\")).Trim(); "
            + "if ($t -cmatch '(?s)\\A# OmniGraft " + Version + "\\n.+\\n# OmniGraft end\\z') { $f = [scriptblock]::Create($t); Register-ArgumentCompleter -Native -CommandName omnigraft -ScriptBlock $f } } catch { $f = $null }; "
            + "if ($f) { return & $f $word $line $at }; " + Keep + " } " + After + " } # OmniGraft",
        Bash => "_omnigraft() { local f; COMPREPLY=(); f=$(command omnigraft complete bash " + Load + " " + Version + " 2>/dev/null </dev/null) || f=; "
            + "case \"$f\" in \": OmniGraft " + Version + "\"$'\\n'\"_omnigraft() {\"*$'\\n'\": OmniGraft end\") eval \"$f\" 2>/dev/null && _omnigraft \"$@\" || :;; esac; }; complete -F _omnigraft omnigraft omnigraft.exe # OmniGraft",
        _ => throw new ArgumentOutOfRangeException(nameof(shell)),
    };

    /// What stands around both functions for PowerShell, so that a Tab leaves $LASTEXITCODE and $Error as they were, and makes no $LASTEXITCODE. A count of errors wouldn't do, as the oldest
    /// go when there are many. In constrained language nothing of this works, so all is left to PowerShell before anything can fail.
    private const string Before = "if ($ExecutionContext.SessionState.LanguageMode -ne 'FullLanguage') { return }; Set-StrictMode -Off; $ErrorActionPreference = 'SilentlyContinue'; "
            + "$h = Get-Variable LASTEXITCODE -Scope Global -ErrorAction Ignore; $e = $global:LASTEXITCODE; $q = @($global:Error); ",
        After = "finally { if ($h) { $global:LASTEXITCODE = $e } else { Remove-Variable LASTEXITCODE -Scope Global -ErrorAction Ignore -WhatIf:$false -Confirm:$false }; $global:Error.Clear(); $global:Error.AddRange($q) }";
    /// Without any offer PowerShell would put in files. So what it is about to replace is given back, letter for letter. Only PowerShell knows what that is, behind a comma or a colon for one,
    /// so it is asked, about the same command under another name, for which there is always the offer x. That name is a path, as PowerShell looks through all modules for a word.
    /// Nothing says "I am asking" that could stay behind, and this function can't come to ask itself. Where PowerShell replaces nothing it takes no empty text, and gets a space.
    /// CompletionResult.Null is no way out: PSReadLine can't read it.
    private const string Keep = "Register-ArgumentCompleter -Native -CommandName omnigraft-tab -ScriptBlock { 'x' }; $c = $line.CommandElements[0].Extent; $b = $c.StartOffset; $n = '.\\omnigraft-tab'; $d = $n.Length - $c.EndOffset + $b; "
        + "$s = $line.Extent.StartScriptPosition.GetFullScript().PadRight($at); $r = [Management.Automation.CommandCompletion]::CompleteInput($s.Remove($b, $c.EndOffset - $b).Insert($b, $n), $at + $d, $null); "
        + "if (!$r -or $r.ReplacementIndex -lt 0) { return }; $t = $s.Substring($r.ReplacementIndex - $d, $r.ReplacementLength); if (!$t) { $t = ' ' }; [Management.Automation.CompletionResult]::new($t, $t, 'ParameterValue', $t)";

    /// The function that the line asks for. Only plain letters, and an even number of them for PowerShell: where a profile chose UTF-16 for what programs write, two become one, and the line parts them again.
    /// The answers to PowerShell are Base64, because version 5.1 loses quotes on the way to a program, and letters on the way back. Each line of one that begins with = is an offer,
    /// "files" leaves it to PowerShell, and the rest is for later. For bash = is an offer and + an option of compopt.
    public static string Loaded(string shell)
    {
        var text = (shell == PowerShell ? $$"""
            # OmniGraft {{Version}}
            param($word, $line, $at)
            {{Before}}
            try {
                $u = [Text.Encoding]::UTF8; $a = ''
                try {
                    $ask = "$($PSVersionTable.PSVersion)`0$($at - $line.Extent.StartOffset)`0$word`0$line"
                    $r = (omnigraft.exe complete powershell {{Version}} ([Convert]::ToBase64String($u.GetBytes($ask))) 2>$null) -join ''
                    if ($r) { $a = $u.GetString([Convert]::FromBase64String([Text.Encoding]::ASCII.GetString([Console]::OutputEncoding.GetBytes($r)))) }
                } catch { }
                if ($a -ceq 'files') { return }
                $o = @($a -split "`n" | Where-Object { $_ -like '=*' } | ForEach-Object { $p = $_.Substring(1) -split "`t"; [Management.Automation.CompletionResult]::new($p[0], $p[1], 'ParameterValue', $p[2]) })
                if ($o) { return $o }
                {{Keep}}
            }
            {{After}}
            # OmniGraft end
            """ : $$"""
            : OmniGraft {{Version}}
            _omnigraft() {
              local a l
              COMPREPLY=()
              # Without the variable, Git Bash would change what looks like a path. A process substitution would change $!.
              a=$(MSYS2_ARG_CONV_EXCL='*' command omnigraft complete bash {{Version}} "$BASH_VERSION" "${COMP_LINE:0:COMP_POINT}" "${COMP_LINE:COMP_POINT}" "$2" 2>/dev/null </dev/null) || a=
              while IFS= read -r l; do case "$l" in =*) COMPREPLY+=("${l#=}");; +*) compopt -o "${l#+}" || :;; esac; done <<< "$a"
              return 0
            }
            : OmniGraft end
            """).ReplaceLineEndings("\n");
        return shell == PowerShell && text.Length % 2 != 0 ? text + "\n" : text;
    }

    /// Whether a text can be offered at all: nothing that a terminal would obey or not show, and nothing that omnigraft would take for an option.
    public static bool IsFit(string text) => text.Length > 0 && text[0] != '-' && IsSeen(text);

    private static bool IsSeen(string text)
    {
        var isPicture = false;
        foreach (var r in text.EnumerateRunes())
        {
            var kind = Rune.GetUnicodeCategory(r);
            if (r == Rune.ReplacementChar || kind is UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.Surrogate or UnicodeCategory.PrivateUse or UnicodeCategory.OtherNotAssigned
                or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator || kind == UnicodeCategory.SpaceSeparator && r.Value != ' ') return false;
            // These count as letters, marks or pictures, and show nothing. The last one chooses the colours of the picture before it.
            if (r.Value is 0x034F or 0x115F or 0x1160 or 0x17B4 or 0x17B5 or (>= 0x180B and <= 0x180F) or 0x2800 or 0x3164 or 0xFFA0 or (>= 0xFE00 and <= 0xFE0E) or (>= 0xE0000 and <= 0xE0FFF)
                || r.Value == 0xFE0F && !isPicture) return false;
            isPicture = kind == UnicodeCategory.OtherSymbol;
        }
        return true;
    }

    /// One word for PowerShell, or null when Windows PowerShell would hand it on changed. Quote is the one that was typed, which stays where that is possible.
    public static string? ForPowerShell(string text, char quote = '\0')
    {
        if (text.Contains('"') || text.EndsWith('\\')) return null;
        // A digit first could make a number of it.
        var name = text.StartsWith(@".\", StringComparison.Ordinal) ? text[2..] : text;
        if (quote == '\0' && name.Length > 0 && (char.IsAsciiLetter(name[0]) || name[0] == '_') && name.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '.')) return text;
        if (quote == '"' && text.AsSpan().IndexOfAny("$`\u201C\u201D\u201E") < 0) return $"\"{text}\"";
        var word = new StringBuilder("'");
        // It takes the curly ones for the same sign.
        foreach (var c in text) word.Append(c, c is '\'' or (>= '\u2018' and <= '\u201B') ? 2 : 1);
        return word.Append('\'').ToString();
    }

    /// One word for bash, or the rest of one. Within an open quote, only what means nothing there. Null for that and for what Git Bash would change.
    public static string? ForBash(string text, char quote)
    {
        if (!IsKept(text)) return null;
        if (quote != '\0') return text.AsSpan().IndexOfAny(quote == '\'' ? "'" : "\"$`\\!") < 0 ? text : null;
        var word = new StringBuilder();
        foreach (var c in text)
        {
            if (IsSpecial(c)) word.Append('\\');
            word.Append(c);
        }
        return word.ToString();
    }

    private static bool IsSpecial(char c) => char.IsAscii(c) && !char.IsAsciiLetterOrDigit(c) && c is not ('_' or '.' or '/' or '+' or ',' or '-');

    /// Whether Git Bash hands a word on as it is. It makes a Windows path of what looks like one of its own, such as /client or a=/b, however it is quoted.
    public static bool IsKept(string text)
    {
        for (var (i, last) = (0, text.LastIndexOf('/')); i <= last; i++)
            if (text[i] == '/' ? i == 0 || !char.IsLetterOrDigit(text[i - 1]) : !char.IsLetterOrDigit(text[i]) && text[i] is not (' ' or '_' or '-' or '.')) return false;
        return true;
    }

    /// Several words for bash, which puts in what they begin with in common. That must not end between a backslash and its sign, so where all go on
    /// with signs that need one, those that differ from the first get quotes.
    public static IReadOnlyList<string> ForBash(IReadOnlyList<string> texts)
    {
        var common = Common(texts);
        var isSplit = texts.Count > 1 && texts.All(t => t.Length > common && IsSpecial(t[common]));
        return [.. texts.Select(t => (Text: t, Word: ForBash(t, '\0'))).Where(t => t.Word is not null).Select(t => !isSplit || t.Text[common] == texts[0][common] ? t.Word!
            : ForBash(t.Text[..common], '\0') + (t.Text[common] == '\'' ? "\"'\"" : $"'{t.Text[common]}'") + ForBash(t.Text[(common + 1)..], '\0'))];
    }

    /// How many signs all of them begin with.
    public static int Common(IReadOnlyList<string> texts) => texts.Count == 0 ? 0 : texts.Aggregate(texts[0].Length, (n, t) => texts[0].AsSpan(0, n).CommonPrefixLength(t));

    /// The words before the last one, and the last one up to the cursor. Raw is how that was typed. Quote is, in bash, the one still open in it, and in PowerShell the one it began with.
    /// Not IsCertain when only the shell knows what it would replace or what the word is: then nothing may be offered.
    /// IsTarget where it is the file behind > or <.
    public sealed record Typed(IReadOnlyList<string> Words, string Last, string Raw, char Quote, bool IsCertain, bool IsTarget);

    /// The command at the cursor of a whole line.
    public static Typed Read(string line, int at, bool isBash)
    {
        // PowerShell leaves out the spaces at the end.
        if (at > line.Length) line = line.PadRight(at);
        var behind = line[at..];
        line = line[..at];
        var (words, word, start, quote, first, isOdd, isClosed, isUnsure, arrows) = (new List<string>(), new StringBuilder(), -1, '\0', '\0', false, false, false, 0);
        for (var i = 0; i < line.Length; i++)
        {
            var c = !isBash && line[i] is >= '\u2018' and <= '\u201B' ? '\'' : !isBash && line[i] is >= '\u201C' and <= '\u201E' ? '"' : line[i];
            // What goes to a file or comes from one is no word of the command, and neither is a number or sign right before it.
            if (quote == '\0' && (c is '>' or '<' || c == '&' && i + 1 < line.Length && line[i + 1] == '>'))
            {
                if (start >= 0 && arrows == 0 && !(word.Length > 0 && line[start..i] is var number && (number == "*" || number.All(char.IsAsciiDigit)))) words.Add(word.ToString());
                (start, first, isOdd, isClosed) = (-1, '\0', false, false);
                word.Clear();
                // Two of < bring text and not a file.
                var from = i;
                while (i + 1 < line.Length && line[i + 1] is '>' or '<' or '&' or '|') i++;
                arrows = line[from..(i + 1)].Count(a => a == '<') > 1 ? 2 : 1;
                continue;
            }
            if (quote == '\0' && (c is ' ' or '\t' or '\r' or '\n' or ';' or '|' or '&'))
            {
                if (start >= 0 && arrows == 0) words.Add(word.ToString());
                isUnsure |= !isBash && start >= 0 && line[i - 1] == ',';
                if (start >= 0 || c is not (' ' or '\t')) arrows = 0;
                if (c is not (' ' or '\t')) (words, isUnsure) = ([], false);
                (start, first, isOdd, isClosed) = (-1, '\0', false, false);
                word.Clear();
                continue;
            }
            // In PowerShell a list goes on behind a comma, also after a space.
            isUnsure |= !isBash && quote == '\0' && start < 0 && c == ',';
            // PowerShell begins another word behind a closing quote.
            if (isClosed) (isOdd, isUnsure) = (true, isUnsure || !isBash);
            if (start < 0) start = i;
            var escapes = isBash ? c == '\\' && quote != '\'' : c == '`' && quote != '\'';
            if (escapes && i + 1 < line.Length && !(isBash && quote == '"' && !"\"\\$`".Contains(line[i + 1]))) word.Append(line[++i]);
            else if (escapes && i + 1 == line.Length) isOdd = true;
            else if (quote == '\0' && (c is '\'' or '"'))
            {
                quote = c;
                if (i == start) first = c;
                else isOdd |= !isBash;
            }
            else if (c == quote && quote != '\0')
            {
                if (!isBash && i + 1 < line.Length && line[i + 1] == line[i]) word.Append(line[++i]);
                else (quote, isClosed) = ('\0', true);
            }
            else
            {
                isOdd |= quote != '\'' && (c is '$' or '`') || quote == '\0' && (c is '(' or ')' or '{' or '}' || !isBash && (c is ',' or '@' or '#'));
                word.Append(line[i]);
            }
        }
        var last = word.ToString();
        var isAtEnd = behind.Length == 0 || quote == '\0' && behind[0] is ' ' or '\t' or '\r' or '\n' or ';' or '|' or '&' or ')' or '}';
        // Bash replaces only what stands behind a closed quote.
        return new(words, last, start < 0 ? "" : line[start..], isBash ? quote : first, isAtEnd && !isOdd && !isUnsure && !(isBash && isClosed) && IsSeen(last) && arrows == 0, arrows == 1);
    }

    public static readonly Provider[] Apps = Enum.GetValues<Provider>();

    /// An account as far as Tab needs it.
    public sealed record Known(Provider App, string Name, bool IsOnlyRead, IReadOnlyList<string> Tags)
    {
        /// Its folder is never deleted.
        public bool KeepsFolder { get; init; }
    }

    /// The accounts as they are saved now, each app's own first. Reads each file once and waits for none, as somebody waits for the answer. What can't be read is left out.
    /// While names are hidden, or when that isn't known, only the apps' own accounts are there, and no tags.
    public static IReadOnlyList<Known> Accounts(string root, bool withTags)
    {
        var usual = Apps.Select(p => new Known(p, Account.DefaultName, false, [])).ToList();
        if (Hides(root)) return usual;
        var saved = NewerApps.Both("accounts.json").SelectMany(f => Items(root, f)).Select(a => (App: App(a), Name: Text(a, "Name"), Its: a)).Where(a => a.App is not null && AccountStore.IsName(a.Name)).ToList();
        static bool Is(JsonElement account, string name) => account.Field(name) is { ValueKind: JsonValueKind.True };
        // As Account.IsPersonsFolder has it.
        static bool IsPersons(JsonElement account) => Is(account, "InPersonsHome") || Is(account, "Imported") && Text(account, "DataDir") is { Length: > 0 } data && data.Equals(Text(account, "HomeDir"), StringComparison.OrdinalIgnoreCase);
        var known = saved.Select(a => (a.Its, Known: new Known(a.App!.Value, a.Name, Is(a.Its, "LimitsOnly"), []) { KeepsFolder = Is(a.Its, "LimitsOnly") || IsPersons(a.Its) })).ToList();
        if (!withTags) return [.. usual, .. known.Select(k => k.Known)];
        var (defaults, more) = (NewerApps.Both("defaults.json").SelectMany(f => Items(root, f)).ToList(), Items(root, "tags.json"));
        var tags = more.Where(t => t.Field("Tags") is { ValueKind: JsonValueKind.Array }).ToLookup(t => (App: Text(t, "App"), Folder: Text(t, "Folder").ToUpperInvariant(), Created: Date(t)), t => t.GetProperty("Tags").EnumerateArray().Where(v => v.ValueKind == JsonValueKind.String).Select(v => v.GetString()!));
        IReadOnlyList<string> Of(Provider app, JsonElement account) => [.. new[] { Text(account, "Group") }.Concat(tags[(Providers.Key(app), Text(account, "DataDir").ToUpperInvariant(), Date(account))].SelectMany(t => t)).Where(IsFit).Distinct(AccountTags.Same)];
        usual = [.. usual.Select(u => u with { Tags = Of(u.App, defaults.FirstOrDefault(d => App(d) == u.App)) })];
        return [.. usual, .. known.Select(k => k.Known with { Tags = Of(k.Known.App, k.Its) })];
    }

    private static Provider? App(JsonElement account)
    {
        var word = Text(account, "Provider");
        foreach (var app in Apps) if (word.Equals(Providers.Key(app), StringComparison.OrdinalIgnoreCase)) return app;
        return null;
    }

    private static string Text(JsonElement item, string name) => item.Field(name) is { ValueKind: JsonValueKind.String } text ? text.GetString()! : "";
    private static long Date(JsonElement item) => item.Field("Created") is { ValueKind: JsonValueKind.String } text && text.TryGetDateTimeOffset(out var date) ? date.UtcTicks : 0;

    private static bool Hides(string root)
    {
        try { return Open(root, "settings.json") is { } its && its.Field("HideNames") is not (null or { ValueKind: JsonValueKind.False }); }
        catch (Exception e) when (IsUnreadable(e)) { return true; }
    }

    private static IReadOnlyList<JsonElement> Items(string root, string name)
    {
        try { return Open(root, name) is { ValueKind: JsonValueKind.Array } all ? [.. all.EnumerateArray().Where(i => i.ValueKind == JsonValueKind.Object)] : []; }
        catch (Exception e) when (IsUnreadable(e)) { return []; }
    }

    private static bool IsUnreadable(Exception e) => e is IOException or UnauthorizedAccessException || StrictJson.IsDamage(e);

    /// Null without the file.
    private static JsonElement? Open(string root, string name)
    {
        // Most people don't have all of them, and an exception takes longer than the rest.
        if (!File.Exists(Path.Combine(root, name))) return null;
        try
        {
            using var file = new FileStream(Path.Combine(root, name), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (file.Length > 1 << 22) throw new FormatException();
            var bytes = new byte[file.Length];
            file.ReadExactly(bytes);
            return StrictJson.Parse(bytes);
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return null; }
    }
}
