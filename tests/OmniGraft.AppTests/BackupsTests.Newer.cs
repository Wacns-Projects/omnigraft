using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

/// The accounts of Kimi and Grok are in a list of their own, and what happens to one of the two is never told of the other.
public sealed partial class BackupsTests
{
    [Fact]
    public void The_first_account_of_Kimi_is_no_lost_list()
    {
        Make("work");
        Its.SaveDaily();
        store.Add(Provider.Kimi, "moon");
        Assert.Null(Its.Start());
        store.Add(Provider.Grok, "side");
        now = now.AddDays(1);
        Its.SaveDaily();
        Assert.Equal(2, Its.Made().Count);
        Assert.Null(Its.Found());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_list_of_Kimi_and_Grok_that_was_written_anew_is_named_and_the_other_one_is_not(bool isTheirs)
    {
        Make("work");
        store.Add(Provider.Kimi, "moon");
        Its.SaveDaily();
        File.Delete(In("more-accounts.json"));
        if (isTheirs) store.Add(Provider.Kimi, "sun"); else store.Rename(Provider.Claude, "work", "job");
        now = now.AddHours(1);
        var said = Its.Start()!.Text;
        Assert.StartsWith("more-accounts.json was missing when the list was last changed, so the accounts of Kimi and Grok from before aren’t in it.", said);
        Assert.Equal(["more-accounts.json"], Its.Found()!.Files);
        // Said once.
        Assert.Null(Its.Start());
    }

    [Fact]
    public void A_missing_first_list_says_nothing_of_the_folders_of_Kimi()
    {
        Make("work");
        store.Add(Provider.Kimi, "moon");
        Its.SaveDaily();
        File.Delete(In("accounts.json"));
        File.Delete(In("more-accounts.json"));
        Directory.Delete(In("profiles", "claude"), recursive: true);
        Assert.StartsWith("accounts.json is missing, so the accounts you added aren’t in the list. more-accounts.json is missing, so the accounts of Kimi and Grok you added aren’t in the list. Their folders are still here.", Its.Start()!.Text);
    }

    /// Whoever doesn't want them back goes on without them.
    [Fact]
    public void Without_the_list_of_Kimi_and_Grok_backups_go_on_and_the_last_one_with_it_stays()
    {
        Make("work");
        store.Add(Provider.Kimi, "moon");
        Its.SaveDaily();
        var good = Its.Made()[0].File;
        File.Delete(In("more-accounts.json"));
        now = now.AddHours(1);
        Assert.True(Its.Start()!.Failed);
        store.Rename(Provider.Claude, "work", "job");
        for (var day = 0; day < Backups.Most + 3; day++)
        {
            now = now.AddDays(1);
            Set(s => s.Rings = !s.Rings);
            Its.SaveDaily();
        }
        Assert.Equal(good, Its.Made().Single(m => m.IsLastGood).File);
        File.WriteAllText(In("settings.json"), "broken");
        now = now.AddDays(1);
        Its.Start();
        Assert.Contains(Its.Made(), m => m.File == good && m.IsKept);
    }

    /// A backup from another PC can have a note about the usual account of an app that isn't here.
    [Fact]
    public void An_undo_takes_a_note_about_the_usual_Kimi_away_again()
    {
        store.Describe(Provider.Kimi, Account.DefaultName, null, "Mine", false, null, []);
        var file = Saved();
        foreach (var name in Directory.GetFiles(store.Root)) if (!name.EndsWith(".lock")) File.Delete(name);
        Make("work");
        Restore(file);
        Assert.False(Its.Start()!.Failed);
        Assert.Equal("Mine", store.Find(Provider.Kimi, Account.DefaultName).Note);
        Its.Prepare(NextKind.Undo);
        Assert.False(Its.Start()!.Failed);
        Assert.Null(store.Find(Provider.Kimi, Account.DefaultName).Note);
    }
}
