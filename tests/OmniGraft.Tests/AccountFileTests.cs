using System.Buffers.Text;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

/// Only made-up logins, and never the real folder of Codex: every home is given.
public sealed class AccountFileTests : IDisposable
{
    private const string Password = "a made-up phrase 7";
    private static readonly TimeSpan Soon = TimeSpan.FromMilliseconds(300);
    private readonly ScratchFolder folder = new();
    private readonly AccountStore here, there;
    private readonly string usual, file;

    public AccountFileTests()
    {
        here = new(Path.Combine(folder.Root, "here"));
        there = new(Path.Combine(folder.Root, "there"));
        usual = Directory.CreateDirectory(Path.Combine(folder.Root, "usual")).FullName;
        file = Path.Combine(folder.Root, "my" + AccountFile.Ending);
    }

    public void Dispose() => folder.Dispose();

    internal static string Jwt(string account, string email = "me@example.com") =>
        "h." + Base64Url.EncodeToString(Encoding.UTF8.GetBytes($$$"""{"email":"{{{email}}}","https://api.openai.com/auth":{"chatgpt_account_id":"{{{account}}}"}}""")) + ".s";

    internal static string Auth(string account, string refresh, string email = "me@example.com", string more = "", string outside = "") =>
        $$$"""{"tokens":{"id_token":"{{{Jwt(account, email)}}}","access_token":"access-{{{refresh}}}","refresh_token":"{{{refresh}}}","account_id":"{{{account}}}"{{{more}}}},"last_refresh":"2026-12-20T10:00:00.1234567Z"{{{outside}}}}""";

    private static string LoginOf(Account account) => Path.Combine(account.HomeDir!, "auth.json");
    private static JsonElement Json(string path) => JsonDocument.Parse(File.ReadAllText(path)).RootElement;

    private Account SignedIn(AccountStore store, string name, string account, string refresh, string email = "me@example.com")
    {
        var made = store.Add(Provider.ChatGpt, name);
        File.WriteAllText(LoginOf(made), Auth(account, refresh, email));
        return made;
    }

    private SavedAccounts Save(string? password = null, bool open = false, bool replace = false, AccountStore? store = null) =>
        AccountFile.Save(store ?? here, file, (store ?? here).Saved(), password, replace, _ => open, [usual], Soon);
    private IReadOnlyList<AccountOffer> Look(AccountStore store, string? password = null, string? path = null) =>
        AccountFile.Look(store, path ?? file, password, [usual], Path.Combine(folder.Root, "switcher"));
    private IReadOnlyList<Account> Add(AccountStore store, IReadOnlyList<AccountOffer> offers, bool onlyHere = true) => store.AddAll(offers, onlyHere, [usual], _ => false, Soon);
    private string Lone(string text, string name = "auth.json")
    {
        var path = Path.Combine(Directory.CreateDirectory(Path.Combine(folder.Root, "brought")).FullName, name);
        File.WriteAllText(path, text);
        return path;
    }

    private static string[] Everything(string root) => Directory.Exists(root)
        ? Directory.EnumerateFileSystemEntries(root, "*", SearchOption.AllDirectories).Where(f => !f.EndsWith(".lock")).Order().Select(f => f + (File.Exists(f) ? File.ReadAllText(f) : "")).ToArray() : [];

    [Fact]
    public void TagsTravelAndAnOlderVersionStillFindsTheGroup()
    {
        here.Add(Provider.Claude, "Work");
        here.Describe(Provider.Claude, "Work", "Client", null, false, null, ["Berlin", "Night"]);
        Save();
        Assert.Contains("\"group\": \"Client\"", File.ReadAllText(file).Replace("\":\"", "\": \""));
        Assert.Equal(["Client", "Berlin", "Night"], Assert.Single(Look(there)).Tags);
        Add(there, Look(there));
        Assert.Equal(["Client", "Berlin", "Night"], new AccountStore(there.Root).Saved()[0].Tags);
    }

    [Fact]
    public void NamesAndDetailsComeBackInTheirOrder()
    {
        here.Add(Provider.Claude, "Work");
        here.Add(Provider.Antigravity, "side");
        SignedIn(here, "zebra", "acc", "secret-token");
        here.Add(Provider.ChatGpt, "ant");
        here.Describe(Provider.Claude, "Work", "Client", "Billed monthly", true, "command");
        Assert.Equal(4, Save().Count);
        var text = File.ReadAllText(file);
        Assert.DoesNotContain("secret-token", text);
        Assert.DoesNotContain("example.com", text);
        Assert.DoesNotContain(folder.Root.Replace("\\", "\\\\"), text);
        Add(there, Look(there));
        Assert.Equal(["Work", "side", "zebra", "ant"], there.Saved().Select(a => a.Name));
        var work = there.Saved()[0];
        // Whether it is checked is each PC's own choice.
        Assert.Equal(("Client", "Billed monthly", false, "command"), (work.Group, work.Note, work.Paused, work.ReadFrom));
        Assert.All(there.Saved(), a => Assert.True(Directory.Exists(a.DataDir) && Directory.Exists(a.HomeDir) && Files.IsInside(a.HomeDir!, there.Root)));
        Assert.False(File.Exists(LoginOf(there.Saved()[2])));
        // Its checks go on, as no login was moved.
        Assert.False(here.Saved()[2].Paused);
    }

