using System.Text;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

/// <summary>Accounts that go into a Recycle Bin which is only a folder here, and come back.</summary>
public sealed class AccountBinTests : IDisposable
{
    private readonly ScratchFolder temp = new();
    private readonly AccountStore store;
    private readonly Dictionary<string, string> binned = new(StringComparer.OrdinalIgnoreCase);
    private string? refuses, inUse;
    private Exception? fails;

    public AccountBinTests() => store = new(temp.At("own")) { Variable = (_, _) => null, Usual = app => new([temp.At("usual", Providers.Key(app), "data")], [temp.At("usual", Providers.Key(app), "home")]) };
    public void Dispose() => temp.Dispose();

    private AccountBin Bin() => new(store, new(f =>
    {
        if (fails is { } e) throw e;
        Directory.Move(f, binned[f] = Path.Combine(temp.Folder("bin"), $"$R{binned.Count}"));
    }, f => binned.GetValueOrDefault(f) is { } place && Directory.Exists(place) ? place : null, Directory.Move,
        () => new(_ => false, _ => inUse, _ => refuses, _ => new("T:", 1L << 40, 0, new HashSet<string>()))));

    private Account Made(string name = "work", Provider app = Provider.Claude)
    {
        var account = store.Add(app, name);
        File.WriteAllText(Path.Combine(account.HomeDir!, "secret.txt"), name);
        return account;
    }
    private static string Folder(Account account) => Path.GetDirectoryName(account.HomeDir!)!;
    private Account The(string name) => store.Saved().Single(a => a.Name == name);

    [Fact]
    public void It_goes_whole_and_comes_back_as_it_was()
    {
        Made("first");
        Made();
        Made("last");
        store.Describe(Provider.Claude, "work", "Berlin", "The big one", true, null, ["Paid"]);
        store.Mark(Provider.Claude, "work", "WB", "");
        var was = The("work");
        Bin().Put(was);
        Assert.Equal(["first", "last"], store.Saved().Select(a => a.Name));
        Assert.False(Directory.Exists(Folder(was)));
        Assert.Empty(store.LeftFolders());
        var its = Assert.Single(Bin().All());
        Assert.Equal(("work", false), (its.Account.Name, its.IsOut));
        Assert.Equal(was, Bin().BringBack(its));
        Assert.Equal(["first", "work", "last"], store.Saved().Select(a => a.Name));
        Assert.Equal(was, The("work"));
        Assert.Equal("work", File.ReadAllText(Path.Combine(was.HomeDir!, "secret.txt")));
        Assert.Empty(Bin().All());
        Assert.Contains("any more", Assert.Throws<GraftException>(() => Bin().BringBack(its)).Message);
    }

    [Fact]
    public void One_whose_name_and_folder_are_taken_comes_back_beside_it()
    {
        var old = Made();
        Bin().Put(old);
        var newer = Made();
        File.WriteAllText(Path.Combine(newer.HomeDir!, "secret.txt"), "new");
        var back = Bin().BringBack(Bin().All()[0]);
        Assert.Equal("work-2", back.Name);
        Assert.Equal(("work", "new"), (File.ReadAllText(Path.Combine(back.HomeDir!, "secret.txt")), File.ReadAllText(Path.Combine(newer.HomeDir!, "secret.txt"))));
    }

    [Fact]
    public void Two_of_one_name_are_told_apart()
    {
        Bin().Put(Made());
        var second = Made();
        File.WriteAllText(Path.Combine(second.HomeDir!, "secret.txt"), "second");
        Bin().Put(second);
        Assert.Equal(2, binned.Count);
        Assert.Equal(2, Bin().All().Count);
        // The last removed stands first.
        Assert.Equal("second", File.ReadAllText(Path.Combine(Bin().BringBack(Bin().All()[0]).HomeDir!, "secret.txt")));
        Assert.Equal("work", File.ReadAllText(Path.Combine(Bin().BringBack(Bin().All()[0]).HomeDir!, "secret.txt")));
    }

