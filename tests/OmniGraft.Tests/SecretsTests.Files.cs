using System.Text;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

/// The files that a search goes through.
public sealed partial class SecretsTests
{
    [Fact]
    public void A_folder_that_goes_away_takes_only_its_own_files_along()
    {
        foreach (var name in new[] { "a", "b", "c" }) Put("text", root, "sessions", name, "output.log");
        var (missing, seen) = (new SecretMissing(), new List<string>());
        foreach (var file in new SecretRoot(HomeOf(Provider.Kimi), Path.Combine(root, "sessions")).Each([], missing, default))
        {
            seen.Add(file.Directory!.Name);
            if (seen.Count == 1) Directory.Delete(Path.Combine(root, "sessions", "b"), true);
        }
        Assert.Equal(["a", "c"], seen.Order());
        Assert.True(missing.Gaps.IsNone);
    }

    [Fact]
    public void Only_a_conversation_whose_own_file_is_gone_was_deleted()
    {
        var chat = Made("a", "Shop", "Hello");
        Assert.True(Look([chat]).IsNone);
        // Such as when a folder on the way can't be found for a moment.
        Assert.Equal(1, Look([chat with { File = Path.Combine(root, "projects", "shop", "without-a-record") }]).Unread);
        File.Delete(chat.File);
        Assert.True(Look([chat]).IsNone);
        SecretGaps Look(IReadOnlyList<Chat> chats) => SecretSearch.Find([], chats, SecretMarks.New(), _ => { }, new Quiet(), default);
    }

    [Fact]
    public void A_packed_record_that_no_list_has_is_unpacked()
    {
        var file = Put("", root, "sessions", "2030", "other.jsonl.zst");
        using (var packer = new ZstdSharp.CompressionStream(File.Create(file), leaveOpen: false)) packer.Write(Encoding.UTF8.GetBytes(Line(new { text = $"Use {Token}" }) + "\n"));
        Assert.Equal(SecretsCommand.Found, Command(app: Provider.ChatGpt).Exit);
        File.WriteAllBytes(file, File.ReadAllBytes(file)[..12]);
        Assert.Equal(SecretsCommand.Incomplete, Command(app: Provider.ChatGpt).Exit);
    }

    [Theory]
    [InlineData("", SecretsCommand.Clean)]
    [InlineData("{\"type\":\"event", SecretsCommand.Incomplete)]
    public void A_packed_record_that_breaks_off_counts_as_unread(string last, int exit)
    {
        Talk(Provider.ChatGpt, "Hello");
        var file = Assert.Single(Directory.GetFiles(PlacesOf(Provider.ChatGpt).Its));
        using (var packer = new ZstdSharp.CompressionStream(File.Create(file + ".zst"), leaveOpen: false)) packer.Write(Encoding.UTF8.GetBytes(File.ReadAllText(file) + last));
        File.Delete(file);
        Assert.Equal(exit, Command(app: Provider.ChatGpt).Exit);
    }

    [Fact]
    public void A_folder_that_was_moved_to_where_nothing_is_counts_as_a_link()
    {
        var (there, link) = (Directory.CreateDirectory(Path.Combine(root, "there")).FullName, Path.Combine(root, "sessions"));
        Files.CreateJunction(link, there);
        Directory.Delete(there);
        var missing = new SecretMissing();
        var found = new SecretRoot(new() { Provider = Provider.Kimi, Name = "default" }, link).Each([], missing, default).ToList();
        Directory.Delete(link);
        Assert.Empty(found);
        Assert.Equal(new(0, 1), missing.Gaps);
    }
}