    [Fact]
    public void ALoginGoesAlongBehindThePasswordAndIsPausedHere()
    {
        SignedIn(here, "work", "acc", "secret-token");
        here.Add(Provider.ChatGpt, "empty");
        Assert.Equal(["work"], Save(Password).Logins.Select(a => a.Name));
        var text = File.ReadAllText(file);
        Assert.All(["secret-token", "work", "example", "chatgpt"], w => Assert.DoesNotContain(w, text));
        Assert.Equal([true, false], here.Saved().Select(a => a.Paused));
        Assert.Throws<PasswordNeeded>(() => Look(there));
        Assert.Contains("password is wrong", Assert.Throws<GraftException>(() => Look(there, Password + "!")).Message);
        var offers = Look(there, Password);
        Assert.Equal([(true, "me@example.com"), (false, null)], offers.Select(o => (o.HasLogin, o.Email)));
        var added = Add(there, offers);
        var login = Json(LoginOf(added[0]));
        Assert.Equal("secret-token", login.GetProperty("tokens").GetProperty("refresh_token").GetString());
        Assert.Equal("chatgpt", login.GetProperty("auth_mode").GetString());
        Assert.Equal(new DateTime(2026, 12, 20, 10, 0, 0).AddTicks(1234567), login.GetProperty("last_refresh").GetDateTimeOffset().UtcDateTime);
        Assert.True(SignIn.Read(added[0]).SignedIn);
        // The pause was for the login's sake and isn't the person's own.
        Assert.All(there.Saved(), a => Assert.False(a.Paused));
    }

    [Fact]
    public void UntilTheOldCopyIsRetiredTheLimitsArentChecked()
    {
        SignedIn(here, "work", "acc", "secret-token");
        here.Add(Provider.Claude, "side");
        Save(Password);
        Assert.Equal([true, false], Add(there, Look(there, Password), onlyHere: false).Select(a => a.Paused));
    }

    [Fact]
    public void AnOpenAccountKeepsItsLoginAndItsChecks()
    {
        SignedIn(here, "work", "acc", "secret-token");
        Assert.Contains("is open", Assert.Throws<GraftException>(() => Save(Password, open: true)).Message);
        Assert.False(File.Exists(file));
        Assert.False(Assert.Single(here.Saved()).Paused);
        // Without logins it doesn't matter.
        Save(open: true);
    }

    [Fact]
    public void AnExportThatFailsTakesThePauseBack()
    {
        SignedIn(here, "first", "acc", "one");
        var second = SignedIn(here, "second", "acc2", "two");
        using var use = LoginUse.Share(second);
        Assert.Contains("second", Assert.Throws<GraftException>(() => Save(Password)).Message);
        Assert.All(here.Saved(), a => Assert.False(a.Paused));
        Assert.False(File.Exists(file));
    }

    [Fact]
    public void AFileIsWrittenOverOnlyWhenChosen()
    {
        here.Add(Provider.Claude, "work");
        File.WriteAllText(file, "mine");
        Assert.Throws<GraftException>(() => Save());
        Assert.Equal("mine", File.ReadAllText(file));
        Save(replace: true);
        Assert.Single(Look(there));
        Assert.Throws<IOException>(() => Files.WriteAtomic(file, "x"u8, replace: false));
    }

    [Theory]
    [InlineData("short1")]
    [InlineData("123456789012")]
    [InlineData("aaaaaaaaaaaaaaaa")]
    public void AnEasyPasswordIsRefused(string password)
    {
        here.Add(Provider.Claude, "work");
        Assert.Throws<GraftException>(() => Save(password));
        Assert.False(File.Exists(file));
    }

    [Fact]
    public void ASuggestedPasswordIsGoodAndNewEachTime()
    {
        Assert.Null(AccountFile.Weakness(AccountFile.NewPassword()));
        Assert.NotEqual(AccountFile.NewPassword(), AccountFile.NewPassword());
    }

    [Fact]
    public void TwoExportsHaveNothingInCommon()
    {
        here.Add(Provider.Claude, "work");
        Save(Password);
        var first = Json(file);
        Save(Password, replace: true);
        var second = Json(file);
        Assert.All(["salt", "nonce", "tag", "data"], n => Assert.NotEqual(first.GetProperty(n).GetString(), second.GetProperty(n).GetString()));
    }

