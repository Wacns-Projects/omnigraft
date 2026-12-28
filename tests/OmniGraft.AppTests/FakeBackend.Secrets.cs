using OmniGraft.Core;

namespace OmniGraft.AppTests;

internal sealed partial class FakeBackend
{
    public SecretMarks HarmlessMarks { get; set; } = OmniGraft.Core.SecretMarks.New();
    public Func<SecretMarks>? LoadingMarks { get; set; }
    public Action? Marking { get; set; }
    public Func<IReadOnlyList<Chat>, SecretMarks, Action<IReadOnlyList<SecretHit>>, IProgress<double>, CancellationToken, int> FindingSecrets { get; set; } = (_, _, _, _, _) => 0;

    public SecretMarks SecretMarks() => LoadingMarks?.Invoke() ?? HarmlessMarks;
    public SecretMarks MarkSecret(SecretMarks from, string mark, bool harmless) { Marking?.Invoke(); return HarmlessMarks = from.With(mark, harmless); }
    public IReadOnlyList<Account> SearchedHomes { get; private set; } = [];
    public List<string> ShownFiles { get; } = [];
    public void ShowSecretFile(string file) => ShownFiles.Add(file);
    public SecretGaps FindSecrets(IReadOnlyList<Account> homes, IReadOnlyList<Chat> chats, SecretMarks marks, Action<IReadOnlyList<SecretHit>> found, IProgress<double> progress, CancellationToken cancel) { SearchedHomes = homes; return new(FindingSecrets(chats, marks, found, progress, cancel), LinksLeft); }
    public int LinksLeft { get; set; }
}
