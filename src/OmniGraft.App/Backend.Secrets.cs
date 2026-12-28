using OmniGraft.Core;

namespace OmniGraft.App;

/// Keys and passwords that were left in conversations.
internal partial interface IBackend
{
    /// What the person marked as harmless, for the search that comes next.
    SecretMarks SecretMarks();
    SecretMarks MarkSecret(SecretMarks from, string mark, bool harmless);
    /// Shows it in its folder.
    void ShowSecretFile(string file);
    /// Also in the helper agents. Returns what wasn't read.
    SecretGaps FindSecrets(IReadOnlyList<Account> homes, IReadOnlyList<Chat> chats, SecretMarks marks, Action<IReadOnlyList<SecretHit>> found, IProgress<double> progress, CancellationToken cancel);
}

internal sealed partial class LiveBackend
{
    private HarmlessSecrets? harmless;
    private HarmlessSecrets Harmless => harmless ??= new(store.Root);
    public SecretMarks SecretMarks() => Harmless.Load();
    public SecretMarks MarkSecret(SecretMarks from, string mark, bool harmless) => Harmless.Change(from, mark, harmless);
    public void ShowSecretFile(string file)
    {
        if (!System.IO.File.Exists(file)) throw new GraftException(Phrase.Of("The file isn’t there any more."));
        using var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"/select,\"{file}\""));
    }
    public SecretGaps FindSecrets(IReadOnlyList<Account> homes, IReadOnlyList<Chat> chats, SecretMarks marks, Action<IReadOnlyList<SecretHit>> found, IProgress<double> progress, CancellationToken cancel) =>
        Reading.In(cancel, cancel => SecretSearch.Find(homes, chats, marks, found, progress, cancel), isAsked: true);
}

internal partial class DemoBackend
{
    private SecretMarks demoMarks = Core.SecretMarks.New();
    /// What the search comes to, for pictures: secrets-looking, secrets-none, secrets-failed, or what the made-up conversations have.
    public string SecretsView { get; init; } = "";
    public SecretMarks SecretMarks() => demoMarks;
    public void ShowSecretFile(string file) => throw new GraftException(Phrase.Of("The demo has no folders to show."));
    public SecretMarks MarkSecret(SecretMarks from, string mark, bool harmless) => demoMarks = demoMarks.With(mark, harmless);
    public SecretGaps FindSecrets(IReadOnlyList<Account> homes, IReadOnlyList<Chat> chats, SecretMarks marks, Action<IReadOnlyList<SecretHit>> found, IProgress<double> progress, CancellationToken cancel) =>
        DemoChats.FindSecrets(chats, marks, found, progress, cancel, SecretsView);
}