    [Theory]
    [InlineData("iterations", "1")]
    [InlineData("iterations", "2000000000")]
    [InlineData("iterations", "\"600000\"")]
    [InlineData("kdf", "\"none\"")]
    [InlineData("cipher", "\"none\"")]
    [InlineData("salt", "\"AAAA\"")]
    [InlineData("nonce", "\"AAAAAAAAAAAAAAAA\"")]
    [InlineData("tag", "\"AAAAAAAAAAAAAAAAAAAAAA==\"")]
    [InlineData("data", "\"AAAA\"")]
    [InlineData("data", "\"not base64!\"")]
    [InlineData("version", "2")]
    public void AChangedFileIsRefused(string name, string value)
    {
        SignedIn(here, "work", "acc", "secret-token");
        Save(Password);
        var changed = JsonNode.Parse(File.ReadAllText(file))!;
        changed[name] = JsonNode.Parse(value);
        File.WriteAllText(file, changed.ToJsonString());
        Assert.Throws<GraftException>(() => Look(there, Password));
        Assert.Empty(Everything(there.Root));
    }

    private const string Id = "0123456789abcdef0123456789abcdef";
    private static string One(string more = "", string name = "work", string app = "chatgpt", string id = Id) => $$"""{"id":"{{id}}","app":"{{app}}","name":"{{name}}"{{more}}}""";
    private static string Whole(string accounts, string version = "1") => $$"""{"format":"omnigraft-accounts","version":{{version}},"accounts":[{{accounts}}]}""";

    public static TheoryData<string> Refused => new()
    {
        "", "PK\u0003\u0004", "[]", "null", "{}", Whole(""), Whole(One(), "2"), Whole(One(), "0"), Whole(One(), "\"1\""),
        Whole(One(name: "..")), Whole(One(name: "a/b")), Whole(One(name: "con")), Whole(One(name: "default")), Whole(One(name: "-x")), Whole(One(name: new('a', 41))),
        Whole(One(app: "other")), Whole(One(id: "x")), Whole(One(id: Id.ToUpperInvariant())), Whole(One() + "," + One(name: "twin")),
        // A login that nothing protects.
        Whole(One(",\"login\":" + Auth("acc", "secret-token"))),
        // Two programs could take these differently.
        Whole(One(",\"name\":\"other\"")), Whole(One()) + "x", Whole(One())[..^3],
        Whole(One(",\"x\":" + string.Concat(Enumerable.Repeat("[", 30)) + string.Concat(Enumerable.Repeat("]", 30)))),
        Whole(string.Join(",", Enumerable.Range(0, 51).Select(n => One(name: "a" + n, id: n.ToString("x32"))))),
    };

    [Theory, MemberData(nameof(Refused))]
    public void ABadFileChangesNothingAndIsntQuoted(string text)
    {
        there.Add(Provider.Claude, "mine");
        var before = Everything(there.Root);
        File.WriteAllText(file, text);
        Assert.DoesNotContain("secret-token", Assert.Throws<GraftException>(() => Look(there)).Message);
        Assert.Equal(before, Everything(there.Root));
    }

    [Fact]
    public void AFileInAnotherEncodingOrTooLargeIsRefused()
    {
        File.WriteAllText(file, Whole(One(",\"note\":\"é\"")), Encoding.Latin1);
        Assert.Throws<GraftException>(() => Look(there));
        File.WriteAllText(file, Whole(One()), Encoding.Unicode);
        Assert.Throws<GraftException>(() => Look(there));
        File.WriteAllText(file, Whole(One()) + new string(' ', 5 << 20));
        Assert.Throws<GraftException>(() => Look(there));
        // As Windows' own editor may save it.
        File.WriteAllText(file, Whole(One()), Encoding.UTF8);
        Assert.Single(Look(there));
    }

    [Fact]
    public void WhatAFileMayNotSayIsNotTaken()
    {
        File.WriteAllText(file, Whole(One(""","DataDir":"C:\\Windows","HomeDir":"C:\\Windows","Source":"x","Imported":true,"LimitsOnly":true,"readFrom":"app","note":"a\u001b[2Kb\u202ec\nd" """)));
        var offer = Assert.Single(Look(there));
        Assert.Equal("a[2Kbcd", offer.Note);
        var added = Assert.Single(Add(there, [offer]));
        Assert.StartsWith(there.Root, added.HomeDir);
        Assert.StartsWith(there.Root, added.DataDir);
        Assert.Equal((false, false, null, "omnigraft-file:" + Id), (added.Imported, added.LimitsOnly, added.ReadFrom, added.Source));
    }

    [Fact]
    public void ATakenNameGetsANumber()
    {
        var longest = new string('a', 40);
        there.Add(Provider.ChatGpt, "WORK");
        there.Add(Provider.ChatGpt, longest);
        File.WriteAllText(file, Whole(string.Join(",", One(name: "work"), One(name: "work-2", id: Id[1..] + "0"), One(name: longest, id: Id[2..] + "00"), One(name: "work", app: "claude", id: Id[3..] + "000"))));
        var offers = Look(there);
        Assert.Equal(["work-2", "work-2-2", new string('a', 36) + "-2", "work"], offers.Select(o => o.Name));
        Add(there, offers);
    }

