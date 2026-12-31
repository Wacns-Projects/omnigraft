using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

public sealed class SharingTests
{
    public SharingTests() => SynchronizationContext.SetSynchronizationContext(new OneThread());

    [Fact]
    public async Task It_says_what_came_of_it_also_when_it_goes_wrong()
    {
        var backend = new FakeBackend { SharedNow = () => new(2, 1, 0, 0, null) };
        var model = new MainModel(backend, () => AppTests.Now);
        await model.LoadAsync();
        var row = model.Rows.First(r => r.Provider == Provider.Claude && ChatShares.CanShare(r.Account) && model.CanShareWith(r).Count > 0);
        var other = model.CanShareWith(row)[0];
        Assert.DoesNotContain(row, model.CanShareWith(row));
        Assert.Equal("2 conversations were copied. 1 got what was added to it.", await model.ShareAsync(row, [other], default));
        Assert.Equal([other.Account], model.SharesWith(row));
        backend.SharedNow = () => throw new GraftException("The disk is full.");
        Assert.Contains("The disk is full.", await model.BringSharedAsync(row, default));
        backend.SharedNow = () => throw new OperationCanceledException();
        Assert.StartsWith("Stopped.", await model.BringSharedAsync(row, default));
        Assert.Equal("It shares no more. 2 conversations moved to Deleted.", await model.StopSharingAsync(row, keep: false, default));
        Assert.Empty(model.SharesWith(row));
    }

    [Fact]
    public async Task A_setup_a_project_and_a_login_file_say_what_came_of_them()
    {
        var backend = new FakeBackend { LoginFileProblem = null };
        var model = new MainModel(backend, () => AppTests.Now);
        await model.LoadAsync();
        var row = model.Rows.First(r => model.SetupSources(r).Count > 0);
        Assert.StartsWith("Saved.", await model.UseSetupAsync(row, model.SetupSources(row)[0], SetupParts.Skills));
        Assert.Equal(SetupParts.Skills, (await model.SetupOfAsync(row))?.Parts);
        Assert.StartsWith("It has its own", await model.UseSetupAsync(row, null, SetupParts.None));
        Assert.Null(await model.SetupOfAsync(row));
        Assert.Equal("Saved. It is offered at the next sign-in.", await model.SaveProjectAsync(row, "my-project-123", "eu"));
        Assert.Equal(("my-project-123", "eu"), await model.ProjectOfAsync(row));
        Assert.Equal("Saved. No project is offered any more.", await model.SaveProjectAsync(row, " ", "eu"));
        var text = await model.ReadLoginFileAsync(row);
        Assert.Null(await model.SaveLoginFileAsync(row, text + " ", text));
        backend.LoginFileProblem = new GraftException("It was renewed meanwhile.");
        Assert.Contains("It was renewed meanwhile.", await model.SaveLoginFileAsync(row, text, text + " "));
    }
}
