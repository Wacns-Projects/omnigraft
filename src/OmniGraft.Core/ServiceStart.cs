using System.Collections;
using System.Text.Json;

namespace OmniGraft.Core;

/// <summary>Starts the command of an account with an API service instead of its sign-in. Everything goes with this one start: no file of Claude Code, Codex, Kimi or Grok is changed, so the sign-in is there again at the next start without it.</summary>
public static class ServiceStart
{
    internal const string Key = "OMNIGRAFT_SERVICE_KEY", Header = "OMNIGRAFT_SERVICE_HEADER_";
    /// Claude Code wants a word there for a service without a key, or it would take the sign-in.
    internal const string NoKey = "none";
    // These don't ask a model anything, and a sign-in must not meet the key of a service.
    private static readonly string[] Asides = ["auth", "login", "logout", "setup-token", "update", "upgrade", "install", "doctor", "mcp", "plugin", "plugins", "--version", "-v", "-V", "--help", "-h", "help", "completion"];

    /// Why the account can't use it, or null.
    public static string? WhyNot(Account account, ApiService its)
    {
        var app = Providers.Label(account.Provider);
        if (account.LimitsOnly || account.Provider == Provider.Antigravity) return Phrase.Of($"{app} can’t use another service.");
        if (!its.Fits(account.Provider)) return account.Provider == Provider.Claude ? Phrase.Of($"{its.Name} has no address for Claude Code.") : Phrase.Of($"{its.Name} has no OpenAI address, which {app} needs.");
        if (account.Provider == Provider.Kimi && its.Model.Length == 0 && its.CodexModel.Length == 0) return Phrase.Of($"Kimi needs the name of a model. Add one to {its.Name}.");
        if (account.Provider == Provider.Grok && account.IsDefault) return Phrase.Of("Grok uses a key only where nobody is signed in, so add an account for it.");
        return null;
    }

    internal static LaunchPlan With(LaunchPlan plan, Account account, ApiService its, IReadOnlyList<string> typed, IEnumerable<string> namesHere, Func<bool?> signedIn, Func<IReadOnlyList<string>> settings)
    {
        if (typed.Count > 0 && Asides.Contains(typed[0])) return plan;
        if (its.Problem() is { } wrong) throw new GraftException($"{its.Name}: {wrong}");
        if (WhyNot(account, its) is { } why) throw new GraftException(why);
        var secret = its.Reveal();
        var env = new Dictionary<string, string?>(plan.Environment, StringComparer.OrdinalIgnoreCase);
        // What is set on this PC or for the account would answer for the service, or send its key elsewhere.
        foreach (var name in namesHere.Concat(plan.Environment.Keys).Where(n => StandsIn(account.Provider, n)).ToList()) env[name] = null;
        switch (account.Provider)
        {
            case Provider.Claude: return plan with { Environment = Claude(env, plan.Arguments, its, secret, settings()) };
            case Provider.ChatGpt: return Codex(plan with { Environment = env }, env, its, secret);
            case Provider.Kimi:
                if (secret.Headers.Count > 0) throw new GraftException(Phrase.Of($"{its.Name} needs headers of its own, which Kimi can’t send."));
                var asClaude = its.ClaudeAddress.Length > 0;
                env["KIMI_MODEL_NAME"] = Bare((asClaude ? its.Model : its.CodexModel) is { Length: > 0 } model ? model : its.Model + its.CodexModel);
                env["KIMI_MODEL_PROVIDER_TYPE"] = asClaude ? "anthropic" : "openai";
                env["KIMI_MODEL_BASE_URL"] = asClaude ? its.ClaudeAddress : its.OpenAiAddress;
                env["KIMI_MODEL_API_KEY"] = secret.Key.Length > 0 ? secret.Key : NoKey;
                if (its.Context > 0) env["KIMI_MODEL_MAX_CONTEXT_SIZE"] = its.Context.ToString(System.Globalization.CultureInfo.InvariantCulture);
                return plan with { Environment = env };
            case Provider.Grok:
                if (secret.Headers.Count > 0) throw new GraftException(Phrase.Of($"{its.Name} needs headers of its own, which Grok can’t send."));
                if (signedIn() != false) throw new GraftException(Phrase.Of("Grok uses a key only where nobody is signed in. Sign this account out first, or add another one for the service."));
                env["GROK_MODELS_BASE_URL"] = its.OpenAiAddress;
                env[SavedKeys.GrokKey] = secret.Key.Length > 0 ? secret.Key : NoKey;
                if (its.CodexModel.Length > 0) env["GROK_DEFAULT_MODEL"] = Bare(its.CodexModel);
                return plan with { Environment = env };
            default: throw new GraftException(Phrase.Of($"{Providers.Label(account.Provider)} can’t use another service."));
        }
    }

    private static bool StandsIn(Provider app, string name) => !name.Contains("CA_CERT", StringComparison.OrdinalIgnoreCase) && app switch
    {
        // A model or an effort that the person chose stays, as long as the service has none of its own.
        Provider.Claude => SavedKeys.OfClaude.Contains(name, StringComparer.OrdinalIgnoreCase) || name.StartsWith("ANTHROPIC_", StringComparison.OrdinalIgnoreCase) && !name.Contains("MODEL", StringComparison.OrdinalIgnoreCase),
        Provider.ChatGpt => SavedKeys.OfCodex.Contains(name, StringComparer.OrdinalIgnoreCase) || name.StartsWith("OPENAI_", StringComparison.OrdinalIgnoreCase) || name.StartsWith("OMNIGRAFT_SERVICE_", StringComparison.OrdinalIgnoreCase),
        Provider.Kimi => name.StartsWith("KIMI_MODEL_", StringComparison.OrdinalIgnoreCase) || SavedKeys.OfKimi.Contains(name, StringComparer.OrdinalIgnoreCase),
        Provider.Grok => name.StartsWith("GROK_MODELS_", StringComparison.OrdinalIgnoreCase) || SavedKeys.OfGrok.Contains(name, StringComparer.OrdinalIgnoreCase),
        _ => false,
    };