    [Fact]
    public void TheSameFileIsNotAddedTwice()
    {
        SignedIn(here, "work", "acc", "secret-token");
        Save(Password);
        // On the PC it is from, and on the other one, also after a rename and from there again.
        Assert.Equal((OfferKind.Known, "Already here as “work”"), Assert.Single(Look(here, Password)) is var o ? (o.Kind, o.Remark) : default);
        Add(there, Look(there, Password));
        there.Rename(Provider.ChatGpt, "work", "office");
        Assert.Equal(OfferKind.Known, Assert.Single(Look(there, Password)).Kind);
        Save(replace: true, store: there);
        Assert.Equal(OfferKind.Known, Assert.Single(Look(here)).Kind);
        Assert.Throws<GraftException>(() => Add(there, Look(there)));
        Assert.Single(there.Saved());
    }

    [Fact]
    public void ALoginThatIsInUseIsNotSavedUntilThatEnds()
    {
        var work = SignedIn(here, "work", "acc", "secret-token");
        using (LoginUse.Share(work))
        using (LoginUse.Share(work))
        {
            Assert.Contains("using the login of “work”", Assert.Throws<GraftException>(() => Save(Password)).Message);
            Assert.False(File.Exists(file));
            Assert.False(Assert.Single(here.Saved()).Paused);
            // Without its login it can go.
            Save();
        }
        Save(Password, replace: true);
        using (LoginUse.Alone(work, Soon)) Assert.Contains("being changed", Assert.Throws<GraftException>(() => LoginUse.Share(work)).Message);
        Assert.Null(LoginUse.Share(Account.Default(Provider.ChatGpt)));
    }

    [Fact]
    public void ALoginThatCantGoAlongDoesntKeepTheOthersHere()
    {
        SignedIn(here, "one", "acc", "same");
        SignedIn(here, "two", "acc", "same");
        SignedIn(here, "good", "acc3", "good", "good@example.com");
        File.WriteAllText(LoginOf(here.Add(Provider.ChatGpt, "key")), """{"auth_mode":"apikey","OPENAI_API_KEY":"sk-made-up"}""");
        var saved = Save(Password);
        Assert.Equal((4, "good"), (saved.Count, Assert.Single(saved.Logins).Name));
        Assert.Equal(["one", "two", "key"], saved.Without.Select(w => w.Account.Name));
        Assert.Contains("“two” has the same login", saved.Without[0].Why);
        Assert.DoesNotContain("sk-made-up", saved.Without[2].Why);
        Assert.Equal([false, false, true, false], here.Saved().Select(a => a.Paused));
        Assert.Equal([false, false, true, false], Look(there, Password).Select(o => o.HasLogin));

        File.Delete(LoginOf(here.Saved()[1]));
        File.WriteAllText(Path.Combine(usual, "auth.json"), Auth("acc", "same"));
        Assert.Contains("“default”", Save(Password, replace: true).Without[0].Why);
    }

    [Fact]
    public void ALoginComesBackOverItsOlderCopyOnly()
    {
        const string own = ",\"login_owner_id\":\"one\"";
        var work = SignedIn(here, "work", "acc", "first");
        File.WriteAllText(LoginOf(work), Auth("acc", "first", more: own));
        Save(Password);
        Add(there, Look(there, Password));
        // Renewed there, and moved back.
        var moved = there.Saved()[0];
        File.WriteAllText(LoginOf(moved), Auth("acc", "second", more: own).Replace("2026-12-20", "2026-12-21"));
        Save(Password, replace: true, store: there);
        there.Describe(Provider.ChatGpt, "work", "Theirs", "their note", false, null);
        Save(Password, replace: true, store: there);
        var offer = Assert.Single(Look(here, Password));
        Assert.Equal((OfferKind.Login, true, true), (offer.Kind, offer.HasLogin, offer.Suggested));
        // Those of an account that is here stay, so they aren't shown.
        Assert.Equal((null, null), (offer.Group, offer.Note));
        Assert.Contains("Replaces the older copy", offer.Remark);

        // Somebody signed in meanwhile, so that one is kept.
        File.WriteAllText(LoginOf(work), Auth("acc", "newest"));
        Assert.Contains("kept", Assert.Throws<GraftException>(() => Add(here, [offer])).Message);
        Assert.Contains("newest", File.ReadAllText(LoginOf(work)));

        // When another one of the same file can't be added, the old copy is back.
        File.WriteAllText(LoginOf(work), Auth("acc", "first", more: own));
        var brought = Look(here, path: Lone(Auth("acc9", "taken", "other@example.com")))[0];
        SignedIn(here, "late", "acc9", "taken", "other@example.com");
        Assert.Contains("“late”", Assert.Throws<GraftException>(() => Add(here, [offer, brought])).Message);
        Assert.Contains("first", File.ReadAllText(LoginOf(work)));
        Assert.Equal(["work", "late"], here.Saved().Select(a => a.Name));

        Add(here, [offer]);
        Assert.Contains("second", File.ReadAllText(LoginOf(work)));
        Assert.False(here.Saved()[0].Paused);

        // One that is newer here, or another account's, stays.
        File.WriteAllText(LoginOf(work), Auth("acc", "third", more: own).Replace("2026-12-20", "2026-12-22"));
        Assert.Equal((OfferKind.Known, "Already here as “work”"), Assert.Single(Look(here, Password)) is var o ? (o.Kind, o.Remark) : default);
    }

