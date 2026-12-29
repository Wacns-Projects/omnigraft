using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

/// Accounts that are still open in the version before an update of their app.
public sealed class OldRunsTests
{
    public OldRunsTests() => SynchronizationContext.SetSynchronizationContext(new OneThread());

    private static readonly OldRun Old = new("1.2.9", "1.2.10");

    [Fact]
    public async Task An_account_says_so_in_the_list_and_its_details_until_it_was_restarted()
    {
        var (backend, model, rows) = await SeveralWorkTests.Make("work", "new");
        backend.OldRuns["work"] = Old;
        await model.PollAsync();
        var (work, other) = (rows(["work"])[0], rows(["new"])[0]);
        Assert.Equal("Still runs version 1.2.9. Version 1.2.10 is installed. Restart it to use that one.", work.OldText);
        Assert.Contains("older version", work.Brief);
        Assert.Contains("older version", work.Spoken);
        Assert.Equal("", other.OldText);
        Assert.DoesNotContain("older version", other.Brief);
        var claude = model.Groups.Single(g => g.Provider == Provider.Claude);
        Assert.Equal("“work” is still open in an older version of Claude.", claude.OldNote);
        Assert.Equal([work], claude.OldToRestart);
        Assert.True(claude.CanRestartOld);

        backend.OldRuns.Clear();
        await model.PollAsync();
        Assert.Equal(("", false, ""), (claude.OldNote, claude.CanRestartOld, work.OldText));
    }

    [Fact]
    public async Task The_apps_own_account_is_named_without_a_button()
    {
        var (backend, model, _) = await SeveralWorkTests.Make("default");
        backend.OldRuns["default"] = Old;
        await model.PollAsync();
        var claude = model.Groups.Single(g => g.Provider == Provider.Claude);
        Assert.False(claude.CanRestartOld);
        Assert.EndsWith("is still open in an older version of Claude. Close and open it in its own window to use the new one.", claude.OldNote);
        Assert.Single(claude.OldToLeave);
        Assert.False(model.Rows.Single(r => r.Account.IsDefault && r.Provider == Provider.Claude).CanRestartOld);
        // With one that can be restarted, it says whom the button leaves alone.
        backend.Open.Add("work");
        backend.OldRuns["work"] = Old;
        await model.PollAsync();
        Assert.True(claude.CanRestartOld);
        Assert.EndsWith("are still open in an older version of Claude. Close “Default” in its own window.", claude.OldNote);
    }

    [Fact]
    public async Task Nothing_is_stopped_by_force_and_what_stays_open_isnt_started_again()
    {
        var (backend, model, rows) = await SeveralWorkTests.Make("work", "new", "second");
        // It hides its window, and doesn't end when it is asked once more.
        backend.Lingers.Add("work");
        // A ChatGPT that doesn't answer is stopped elsewhere, but not here.
        backend.StaysOpen.Add("second");
        var started = new List<string>();
        var usual = backend.Launching!;
        backend.Launching = a => { started.Add(a.Name); usual(a); };
        var asked = "";
        await model.Several.EndAsync(rows(["work", "new", "second"]), restarts: true, q => { asked = q; return true; }, gently: true);
        Assert.Contains("None is stopped by force.", asked);
        Assert.DoesNotContain("is stopped by force.\n", asked.Replace("None is stopped by force.", ""));
        Assert.Equal(["work", "new"], backend.AskedToEnd);
        Assert.Empty(backend.Quitted);
        Assert.Equal(["new"], started);
        Assert.StartsWith("Restarted 1 of 3 accounts.", model.Several.Newest);
    }
}
