using OmniGraft.Core;

namespace OmniGraft.App;

internal sealed partial class AccountRow
{
    /// Whose accounts its programs use, as far as that is known.
    public IReadOnlyList<Signed> People => Signed.Of(account, signIn);
    /// That somebody else is signed in than before, until the person says that this is right.
    public string StrangerText { get => strangerText; set { if (strangerText != value) { strangerText = value; Changed(""); } } }
    private string strangerText = "";
    public string KeepSpoken => Phrase.Of($"That’s right, keep this sign-in of {FullName}");
    /// Other entries of the same account that SharedText doesn't name, and those that are open at the same time.
    public string TwinText { get => twinText; set { if (twinText != value) { twinText = value; Changed(""); } } }
    private string twinText = "";
}

/// Notices when somebody else signs in at an entry, from inside the app or in a terminal, and when one account is used at two entries. It only looks at what is saved on this PC.
internal sealed partial class MainModel
{
    private Dictionary<string, KnownPeople>? people;

    private void LookAtPeople(IReadOnlyList<AccountRow> rows)
    {
        foreach (var row in rows)
        {
            LookForStranger(row);
            row.TwinText = SameAccount.TwinText(row, rows);
        }
    }

    private void LookForStranger(AccountRow row)
    {
        var known = Known(row.Account);
        var its = row.People.ToDictionary(p => p.Program, p => Figures.Mark(row.Account, p.Who)!);
        var changed = its.Where(p => known.GetValueOrDefault(p.Key) is { } before && before != p.Value).Select(p => p.Key).ToList();
        row.StrangerText = string.Join("\n", changed.Select(p => Stranger(row, p)));
        // The first one seen belongs there.
        if (its.Any(p => !known.ContainsKey(p.Key))) KeepPeople(row.Account, known.Concat(its.Where(p => !known.ContainsKey(p.Key))));
    }

    private IReadOnlyDictionary<string, string> Known(Account account) =>
        (people ??= backend.LoadPeople()).GetValueOrDefault(Figures.KeyOf(account)) is { } its && its.Created == account.Created ? its.Marks : new Dictionary<string, string>();

    private static string Stranger(AccountRow row, string program) => program switch
    {
        LimitSource.App => Phrase.Of("The Claude app is signed in to another account or organization here than before."),
        LimitSource.Command => Phrase.Of("Claude Code is signed in to another account or organization here than before."),
        _ when row.Account.IsDefault => Phrase.Of($"Your usual {Providers.Label(row.Provider)} is signed in to another account than before."),
        _ => Phrase.Of("Somebody else is signed in here than before."),
    };

    /// Whoever is signed in now belongs there.
    public void KeepPeople(AccountRow row) { KeepPeople(row.Account, row.SignIn); row.StrangerText = ""; }

    private void KeepPeople(Account account, SignIn? signIn)
    {
        var its = Signed.Of(account, signIn).ToDictionary(p => p.Program, p => Figures.Mark(account, p.Who)!);
        if (its.Count > 0) KeepPeople(account, Known(account).Where(p => !its.ContainsKey(p.Key)).Concat(its));
    }

    private void KeepPeople(Account account, IEnumerable<KeyValuePair<string, string>> marks)
    {
        var wanted = new KnownPeople(account.Created, marks.ToDictionary());
        (people ??= backend.LoadPeople())[Figures.KeyOf(account)] = wanted;
        // Those of removed accounts go with the next one. The account itself may not have a row yet.
        var here = AllRows.Select(r => Figures.KeyOf(r.Account)).Append(Figures.KeyOf(account)).ToHashSet();
        foreach (var gone in people.Keys.Where(k => !here.Contains(k)).ToList()) people.Remove(gone);
        // Without it, a change is only noticed until OmniGraft ends.
        try { backend.SavePeople(people); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