    [Fact]
    public void ALoginThatMayBeAnotherOneIsReplacedOnlyWhenChosen()
    {
        static string Owned(string by) => $",\"login_owner_id\":\"{by}\"";
        var work = SignedIn(here, "work", "acc", "mine");
        Save();
        Add(there, Look(there));
        var other = there.Saved()[0];
        AccountOffer Back(string mine, string theirs)
        {
            File.WriteAllText(LoginOf(work), mine);
            File.WriteAllText(LoginOf(other), theirs.Replace("2026-12-20", "2026-12-21"));
            Save(Password, replace: true, store: there);
            return Assert.Single(Look(here, Password));
        }
        // Signed in on the other PC by itself: both work.
        Assert.Equal(OfferKind.Known, Back(Auth("acc", "mine", more: Owned("a")), Auth("acc", "theirs", more: Owned("b"))).Kind);
        // Older ones don't say so.
        var guess = Back(Auth("acc", "mine"), Auth("acc", "theirs"));
        Assert.Equal((OfferKind.Login, false, true), (guess.Kind, guess.Suggested, guess.IsGuess));
        Assert.Contains("would be lost", guess.Remark);
        // Without an address, it can be a colleague's.
        Assert.Equal(OfferKind.Known, Back(Auth("acc", "mine", ""), Auth("acc", "theirs", "")).Kind);
    }

    [Fact]
    public void AnAccountOpenedWhileAnotherIsWaitedForStopsTheExport()
    {
        SignedIn(here, "first", "acc", "one");
        SignedIn(here, "second", "acc2", "two");
        var asked = 0;
        // Open only when it is asked about the second time.
        Assert.Contains("“first” was opened", Assert.Throws<GraftException>(() => AccountFile.Save(here, file, here.Saved(), Password, false, a => ++asked > 2, [usual], Soon)).Message);
        Assert.False(File.Exists(file));
        Assert.DoesNotContain(here.Saved(), a => a.Paused);
    }

    [Fact]
    public async Task TheListCanChangeWhileAnImportWaitsForALogin()
    {
        SignedIn(here, "work", "acc", "secret-token");
        Save();
        Add(there, Look(there));
        Save(Password, replace: true);
        var offer = Assert.Single(Look(there, Password));
        Task<IReadOnlyList<Account>> import;
        using (LoginUse.Share(there.Saved()[0]))
        {
            import = Task.Run(() => there.AddAll([offer], true, [usual], _ => false, TimeSpan.FromSeconds(20)));
            await Task.Delay(200);
            there.Add(Provider.Claude, "meanwhile");
            Assert.False(import.IsCompleted);
        }
        await import;
        Assert.Equal(["work", "meanwhile"], there.Saved().Select(a => a.Name));
        Assert.True(File.Exists(LoginOf(there.Saved()[0])));
    }

    /// The export takes them in the order of the list, so an import in the order of the file could wait for it, and it for the import.
    [Fact]
    public async Task LoginsAreTakenInTheOrderOfTheList()
    {
        SignedIn(here, "b", "acc2", "two");
        SignedIn(here, "a", "acc", "one");
        Save();
        Add(there, Look(there).Reverse().ToList());
        Assert.Equal(["a", "b"], there.Saved().Select(x => x.Name));
        Save(Password, replace: true);
        var offers = Look(there, Password);
        Assert.Equal(["b", "a"], offers.Select(o => o.Name));
        Task<IReadOnlyList<Account>> import;
        using (LoginUse.Share(there.Saved()[0]))
        {
            import = Task.Run(() => there.AddAll(offers, true, [usual], _ => false, TimeSpan.FromSeconds(20)));
            await Task.Delay(200);
            // It waits for the first one and holds nothing yet.
            LoginUse.Alone(there.Saved()[1], TimeSpan.Zero)?.Dispose();
        }
        Assert.Equal(2, (await import).Count);
    }

