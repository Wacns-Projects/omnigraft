using System.Diagnostics;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

/// What this PC used, in the words that other computers read, and how theirs are found.
public sealed class OtherPcsTests : IDisposable
{
    private readonly ScratchFolder temp = new();
    private readonly DateTimeOffset now = new(2027, 1, 1, 12, 0, 0, TimeSpan.Zero);
    private OtherPcs Its => new(temp.At("own"), () => now);
    public void Dispose() => temp.Dispose();

    private PcUsage Usage(string pc, int hoursAgo = 0) => new(pc, now.AddHours(-hoursAgo), [new("claude", "work", "Max", now, [new("Weekly", 41.6, now.AddDays(2))], 1_200, 3.5)]);

    [Fact]
    public void What_is_written_is_read_again_and_nothing_else_is()
    {
        var read = PcUsage.Read(Usage("LAPTOP").Written())!;
        Assert.Equal(("LAPTOP", now, 1_200L, 41.6), (read.Pc, read.At, read.Accounts[0].Tokens, read.Accounts[0].Limits[0].Left));
        foreach (var odd in new[] { "", "{}", "[]", "null", "words", """{"Pc":"x","Accounts":[null]}""", """{"Pc":"x","At":"2027-01-01T00:00:00Z","Accounts":[{"App":"nothing","Name":"a","Limits":[],"Tokens":1,"Cost":1}]}""" }) Assert.Null(PcUsage.Read(odd));
    }

    [Fact]
    public async Task Each_other_computer_is_there_once_and_this_one_isnt()
    {
        var shared = temp.At("shared");
        Directory.CreateDirectory(shared);
        Its.Save(new(shared, []));
        Its.Share();
        Assert.True(File.Exists(Path.Combine(shared, $"omnigraft-usage-{Environment.MachineName}.json")));
        File.WriteAllText(Path.Combine(shared, "omnigraft-usage-LAPTOP.json"), Usage("LAPTOP", 5).Written());
        // As a cloud service names a second one.
        File.WriteAllText(Path.Combine(shared, "omnigraft-usage-LAPTOP (1).json"), Usage("LAPTOP", 1).Written());
        File.WriteAllText(Path.Combine(shared, "omnigraft-usage-odd.json"), "words");
        var all = await Its.ReadAsync(default);
        Assert.Equal(2, all.Count);
        Assert.Equal(now.AddHours(-1), all.Single(a => a.Usage is not null).Usage!.At);
        Assert.NotNull(all.Single(a => a.Usage is null).Problem);
        // Nobody goes on seeing what isn't kept up to date.
        Its.Save(new("", []));
        Assert.False(File.Exists(Path.Combine(shared, $"omnigraft-usage-{Environment.MachineName}.json")));
        Assert.True(File.Exists(Path.Combine(shared, "omnigraft-usage-LAPTOP.json")));
    }

    [Theory]
    [InlineData("laptop", true), InlineData("me@laptop.local", true), InlineData("10.0.0.4", true)]
    [InlineData("-oProxyCommand=calc", false), InlineData("me@-x", false), InlineData("-x@laptop", false), InlineData("a b", false), InlineData("laptop;calc", false), InlineData("laptop\n", false), InlineData("", false)]
    public void Only_the_name_of_a_computer_goes_to_ssh(string typed, bool fits)
    {
        Assert.Equal(fits, OtherPcs.ProblemOfHost(typed) is null);
        if (!fits) Assert.Throws<GraftException>(() => Its.Save(new("", [typed])));
    }

    [Fact]
    public void A_list_that_cant_be_read_stays()
    {
        Directory.CreateDirectory(temp.At("own"));
        var place = Path.Combine(temp.At("own"), OtherPcs.FileName);
        File.WriteAllText(place, """{"Folder":"","Hosts":["-x"]}""");
        Assert.Throws<GraftException>(() => Its.Load());
        Assert.Throws<GraftException>(() => Its.Save(new("", [])));
        Assert.Contains("-x", File.ReadAllText(place));
    }

    [Fact]
    public async Task What_comes_back_is_used_or_explained()
    {
        var file = temp.At("answer.json");
        File.WriteAllText(file, Usage("SERVER").Written());
        var shell = Path.Combine(Environment.SystemDirectory, "cmd.exe");
        Task<PcAnswer> Ask(string command) => OtherPcs.AskAsync(new ProcessStartInfo(shell, $"/d /s /c \"{command}\""), "server", TimeSpan.FromSeconds(30), default);
        Assert.Equal("SERVER", (await Ask($"type \"{file}\"")).Usage!.Pc);
        Assert.Contains("0.9", (await Ask("exit 127")).Problem);
        Assert.Contains("password", (await Ask("exit 255")).Problem);
        Assert.Contains("BatchMode=yes", OtherPcs.Arguments("server"));
        Assert.Equal("--", OtherPcs.Arguments("server")[^3]);
    }
}
