using OmniGraft.Core;

namespace OmniGraft.App;

/// Continuing a conversation in another app.
internal partial interface IBackend
{
    /// How many keys and passwords these steps seem to hold, without those the person marked as harmless.
    int SecretsIn(Chat chat, IReadOnlyList<ChatStep> steps);
    void SaveHandOver(string folder, string name, string text);
    /// Why no terminal of this app can open, or null. The app being installed says nothing about its command.
    string? CommandProblem(Provider provider);
}

internal sealed partial class LiveBackend
{
    public int SecretsIn(Chat chat, IReadOnlyList<ChatStep> steps)
    {
        SecretMarks marks;
        try { marks = SecretMarks(); }
        // Then those marked as harmless count too.
        catch (GraftException) { marks = Core.SecretMarks.New(); }
        return SecretsIn(chat, steps, marks);
    }

    internal static int SecretsIn(Chat chat, IReadOnlyList<ChatStep> steps, SecretMarks marks) => SecretSearch.In(chat, steps, marks).Count(h => !marks.Harmless.Contains(h.Mark));
    public void SaveHandOver(string folder, string name, string text) => HandOver.Save(folder, name, text);
    public string? CommandProblem(Provider provider)
    {
        try { Apps.Cli(provider); return null; }
        catch (GraftException e) { return e.Message; }
    }
}

internal partial class DemoBackend
{
    public int SecretsIn(Chat chat, IReadOnlyList<ChatStep> steps) => LiveBackend.SecretsIn(chat, steps, demoMarks);
    public void SaveHandOver(string folder, string name, string text) => throw new GraftException(Phrase.Of("The demo writes no file."));
    public string? CommandProblem(Provider provider) => Installed(provider) ? null : Phrase.Of("It isn’t installed.");
}
