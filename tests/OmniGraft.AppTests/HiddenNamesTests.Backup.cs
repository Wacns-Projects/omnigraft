using OmniGraft.App;
using Xunit;

namespace OmniGraft.AppTests;

public sealed partial class HiddenNamesTests
{
    [Fact]
    public async Task What_stops_erasing_is_told_without_a_name()
    {
        var model = new MainModel(new DemoBackend { EraseIsBlocked = true });
        await model.LoadAsync();
        HiddenNames.Follow(model);
        await model.Backup.LookAtEraseAsync();
        var name = model.Rows.First(r => !r.Account.IsDefault).RealName;
        Assert.Contains(name, model.Backup.EraseState);
        model.HideNames = true;
        Assert.DoesNotContain(name, model.Backup.EraseState);
        Assert.Contains("It is open", model.Backup.EraseState);
        model.Backup.Tell(new(NextKind.Restore, true, $"The account {name} couldn’t be changed."));
        Assert.DoesNotContain(name, model.Backup.RestoreState);
    }
}
