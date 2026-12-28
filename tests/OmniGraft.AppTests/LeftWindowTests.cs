using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

/// When nothing of the window can be seen, and what is handed to the next version then.
public sealed class LeftWindowTests : IDisposable
{
    private readonly DirectoryInfo folder = Directory.CreateTempSubdirectory("omnigraft left ");
    private string File => Path.Combine(folder.FullName, "note");
    private LeftNote Note => new(File);
    public void Dispose() => folder.Delete(recursive: true);

    private static readonly ScreenBox Ours = new(100, 100, 800, 600);

    [Fact]
    public void Covered_means_that_not_one_pixel_is_left()
    {
        static bool By(params Cover[] covers) => LeftBehind.IsCovered([Ours], covers);
        Assert.False(By());
        Assert.True(By(new Cover(Ours)));
        Assert.True(By(new Cover(new(0, 0, 1920, 1080))));
        Assert.False(By(new Cover(new(101, 100, 1000, 1000))));
        Assert.False(By(new Cover(new(100, 100, 800, 599))));
        // Two halves together, and with a gap of one.
        Assert.True(By(new(new(0, 0, 500, 1080)), new(new(500, 0, 900, 1080))));
        Assert.False(By(new(new(0, 0, 500, 1080)), new(new(501, 0, 900, 1080))));
        // A hole in the middle.
        Assert.False(By(new(new(0, 0, 1920, 300)), new(new(0, 310, 1920, 700)), new(new(0, 300, 400, 10)), new(new(410, 300, 900, 10))));
        // Somewhere else.
        Assert.False(By(new Cover(new(900, 100, 800, 600))));
    }

    [Fact]
    public void Round_corners_let_something_through()
    {
        Assert.False(LeftBehind.IsCovered([Ours], [new(Ours, Round: 8)]));
        Assert.True(LeftBehind.IsCovered([Ours], [new(new(92, 92, 816, 616), Round: 8)]));
    }

    [Fact]
    public void Only_what_is_on_a_screen_counts_and_without_any_nobody_knows()
    {
        // Half of it is on another screen, which nothing covers.
        Assert.False(LeftBehind.IsCovered([new(100, 100, 400, 600), new(500, 100, 400, 600)], [new(new(0, 0, 500, 1080))]));
        Assert.True(LeftBehind.IsCovered([new(100, 100, 400, 600), new(500, 100, 0, 600)], [new(new(0, 0, 500, 1080))]));
        Assert.False(LeftBehind.IsCovered([new(100, 100, 0, 0)], [new(new(0, 0, 500, 1080))]));
        Assert.False(LeftBehind.IsCovered([], [new(new(0, 0, 500, 1080))]));
    }

    private static readonly LeftWindow Left = new()
    {
        Above = [new(70, 8), new(90, 9)], Desktop = new("11111111-2222-3333-4444-555555555555"),
        Pages = new Dictionary<string, LeftPage>
        {
            ["Usage"] = new() { Scrolled = 120.5, Search = "wörk", Opened = ["a"], Usage = new() { ByPrice = true, Models = ["m"], From = new(2026, 12, 1), To = new(2026, 12, 9) } },
        },
    };

    [Fact]
    public void It_is_read_once_and_nobody_else_can_read_it()
    {
        Assert.Null(Note.Take());
        Assert.True(Note.Save(Left));
        var written = System.IO.File.ReadAllBytes(File);
        Assert.InRange(written.Length, 1, 4_000);
        Assert.DoesNotContain("Scrolled", Encoding.UTF8.GetString(written));
        Assert.Equal(JsonSerializer.Serialize(Left), JsonSerializer.Serialize(Note.Take()));
        Assert.False(System.IO.File.Exists(File));
        Assert.Null(Note.Take());
        Note.Save(Left);
        Note.Drop();
        Assert.Null(Note.Take());
    }

    [Theory]
    [InlineData("not ours")]
    [InlineData("not JSON")]
    [InlineData("null")]
    [InlineData("a page is null")]
    [InlineData("a part is null")]
    [InlineData("another kind")]
    [InlineData("far too long")]
    [InlineData("empty")]
    public void A_damaged_one_is_ignored_and_gone(string how)
    {
        static byte[] Locked(string text) => ProtectedData.Protect(Encoding.UTF8.GetBytes(text), null, DataProtectionScope.CurrentUser);
        System.IO.File.WriteAllBytes(File, how switch
        {
            "not ours" => [1, 2, 3],
            "not JSON" => Locked("{"),
            "null" => Locked("null"),
            "a page is null" => Locked("""{"Pages":{"Usage":null}}"""),
            "a part is null" => Locked("""{"Pages":{"Usage":{"Search":null}}}"""),
            "another kind" => Locked("""{"Above":"many"}"""),
            "far too long" => new byte[LeftNote.Most + 1],
            _ => [],
        });
        Assert.Null(Note.Take());
        Assert.False(System.IO.File.Exists(File));
    }

    [Fact]
    public void What_is_too_much_or_can_not_be_written_is_not_kept()
    {
        Assert.False(Note.Save(Left with { Pages = new Dictionary<string, LeftPage> { ["Usage"] = new() { Search = new('x', LeftNote.Most) } } }));
        Assert.False(System.IO.File.Exists(File));
        Assert.False(new LeftNote(Path.Combine(folder.FullName, "gone", "note")).Save(Left));
    }

    [Fact]
    public void Each_version_understands_the_option_of_the_one_before()
    {
        Assert.Equal([Options.BehindOthers], Options.AfterUpdate(withWindow: false, minimized: false, behind: true)!);
        var options = Options.Parse(["--behind"]);
        Assert.Equal((true, true, true, false), (options.Behind, options.Background, options.NoWindow, options.Minimized));
        Assert.Equal([Options.WithoutWindow], Options.AfterUpdate(withWindow: false, minimized: false)!);
    }
}