    /// Its own token goes before the sign-in of the account: https://code.claude.com/docs/en/authentication. ANTHROPIC_API_KEY isn't used, because Claude Code asks about that one, and a no would lead back to the subscription.
    private static Dictionary<string, string?> Claude(Dictionary<string, string?> env, IReadOnlyList<string> arguments, ApiService its, ServiceSecret secret, IReadOnlyList<string> settings)
    {
        if (arguments.Any(a => a == "--settings" || a.StartsWith("--settings=", StringComparison.Ordinal) || a == "--managed-settings")) throw new GraftException(Phrase.Of("With a service, Claude Code can’t start with settings of its own (--settings), as they could change where the key goes."));
        if (settings.Count > 0) throw new GraftException(Phrase.Of($"Claude Code would not use {its.Name}, or would send its key elsewhere, because of these settings: {string.Join(Phrase.Comma, settings)}. Remove the variables for a key, an address or a provider there first."));
        env[SavedKeys.Address] = its.ClaudeAddress;
        env[SavedKeys.Token] = secret.Key.Length > 0 ? secret.Key : NoKey;
        var headers = secret.Headers.Select(h => $"{h.Name}: {h.Value}").Concat(its.KeyInHeader && secret.Key.Length > 0 ? [$"x-api-key: {secret.Key}"] : []).ToList();
        if (headers.Count > 0) env[SavedKeys.Headers] = string.Join('\n', headers);
        void Set(string name, string model) { if (model.Length > 0) env[name] = model; }
        Set("ANTHROPIC_MODEL", its.Model);
        Set("ANTHROPIC_DEFAULT_OPUS_MODEL", its.Opus);
        Set("ANTHROPIC_DEFAULT_SONNET_MODEL", its.Sonnet);
        Set("ANTHROPIC_DEFAULT_HAIKU_MODEL", its.Haiku);
        return env;
    }

    /// With a key variable of its own, Codex gives the service that key and never the ChatGPT sign-in, which stays as it is.
    private static LaunchPlan Codex(LaunchPlan plan, Dictionary<string, string?> env, ApiService its, ServiceSecret secret)
    {
        if (plan.Arguments.Any(a => a is "--oss" or "--local-provider" || a.Contains("model_provider", StringComparison.Ordinal))) throw new GraftException(Phrase.Of("The options of this start choose a provider of their own. Remove them, or use the account’s own sign-in."));
        const string mine = "model_providers.omnigraft.";
        List<string> set = ["model_provider='omnigraft'", mine + "name='OmniGraft'", $"{mine}base_url='{its.OpenAiAddress}'", mine + "wire_api='responses'", mine + "requires_openai_auth=false"];
        if (secret.Key.Length > 0) { env[Key] = secret.Key; set.Add($"{mine}env_key='{Key}'"); }
        foreach (var (header, i) in secret.Headers.Select((h, i) => (h, i))) { env[Header + i] = header.Value; set.Add($"{mine}env_http_headers.{header.Name}='{Header}{i}'"); }
        if (its.CodexModel.Length > 0) set.Add($"model='{Bare(its.CodexModel)}'");
        if (its.Context > 0) set.Add($"model_context_window={its.Context.ToString(System.Globalization.CultureInfo.InvariantCulture)}");
        return plan with { Arguments = [.. set.SelectMany(s => new[] { "-c", s }), .. plan.Arguments], Environment = env };
    }

    /// The mark for a long context is only for Claude Code.
    private static string Bare(string model) => model.EndsWith("[1m]", StringComparison.OrdinalIgnoreCase) ? model[..^4] : model;

    /// The files of Claude Code that choose a key, an address or a provider themselves, which counts more than what a start brings along. One that can't be read is among them.
    internal static IReadOnlyList<string> SettingsInTheWay(string home, string folder, (IReadOnlyList<string> Files, IReadOnlyList<string> Texts) managed)
    {
        var places = new List<string> { Path.Combine(home, "settings.json") };
        var usual = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        for (var (at, isFirst) = (new DirectoryInfo(folder), true); at is not null; at = at.Parent, isFirst = false)
        {
            // The one in the home folder is that of the usual account, unless somebody works there.
            if (!isFirst && at.FullName.Equals(usual, StringComparison.OrdinalIgnoreCase)) break;
            places.AddRange(new[] { "settings.json", "settings.local.json" }.Select(n => Path.Combine(at.FullName, ".claude", n)));
            if (Path.Exists(Path.Combine(at.FullName, ".git"))) break;
        }
        return [.. places.Concat(managed.Files).Distinct(StringComparer.OrdinalIgnoreCase).Where(IsInTheWay), .. managed.Texts.Any(t => Chooses(() => StrictJson.Parse(System.Text.Encoding.UTF8.GetBytes(t)))) ? [Phrase.Of("those of your organisation in Windows")] : Array.Empty<string>()];

        static bool IsInTheWay(string file) => File.Exists(file) && Chooses(() => StrictJson.Read(file, 1 << 22));
        static bool Chooses(Func<JsonElement> read)
        {
            // A program that hands over a key comes after the token, so it doesn't count.
            try { return SavedKeys.NamesIn(read()).Any(n => n != "apiKeyHelper"); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException || StrictJson.IsDamage(e)) { return true; }
        }
    }

    internal static IReadOnlyList<string> NamesHere() => [.. Environment.GetEnvironmentVariables().Cast<DictionaryEntry>().Select(e => (string)e.Key)];
}
