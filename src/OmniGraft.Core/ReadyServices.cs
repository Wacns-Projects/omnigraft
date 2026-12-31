namespace OmniGraft.Core;

/// <summary>Services with their addresses filled in, so that only the key is missing. From the pages of each maker, read on 1 January 2027.</summary>
public static class ReadyServices
{
    public static IReadOnlyList<ApiService> All { get; } =
    [
        // openrouter.ai/docs: guides for Claude Code and Codex.
        new()
        {
            Name = "OpenRouter", ClaudeAddress = "https://openrouter.ai/api", OpenAiAddress = "https://openrouter.ai/api/v1",
            Opus = "~anthropic/claude-opus-latest[1m]", Sonnet = "~anthropic/claude-sonnet-latest[1m]", Haiku = "~anthropic/claude-haiku-latest", CodexModel = "~openai/gpt-sol-latest",
            Balance = new("https://openrouter.ai/api/v1/credits", "data.total_credits - data.total_usage", "USD"),
        },
        // api-docs.deepseek.com: guides/anthropic_api, guides/responses_api, api/get-user-balance.
        new()
        {
            Name = "DeepSeek", ClaudeAddress = "https://api.deepseek.com/anthropic", OpenAiAddress = "https://api.deepseek.com", Model = "deepseek-v4-pro", Opus = "deepseek-v4-pro", Sonnet = "deepseek-flash", Haiku = "deepseek-flash", CodexModel = "deepseek-v4-pro",
            Balance = new("https://api.deepseek.com/user/balance", "balance_infos.0.total_balance", "balance_infos.0.currency"),
        },
        // platform.kimi.ai/docs: guide/claude-code-kimi, guide/codex-kimi, api/balance.
        new()
        {
            Name = "Kimi API", ClaudeAddress = "https://api.moonshot.ai/anthropic", OpenAiAddress = "https://api.moonshot.ai/v1", Model = "kimi-k3[1m]", Opus = "kimi-k3[1m]", Sonnet = "kimi-k3[1m]", Haiku = "kimi-k3[1m]", CodexModel = "kimi-k3.1-pro", Context = 1_048_576,
            Balance = new("https://api.moonshot.ai/v1/users/me/balance", "data.available_balance", "USD"),
        },
        // docs.z.ai/devpack/tool/claude.
        new() { Name = "Z.ai", ClaudeAddress = "https://api.z.ai/api/anthropic", Opus = "glm-5.4[1m]", Sonnet = "glm-5.4[1m]", Haiku = "glm-5.3-flash[1m]" },
        // platform.minimax.io/docs: m-plan/claude-code, m-plan/codex.
        new()
        {
            Name = "MiniMax", ClaudeAddress = "https://api.minimax.io/anthropic", OpenAiAddress = "https://api.minimax.io/v1", Model = "MiniMax-M4[1m]", Opus = "MiniMax-M4[1m]", Sonnet = "MiniMax-M4[1m]", Haiku = "MiniMax-M4[1m]", CodexModel = "MiniMax-M4", Context = 524_288,
            OtherHosts = ["https://api-us.minimax.io"],
        },
        // docs.x.ai/docs/api-reference. No address for Claude Code.
        new() { Name = "xAI", OpenAiAddress = "https://api.grok.com/v1" },
        new() { Name = "OpenAI API", OpenAiAddress = "https://api.openai.com/v1" },
        // docs.ollama.com and lmstudio.ai/docs. They run on this PC and need no key.
        new() { Name = "Ollama", ClaudeAddress = "http://localhost:11434", OpenAiAddress = "http://localhost:11434/v1" },
        new() { Name = "LM Studio", ClaudeAddress = "http://localhost:1234", OpenAiAddress = "http://localhost:1234/v1" },
    ];
}