    [Fact]
    public void What_the_bin_refuses_stays_and_can_go_for_good()
    {
        var its = Made();
        refuses = "It is turned off.";
        Assert.Contains("turned off", Assert.Throws<BinRefusedException>(() => Bin().Put(its)).Message);
        refuses = null;
        // Also when Windows only says so while it does it.
        fails = new IOException("Too small.");
        Assert.Contains("Too small.", Assert.Throws<BinRefusedException>(() => Bin().Put(its)).Message);
        Assert.Equal(its, The("work"));
        Assert.True(File.Exists(Path.Combine(its.HomeDir!, "secret.txt")));
        Assert.Empty(Bin().All());
        // Deleting for good helps nobody then.
        (fails, inUse) = (null, "A command runs.");
        Assert.IsNotType<BinRefusedException>(Assert.Throws<GraftException>(() => Bin().Put(its)));
        Assert.Equal(its, The("work"));
        store.Remove(its, deleteData: true);
        Assert.False(Directory.Exists(Folder(its)));
    }

    [Fact]
    public void An_emptied_bin_offers_nothing_and_its_note_goes_with_the_next_one()
    {
        Bin().Put(Made());
        Directory.Delete(temp.At("bin"), true);
        Assert.Empty(Bin().All());
        Bin().Put(Made("other"));
        Assert.DoesNotContain("\"work\"", File.ReadAllText(Path.Combine(store.Root, AccountBin.FileName)));
    }

    [Fact]
    public void Files_that_were_put_back_in_Explorer_are_found_too()
    {
        var its = Made();
        Bin().Put(its);
        Directory.Move(binned[Folder(its) + ".1"], Folder(its) + ".1");
        Assert.True(Assert.Single(Bin().All()).IsOut);
        Assert.Equal(its, Bin().BringBack(Bin().All()[0]));
        Assert.True(File.Exists(Path.Combine(its.HomeDir!, "secret.txt")));
    }

    [Fact]
    public void Links_to_the_persons_own_folders_stay_out_of_the_bin_and_are_made_again()
    {
        var (its, own) = (Made(app: Provider.Antigravity), temp.Folder("documents"));
        File.WriteAllText(Path.Combine(own, "mine.txt"), "mine");
        var link = Path.Combine(its.HomeDir!, "My things");
        Files.CreateJunction(link, own);
        Bin().Put(its);
        Assert.True(File.Exists(Path.Combine(own, "mine.txt")));
        Assert.False(Directory.Exists(Path.Combine(binned.Values.Single(), "home", "My things")));
        Bin().BringBack(Bin().All()[0]);
        Assert.Equal("mine", File.ReadAllText(Path.Combine(link, "mine.txt")));
    }

    [Fact]
    public void A_damaged_or_changed_note_leads_nowhere()
    {
        Bin().Put(Made());
        var file = Path.Combine(store.Root, AccountBin.FileName);
        var good = File.ReadAllText(file);
        File.WriteAllText(file, good.Replace("profiles", "elsewhere"));
        Assert.Empty(Bin().All());
        File.WriteAllText(file, "[");
        Assert.Empty(Bin().All());
        File.WriteAllText(file, good);
        Assert.Single(Bin().All());
    }

    [Fact]
    public void The_notes_of_Windows_say_where_something_was()
    {
        var at = new DateTime(2026, 12, 31, 10, 0, 0, DateTimeKind.Utc);
        byte[] Start(long version) => [.. BitConverter.GetBytes(version), .. BitConverter.GetBytes(5L), .. BitConverter.GetBytes(at.ToFileTimeUtc())];
        var text = Encoding.Unicode.GetBytes(@"C:\a\work.1" + "\0");
        Assert.Equal((@"C:\a\work.1", at), RecycleBin.WasAt([.. Start(2), .. BitConverter.GetBytes(12), .. text]));
        Assert.Equal((@"C:\a\work.1", at), RecycleBin.WasAt([.. Start(1), .. text, .. new byte[100]]));
        Assert.Null(RecycleBin.WasAt([.. Start(3), .. BitConverter.GetBytes(12), .. text]));
        Assert.Null(RecycleBin.WasAt([1, 2]));
    }
}