    [Fact]
    public void ALoginMadeMeanwhileIsKept()
    {
        var work = here.Add(Provider.ChatGpt, "work");
        var login = CodexLogin.Read(Lone(Auth("acc", "brought")));
        // Windows itself refuses to replace it, so nothing can come between looking and writing.
        File.WriteAllText(LoginOf(work), Auth("acc", "mine"));
        Assert.Throws<IOException>(() => Files.WriteAtomic(LoginOf(work), "x"u8, replace: false));
        Assert.Contains("kept", Assert.Throws<GraftException>(() => login.Write(work.HomeDir!)).Message);
        Assert.Contains("mine", File.ReadAllText(LoginOf(work)));
        Assert.Empty(Directory.GetFiles(work.HomeDir!, "*.tmp"));
    }

    [Fact]
    public void AnExportChangesNothingButThePause()
    {
        var work = SignedIn(here, "work", "acc", "secret-token");
        // The window still has the list from before this.
        here.Describe(Provider.ChatGpt, "work", "Client", "new note", false, null);
        AccountFile.Save(here, file, [work], Password, false, _ => false, [usual], Soon);
        Assert.Equal(("Client", "new note", true), here.Saved()[0] is var a ? (a.Group, a.Note, a.Paused) : default);
        // A second export, after a forgotten password, doesn't take the pause along.
        Save(Password, replace: true);
        Add(there, Look(there, Password));
        Assert.False(there.Saved()[0].Paused);
    }

    [Fact]
    public async Task ACheckDoesntBeginOnceItsLoginWasMoved()
    {
        var work = SignedIn(here, "work", "acc", "secret-token");
        var all = here.All();
        Save(Password);
        var asked = 0;
        Task<UsageReport> Ask(Account a, Action take, CancellationToken stop) { asked++; return Task.FromResult(new UsageReport([])); }
        bool IsOff(Account a) => here.Saved().Any(s => s.Paused && s.Name == a.Name);
        using var http = new HttpClient();
        await Assert.ThrowsAsync<GraftException>(() => Usage.ReadAsync(work, new(here.Root), http, default, all, Ask, IsOff));
        Assert.Equal(0, asked);
        // Asked for by name, which says that the person wants it.
        await Usage.ReadAsync(here.Saved()[0], new(here.Root), http, default, here.All(), Ask, IsOff);
        Assert.Equal(1, asked);
    }

    [Fact]
    public void ALoginCanComeLater()
    {
        SignedIn(here, "work", "acc", "secret-token");
        Save();
        Add(there, Look(there));
        Save(Password, replace: true);
        var offer = Assert.Single(Look(there, Password));
        Assert.Equal(OfferKind.Login, offer.Kind);
        Assert.Contains("is open", Assert.Throws<GraftException>(() => there.AddAll([offer], true, [usual], _ => true)).Message);
        Assert.False(File.Exists(LoginOf(there.Saved()[0])));
        Add(there, [offer]);
        Assert.True(File.Exists(LoginOf(Assert.Single(there.Saved()))));
        Assert.Equal(OfferKind.Known, Assert.Single(Look(there, Password)).Kind);
    }

    [Fact]
    public void ALoginThatIsUsedHereIsNotSharedEvenAfterItWasRenewed()
    {
        SignedIn(there, "mine", "acc", "used");
        Assert.Equal((OfferKind.Known, "mine", false), Look(there, path: Lone(Auth("acc", "used")))[0] is var a ? (a.Kind, a.Name, a.HasLogin) : default);
        File.WriteAllText(Path.Combine(usual, "auth.json"), Auth("acc2", "new", "other@example.com", ",\"login_owner_id\":\"one\""));
        var old = Lone(Auth("acc2", "old", "other@example.com", ",\"login_owner_id\":\"one\""));
        Assert.Equal((OfferKind.Known, "default"), Look(there, path: old)[0] is var b ? (b.Kind, b.Name) : default);
        // The usual one can't be read just now.
        File.WriteAllText(Path.Combine(usual, "auth.json"), "{");
        Assert.Contains("default", Assert.Throws<GraftException>(() => Look(there, path: old)).Message);
    }

    [Fact]
    public void AnotherSignInOfTheSameAccountIsOnlyPointedOut()
    {
        SignedIn(there, "mine", "acc", "used");
        var offer = Assert.Single(Look(there, path: Lone(Auth("acc", "other"))));
        Assert.Equal((OfferKind.New, false), (offer.Kind, offer.Suggested));
        Assert.Contains("“mine”", offer.Remark);
        // A workspace has several people.
        Assert.True(Assert.Single(Look(there, path: Lone(Auth("acc", "other", "colleague@example.com")))).Suggested);
    }

    [Theory]
    [InlineData("auth.json", "chatgpt")]
    [InlineData("Client.auth.json", "client")]
    [InlineData("someone@example.com.json", "someone")]
    public void TheLoginOfCodexGetsAName(string name, string expected) =>
        Assert.Equal((expected, "me@example.com"), Assert.Single(Look(there, path: Lone(Auth("acc", "r"), name))) is var o ? (o.Name, o.Email) : default);

