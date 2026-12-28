using OmniGraft.App;
using OmniGraft.Core;

namespace OmniGraft.AppTests;

internal sealed partial class FakeBackend
{
    /// Instead of the usual accounts.
    public IReadOnlyList<Account>? OnlyThese { get; set; }
    public Func<IReadOnlyList<ChatStep>, int> Secrets { get; set; } = _ => 0;
    public Exception? HandOverProblem { get; set; }
    public List<(string Folder, string Name, string Text)> HandedOver { get; } = [];
    public Dictionary<Provider, string> MissingCommands { get; } = [];
    public string? CommandProblem(Provider provider) => MissingCommands.GetValueOrDefault(provider);
    public int SecretsIn(Chat chat, IReadOnlyList<ChatStep> steps) => Secrets(steps);
    public void SaveHandOver(string folder, string name, string text) { if (HandOverProblem is { } e) throw e; HandedOver.Add((folder, name, text)); }
}
