using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

public sealed class ChosenProgramsTests : IDisposable
{
    private readonly ScratchFolder temp = new();
    public void Dispose() => temp.Dispose();
    private ChosenPrograms Chosen => new(temp.At("own"));

    [Fact]
    public void A_command_is_chosen_by_its_program_and_forgotten_again()
    {
        // Any program of Windows for a terminal will do.
        Directory.CreateDirectory(temp.At("a"));
        var exe = temp.At("a", "claude.exe");
        File.Copy(Path.Combine(Environment.SystemDirectory, "where.exe"), exe);
        Chosen.ChooseCommand(Provider.Claude, exe);
        Assert.Equal((exe, (string?)null), (Chosen.Command(Provider.Claude), Chosen.App(Provider.Claude)));
        Assert.Throws<GraftException>(() => Chosen.ChooseCommand(Provider.ChatGpt, exe));
        // The app has the same name.
        Assert.Throws<GraftException>(() => Chosen.ChooseApp(Provider.Claude, exe));
        File.Delete(exe);
        Assert.Null(Chosen.Command(Provider.Claude));
        Chosen.ChooseCommand(Provider.Claude, null);
        Assert.False(File.Exists(temp.At("own", ChosenPrograms.FileName)));
    }

    [Fact]
    public void The_settings_folder_of_the_usual_account_has_to_be_one_of_that_app()
    {
        temp.File("{}", "c", ".credentials.json");
        var used = new Account { Provider = Provider.Claude, Name = "a", DataDir = temp.Folder("d"), HomeDir = temp.At("used") };
        temp.File("{}", "used", ".credentials.json");
        Chosen.ChooseHome(Provider.Claude, temp.At("c"), [used]);
        Assert.Equal((temp.At("c"), (string?)null), (Chosen.Home(Provider.Claude), Chosen.Home(Provider.ChatGpt)));
        foreach (var (app, folder) in new[] { (Provider.ChatGpt, "c"), (Provider.Claude, "used"), (Provider.Claude, "nowhere") })
            Assert.Throws<GraftException>(() => Chosen.ChooseHome(app, temp.At(folder), [used]));
        Assert.Equal(temp.At("c"), Chosen.Home(Provider.Claude));
        Chosen.ChooseHome(Provider.Claude, null, []);
        Assert.Null(Chosen.Home(Provider.Claude));
    }

    [Fact]
    public void An_app_has_to_keep_its_name()
    {
        var app = temp.File("MZ", "b", "Antigravity.exe");
        Chosen.ChooseApp(Provider.Antigravity, app);
        Assert.Equal(app, Chosen.App(Provider.Antigravity));
        Assert.Throws<GraftException>(() => Chosen.ChooseApp(Provider.Antigravity, temp.File("MZ", "b", "Editor.exe")));
    }
}