    [Fact]
    public void ANameMadeFromAnAddressIsNotedAndTheNoteGoesAlong()
    {
        bool? Noted(string file, string? typed = null)
        {
            var offer = Assert.Single(Look(there, path: Lone(Auth("acc", "r", "jo.doe@example.com"), file)));
            if (typed is not null) (offer.Name, offer.Name) = ("x", typed);
            var added = Assert.Single(Add(there, [offer]));
            there.Remove(Provider.ChatGpt, added.Name, true);
            return added.NameFromEmail;
        }
        Assert.Equal([true, true, false, false, true], new[] { Noted("jo@example.com.json"), Noted("jo-doe.json"), Noted("client.json"), Noted("jo-doe.json", "jo"), Noted("jo-doe.json", "jo-doe") });

        here.Add(Provider.ChatGpt, "jo", fromEmail: true);
        here.Add(Provider.ChatGpt, "shop");
        Save();
        Assert.Equal([true, false], Add(there, Look(there)).Select(a => a.NameFromEmail));
        // Without the note nobody knows, as with a file from before.
        File.WriteAllText(file, Whole(One()));
        Assert.Null(Assert.Single(Add(there, Look(there))).NameFromEmail);
    }

    [Fact]
    public void OnlyWhatCodexNeedsIsWritten()
    {
        var auth = Auth("acc", "r", more: ""","login_owner_id":"one","oauth_provenance":{"issuer":"https://auth.openai.com","client_id":"app_EMoamEEZ73f0CkXaXp7hrann","x":1},"x":"no" """,
            outside: ""","OPENAI_API_KEY":"sk-no","other_sessions":[{"no":1}],"session":{"no":1},"x":"no" """);
        var added = Assert.Single(Add(there, Look(there, path: Lone(auth))));
        var text = File.ReadAllText(LoginOf(added));
        Assert.DoesNotContain("no\"", text);
        var tokens = Json(LoginOf(added)).GetProperty("tokens");
        Assert.Equal(["id_token", "access_token", "refresh_token", "account_id", "oauth_provenance", "login_owner_id"], tokens.EnumerateObject().Select(p => p.Name));
        Assert.Equal(2, tokens.GetProperty("oauth_provenance").EnumerateObject().Count());
        Assert.Equal(JsonValueKind.Null, Json(LoginOf(added)).GetProperty("OPENAI_API_KEY").ValueKind);
    }

    public static TheoryData<string> Unusable => new()
    {
        """{"OPENAI_API_KEY":"sk-secret-token"}""", """{"auth_mode":"apikey","OPENAI_API_KEY":"sk-secret-token"}""",
        """{"personal_access_token":"at-secret-token","tokens":null,"auth_mode":null,"OPENAI_API_KEY":null}""",
        Auth("acc", "secret-token", outside: ",\"auth_mode\":\"apikey\""),
        Auth("acc", ""), Auth("acc", "two words"), Auth("acc", "r").Replace("last_refresh", "x"), Auth("acc", "r").Replace("2026-12-20", "someday"),
        Auth("acc", "r").Replace("access_token", "x"), Auth("acc", "r").Replace("id_token", "x"), Auth("acc", "r").Replace("\"account_id\":\"acc\"", "\"account_id\":\"other\""),
        Auth("acc", "r").Replace("\"h.", "\""),
        Auth("acc", "secret-token", more: ",\"oauth_provenance\":{\"issuer\":\"https://login.example.com\",\"client_id\":\"app_EMoamEEZ73f0CkXaXp7hrann\"}"),
        Auth("acc", "secret-token", more: ",\"oauth_provenance\":\"https://auth.openai.com\""),
        "[" + Auth("acc", "secret-token") + "]", """{"type":"codex","refresh_token":"secret-token"}""",
    };

    [Theory, MemberData(nameof(Unusable))]
    public void ALoginThatWouldntWorkIsRefusedWithoutQuotingIt(string auth)
    {
        Assert.DoesNotContain("secret-token", Assert.Throws<GraftException>(() => Look(there, path: Lone(auth))).Message);
        Assert.Empty(Everything(there.Root));
    }

    [Fact]
    public void ALoginInAFolderThatIsUsedIsLeftThere()
    {
        var mine = SignedIn(there, "mine", "acc", "used");
        File.WriteAllText(Path.Combine(usual, "auth.json"), Auth("acc2", "r"));
        var switcher = Directory.CreateDirectory(Path.Combine(folder.Root, "switcher", "accounts", "x")).FullName;
        File.WriteAllText(Path.Combine(switcher, "auth.json"), Auth("acc3", "r3"));
        Assert.Contains("uses itself", Assert.Throws<GraftException>(() => Look(there, path: LoginOf(mine))).Message);
        Assert.Contains("uses itself", Assert.Throws<GraftException>(() => Look(there, path: Path.Combine(usual, "auth.json"))).Message);
        var added = Lone(Auth("acc4", "r4"));
        Assert.Single(Look(there, path: added));
        TokenChoices.Change(there.Root, c => c with { Places = [new(Provider.ChatGpt, "added", Path.GetDirectoryName(added)!)] });
        Assert.Contains("uses itself", Assert.Throws<GraftException>(() => Look(there, path: added)).Message);
        Assert.Contains("Switcher", Assert.Throws<GraftException>(() => Look(there, path: Path.Combine(switcher, "auth.json"))).Message);
    }

