using System.Windows;
using System.Windows.Controls.Primitives;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;
using static OmniGraft.AppTests.TokensWindowTests;

namespace OmniGraft.AppTests;

public sealed partial class HiddenNamesTests
{
    /// What was found is saved nowhere, so an update that installs by itself waits for the window, also when all of OmniGraft was left behind others for long.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void An_update_waits_for_the_window_with_found_secrets(bool isLooking) => OnWindowThread(async () =>
    {
        var (backend, time, ends) = (Planted(), AppTests.Now, 0);
        backend.FindingSecrets = (_, _, _, _, cancel) => { if (isLooking) cancel.WaitHandle.WaitOne(); cancel.ThrowIfCancellationRequested(); return 0; };
        backend.NewVersion = "9.0.0";
        backend.LoadSettings().InstallUpdates = true;
        var model = new MainModel(backend, () => time);
        model.ReadyToUpdate += () => ends++;
        _ = model.Backup.IsFree;
        await model.LoadAsync();
        await model.CheckForUpdateAsync();
        Assert.True(model.UpdateIsReady);
        var (main, panel) = (Placed(new MainWindow(model)), new Window());
        // As the running app has it.
        model.HasWindow = () => WindowFamily.AnyOpen(main, panel);
        model.HasDialog = () => WindowFamily.AnyOpen(main, panel, butMain: true);
        model.LeftWindow = () => model.HasDialog() ? null : new LeftWindow();
        async Task Pass(int minutes) { for (var i = 0; i < minutes; i++, time = time.AddMinutes(1)) await model.InstallQuietlyAsync(); }

        var page = (ChatsPage)main.GoTo(Place.Conversations);
        await Until(main, () => page.SecretsButton.IsVisible);
        page.SecretsButton.RaiseEvent(new(ButtonBase.ClickEvent));
        var window = Assert.Single(main.OwnedWindows.OfType<SecretsWindow>());
        await Until(window, () => window.IsLoaded);
        window.LookButton.RaiseEvent(new(ButtonBase.ClickEvent));
        await Pass(MainModel.LeftLooks + 10);
        Assert.Equal(0, ends);
        window.Close();
        await Pass(MainModel.LeftLooks + 10);
        Assert.Equal(1, ends);
        main.Close();
    });
}
