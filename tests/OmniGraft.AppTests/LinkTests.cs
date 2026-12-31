using System.Collections.Concurrent;
using System.IO.Pipes;
using System.Text;
using Microsoft.Win32;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

public sealed class LinkTests
{
    private const string Id = "0198a2b4-1111-7222-8333-abcdefabcdef";
    private static readonly ChatLink Link = new(Provider.Claude, Id, 0, 12, 3);
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(20);

    [Fact]
    public void A_link_stands_alone_in_the_command_line()
    {
        Assert.False(Options.IsLinkMisused([]));
        Assert.False(Options.IsLinkMisused(["--open", "claude", "work"]));
        Assert.False(Options.IsLinkMisused(["--link", Link.ToString()]));
        Assert.Equal(Link, Options.Parse(["--link", Link.ToString()]).Link);
        // What a page could put into a link.
        foreach (var bad in new string[][] { ["--link"], ["--link", "omnigraft://x"], ["--link", "--veloapp-uninstall"], ["--link", Link.ToString(), "--demo"],
                     ["--veloapp-uninstall", "--link", Link.ToString()], ["--link", Link.ToString(), "--link", Link.ToString()] })
            Assert.True(Options.IsLinkMisused(bad), string.Join(" ", bad));
    }

    [Fact]
    public void The_running_copy_gets_links_and_nothing_else()
    {
        var name = "OmniGraft.Test." + Guid.NewGuid().ToString("N");
        using var got = new BlockingCollection<ChatLink>();
        using var pipe = new LinkPipe(name, got.Add);
        foreach (var bad in new[] { "hello", new string('x', 5000), "" })
        {
            using var client = new NamedPipeClientStream(".", name, PipeDirection.Out, PipeOptions.CurrentUserOnly);
            client.Connect(Wait);
            // The other side may have read enough by then.
            try { client.Write(Encoding.ASCII.GetBytes(bad)); } catch (IOException) { }
        }
        Assert.True(LinkPipe.Send(name, Link, Wait));
        Assert.True(got.TryTake(out var link, Wait));
        Assert.Equal(Link, link);
        Assert.True(LinkPipe.Send(name, Link with { Part = 4 }, Wait));
        Assert.True(got.TryTake(out link, Wait));
        Assert.Equal(4, link!.Part);
        Assert.Empty(got);
    }

    [Fact]
    public void A_link_counts_even_if_the_connection_stays_open()
    {
        var name = "OmniGraft.Test." + Guid.NewGuid().ToString("N");
        using var got = new BlockingCollection<ChatLink>();
        using var pipe = new LinkPipe(name, got.Add);
        using var client = new NamedPipeClientStream(".", name, PipeDirection.Out, PipeOptions.CurrentUserOnly);
        client.Connect(Wait);
        client.Write(Encoding.ASCII.GetBytes(Link.ToString()));
        Assert.True(got.TryTake(out var link, Wait));
        Assert.Equal(Link, link);
    }

    [Fact]
    public void A_link_that_offers_a_service_is_handed_over_and_checked()
    {
        var text = ServiceShare.LinkTo(new() { Name = "Made up", ClaudeAddress = "https://api.example.com" });
        Assert.False(Options.IsLinkMisused(["--link", text]));
        Assert.True(Options.IsLinkMisused(["--link", text, "--demo"]));
        Assert.Equal((text, null), (Options.Parse(["--link", text]).ServiceLink, Options.Parse(["--link", text]).Link));
        var name = "OmniGraft.Test." + Guid.NewGuid().ToString("N");
        using var got = new BlockingCollection<ApiService>();
        using var pipe = new LinkPipe(name, _ => { }, got.Add);
        Assert.True(LinkPipe.Send(name, text, Wait));
        Assert.True(got.TryTake(out var its, Wait));
        Assert.Equal("Made up", its!.Name);
    }

    [Fact]
    public void Nobody_listening_is_said() => Assert.False(LinkPipe.Send("OmniGraft.Test." + Guid.NewGuid().ToString("N"), Link, TimeSpan.FromMilliseconds(50)));

    [Fact]
    public void Windows_is_told_only_about_this_copy()
    {
        var key = @"Software\OmniGraftTests\" + Guid.NewGuid().ToString("N");
        var folder = Directory.CreateTempSubdirectory("omnigraft-test-").FullName;
        string? Said() { using var command = Registry.CurrentUser.OpenSubKey(key + @"\shell\open\command"); return command?.GetValue("") as string; }
        try
        {
            var (mine, other) = (Path.Combine(folder, "OmniGraft.exe"), Path.Combine(folder, "Other.exe"));
            File.WriteAllText(other, "");
            LinkType.Sync(true, mine, key);
            Assert.Equal($"\"{mine}\" --link \"%1\"", Said());
            using (var root = Registry.CurrentUser.OpenSubKey(key)) Assert.Equal("", root!.GetValue("URL Protocol"));
            LinkType.Sync(false, mine, key);
            Assert.Null(Said());

            // Another program's stays, as long as that is there.
            LinkType.Sync(true, other, key);
            LinkType.Sync(true, mine, key);
            LinkType.Sync(false, mine, key);
            Assert.StartsWith($"\"{other}\"", Said());
            File.Delete(other);
            LinkType.Sync(true, mine, key);
            Assert.StartsWith($"\"{mine}\"", Said());

            // So does one that isn't written in the usual way.
            foreach (var command in new[] { @"C:\Tools\Other.exe ""%1""", @"""Other.exe"" ""%1""" })
            {
                using (var its = Registry.CurrentUser.CreateSubKey(key + @"\shell\open\command")) its.SetValue("", command);
                LinkType.Sync(true, mine, key);
                LinkType.Sync(false, mine, key);
                Assert.Equal(command, Said());
            }
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKeyTree(key, throwOnMissingSubKey: false);
            Directory.Delete(folder, true);
        }
    }
}