    [Fact]
    public void WhenOneCantBeAddedNoneIs()
    {
        there.Add(Provider.Claude, "mine");
        SignedIn(here, "first", "acc", "one");
        SignedIn(here, "second", "acc2", "two");
        Save(Password);
        var offers = Look(there, Password);
        var before = Everything(there.Root);
        // Signed in to on this PC after the file was looked at.
        File.WriteAllText(Path.Combine(usual, "auth.json"), Auth("acc2", "two"));
        Assert.Contains("second", Assert.Throws<GraftException>(() => Add(there, offers)).Message);
        Assert.Equal(before, Everything(there.Root).Where(f => !f.EndsWith(@"\chatgpt")));
        offers[1].Name = "first";
        Assert.Throws<GraftException>(() => Add(there, offers));
        offers[1].Name = "../x";
        Assert.Throws<GraftException>(() => Add(there, offers));
        Assert.Equal(before, Everything(there.Root).Where(f => !f.EndsWith(@"\chatgpt")));
    }

    [Fact]
    public void WhenTheListCantBeSavedNoLoginStays()
    {
        there.Add(Provider.Claude, "mine");
        SignedIn(here, "work", "acc", "one");
        Save(Password);
        var offers = Look(there, Password);
        var list = Path.Combine(there.Root, "accounts.json");
        File.SetAttributes(list, FileAttributes.ReadOnly);
        try { Assert.Throws<GraftException>(() => Add(there, offers)); }
        finally { File.SetAttributes(list, FileAttributes.Normal); }
        Assert.Equal("mine", Assert.Single(there.Saved()).Name);
        Assert.Empty(Directory.EnumerateFiles(there.Root, "auth.json", SearchOption.AllDirectories));
    }

    [Theory]
    [InlineData("accounts.json")]
    [InlineData("tags.json")]
    public void AnImportThatCannotSaveEitherListLeavesBothAsTheyWere(string name)
    {
        there.Add(Provider.Claude, "mine");
        there.Describe(Provider.Claude, "mine", "Client", null, false, null, ["Berlin"]);
        here.Add(Provider.Claude, "Work");
        here.Describe(Provider.Claude, "Work", "Other", null, false, null, ["Paris"]);
        Save();
        var offers = Look(there);
        string Lists() => File.ReadAllText(Path.Combine(there.Root, "accounts.json")) + File.ReadAllText(Path.Combine(there.Root, "tags.json"));
        var (before, locked) = (Lists(), Path.Combine(there.Root, name));
        File.SetAttributes(locked, FileAttributes.ReadOnly);
        try { Assert.Throws<GraftException>(() => Add(there, offers)); }
        finally { File.SetAttributes(locked, FileAttributes.Normal); }
        Assert.Equal(before, Lists());
        Assert.Equal(["Client", "Berlin"], Assert.Single(there.Saved()).Tags);
    }

    [Fact]
    public void WhatIsSavedIsWhatWasLookedAt()
    {
        SignedIn(here, "work", "acc", "one");
        Save(Password);
        var offers = Look(there, Password);
        File.WriteAllText(file, "changed meanwhile");
        Assert.Equal("one", Json(LoginOf(Assert.Single(Add(there, offers)))).GetProperty("tokens").GetProperty("refresh_token").GetString());
    }

    [Fact]
    public void ALoginIsNeverTurnedIntoText()
    {
        var offer = Assert.Single(Look(there, path: Lone(Auth("acc", "secret-token"))));
        Assert.DoesNotContain("secret", offer.ToString() + offer.Login);
        Assert.DoesNotContain("secret", JsonSerializer.Serialize(offer));
    }

    [Fact]
    public void TheAppsOwnAccountsAndOtherToolsFoldersStay()
    {
        var watched = here.Add(Provider.Claude, "x") with { LimitsOnly = true };
        Assert.Throws<GraftException>(() => AccountFile.Save(here, file, [watched], null, false, _ => false, [usual]));
        Assert.Throws<GraftException>(() => AccountFile.Save(here, file, [Account.Default(Provider.Claude)], null, false, _ => false, [usual]));
        Assert.Throws<GraftException>(() => AccountFile.Save(here, file, [], null, false, _ => false, [usual]));
        Assert.False(File.Exists(file));
    }
}
