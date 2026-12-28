using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

/// The Kimi app for Windows has the name of Kimi Code's command. It is named, and never taken for that.
public sealed class WindowsAppTests : IDisposable
{
    private readonly ScratchFolder temp = new();
    public void Dispose() => temp.Dispose();

    private string App(params string[] folder)
    {
        temp.File("", [.. folder, "resources.pak"]);
        return temp.File("MZ", [.. folder, "Kimi.exe"]);
    }

    [Fact]
    public void The_app_is_found_in_its_usual_place_and_in_one_that_was_chosen()
    {
        Assert.Null(WindowsApp.Find(temp.At("local"), () => []));
        // The older command from Python has the name too, and nothing beside it.
        var older = temp.File("MZ", "scripts", "kimi.exe");
        Assert.Null(WindowsApp.Find(temp.At("local"), () => [older, "", "x,0", temp.At("gone", "Kimi.exe") + ",0"]));
        var elsewhere = App("chosen");
        Assert.Equal(elsewhere, WindowsApp.Find(temp.At("local"), () => [older, $"\"{elsewhere}\",0"]));
        var usual = App("local", "Programs", "Kimi");
        Assert.Equal(usual, WindowsApp.Find(temp.At("local"), () => throw new InvalidOperationException("Not needed.")));
        // It is no command, wherever the PATH leads.
        Assert.Null(KimiGrok.FindCli(Provider.Kimi, temp.At("me"), null, Path.GetDirectoryName(usual)!));
        Assert.Null(WindowsApp.Find(Provider.Grok));
    }

    private static HealthFinding Health(Provider app, string? command, bool hasOther, int added = 0) => HealthCheck.App(new()
    {
        App = p => new(p, null, null, null, command, null) { HasOther = hasOther }, Root = () => "", Added = () => [.. Enumerable.Range(0, added).Select(i => Account.Default(app) with { Name = "a" + i })], All = () => [],
        Variables = () => [], HasRoom = (_, _) => true, Ask = (_, _) => throw new HttpRequestException(), UsesProxy = _ => false,
        Now = () => DateTimeOffset.UnixEpoch, StartIsBlocked = () => false, OfOrganisation = () => ([], []), AtMost = TimeSpan.FromSeconds(20),
    }, app);

    [Theory]
    [InlineData(Provider.Kimi, "Kimi Code", true)]
    [InlineData(Provider.Kimi, "Kimi Code", false)]
    [InlineData(Provider.Grok, "Grok Build", false)]
    public void The_health_check_names_the_program_that_is_missing(Provider app, string program, bool hasOther)
    {
        foreach (var added in new[] { 0, 2 })
        {
            var its = Health(app, null, hasOther, added);
            Assert.Equal(($"The command of {program} wasn't found", added == 0 ? HealthLevel.Fine : HealthLevel.NeedsYou), (its.Title, its.Level));
            Assert.Equal(hasOther, its.Meaning.Contains("The Kimi app for Windows was found, but OmniGraft can't open it as an account yet."));
        }
        Assert.Equal($"{program} is installed", Health(app, @"C:\made up\tool.exe", hasOther).Title);
    }

    [Fact]
    public void The_command_never_says_that_Kimi_or_Grok_is_not_there()
    {
        var text = new StringWriter();
        DoctorView.Write(text, () => [new(Provider.Kimi, null, null, null, null, null) { HasOther = true }, new(Provider.Grok, null, null, null, null, null)], () => new(temp.At("own")), () => null, () => null);
        var lines = text.ToString().Split('\n').Select(l => string.Join(' ', l.Split(' ', StringSplitOptions.RemoveEmptyEntries)).Trim()).ToList();
        Assert.Contains("Kimi found, not used kimi: not found", lines);
        Assert.Contains("Grok - grok: not found", lines);
        Assert.Contains("The command of Grok Build, 'grok', wasn't found", UsageAnswer.WhyNone([], Provider.Grok));
        Assert.Equal("Claude isn't on this PC.", UsageAnswer.WhyNone([], Provider.Claude));
        foreach (var (app, program) in new[] { (Provider.Kimi, "Kimi Code"), (Provider.Grok, "Grok Build") }) Assert.StartsWith($"The command of {program}, '{Apps.CliName(app)}', wasn't found. ", Apps.Missing(app).Message);
    }
}
