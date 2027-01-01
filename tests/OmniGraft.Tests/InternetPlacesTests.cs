using OmniGraft.AppTests;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

/// Whoever adds a connection has to come through Internet, and whoever starts a program has to say here for whom. The same for the app is in OfflineTests.
public sealed class InternetPlacesTests
{
    private static readonly System.Reflection.Assembly Core = typeof(Internet).Assembly;

    [Fact]
    public void Only_one_place_makes_connections_and_every_client_goes_through_it()
    {
        // OnThisPc and OneTimeAddress know no address but that of this PC itself, for Kimi's own web page, and LocalProxy looks there for a proxy.
        // PhonePage answers devices in the same network and calls nobody.
        Assert.All(Connections.OfItself(Core), c => Assert.Matches(@"^(Internet|OnThisPc|OneTimeAddress|LocalProxy|PhonePage)\.", c));
        var (all, stoppable) = Connections.Clients(Core);
        Assert.Equal(["ClaudeInstall.Client", "CommandNews.cctor", "HealthSources.cctor", "MessageSender.cctor", "PublicAddress.cctor", "Releases.cctor", "ServiceClient.cctor", "ServiceStatus.cctor", "SkillSource.cctor", "ToolTest.cctor", "Usage.cctor", "WebFolder.cctor"], all.Where(c => !c.StartsWith("Internet.") && !c.StartsWith("Way.")));
        Assert.Equal(all.Where(c => !c.StartsWith("Internet.") && !c.StartsWith("Way.")), stoppable);
        Assert.Empty(Connections.OfItself(typeof(WatchView).Assembly));
        Assert.Empty(Connections.Clients(typeof(WatchView).Assembly).All);
    }

    [Fact]
    public void Every_use_has_a_line_for_the_person() =>
        Assert.Equal(Enum.GetValues<InternetUse>(), Internet.Places.Select(p => p.Use));

    /// The commands of the apps connect by themselves. Those that read limits are asked by ReadAsync only, which refuses while offline. All others do what the person just asked for.
    [Fact]
    public void Every_program_that_is_started_is_known()
    {
        // A prompt that the person gave or planned, a newer Claude that they asked for, one setting of Windows that needs an administrator, accounts and terminals that the person opens, the version of a command, their own program for limits, their own command for figures, which they allowed, this command for an assistant that may control it, a connected tool that they test, a plugin that they update, ssh to their own other computers, Git for a copy of a project that they asked for, and Linux on this PC. Only the one for usage is for something that OmniGraft reads by itself.
        Assert.Equal("AgentRun.AskAsync, ClaudeInstall.RunAsync, ClaudePolicy.RunAsAdministratorAsync, Commands.Ask, ConsoleHelper.Start, Launcher.Leave, Launcher.Start, LimitCommand.RunAsync, McpControl.RunAsync, OtherPcs.AskAsync, OwnFigures.RunAsync, PluginUpdate.AskAsync, ToolTest.Begin, Usage.WithCommandAsync, WorkCopy.GitAsync, Wsl.Ask", string.Join(", ", Connections.Starts(Core)));
        // The first two read limits. The others send a message, move a conversation or sign in, which the person asked for.
        Assert.Equal("Usage.AskAntigravityAsync, Usage.AskCodexAsync, Usage.RunCodexAsync, Usage.SignInByCommandAsync, Usage.SignInToCodexAsync, Usage.WithCodexAsync", string.Join(", ", Connections.Uses(Core, "WithCommandAsync")));
        Assert.Empty(Connections.Starts(typeof(WatchView).Assembly));
    }
}
