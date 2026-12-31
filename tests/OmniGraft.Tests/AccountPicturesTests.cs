using System.Drawing;
using System.Drawing.Imaging;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

public sealed class AccountPicturesTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("omnigraft-pictures-").FullName;
    private readonly AccountStore store;
    private readonly Account work;

    public AccountPicturesTests()
    {
        store = new(Path.Combine(folder, "own"));
        work = store.Add(Provider.Claude, "work");
    }

    public void Dispose() => Directory.Delete(folder, true);

    private string Made(string name, Color colour, int wide = 300, int high = 120)
    {
        var file = Path.Combine(folder, name);
        using var picture = new Bitmap(wide, high);
        using (var pen = Graphics.FromImage(picture)) pen.Clear(colour);
        picture.Save(file, ImageFormat.Png);
        return file;
    }

    private Account Now => store.All().Single(a => a.Name == "work");
    private string[] Kept => Directory.Exists(Path.Combine(store.Root, "pictures")) ? Directory.GetFiles(Path.Combine(store.Root, "pictures")) : [];

    [Fact]
    public void A_picture_is_kept_as_a_small_square_copy_and_goes_with_the_choice()
    {
        var chosen = Made("a.png", Color.Red);
        store.Mark(work, null, "Pink", chosen);
        File.Delete(chosen);
        Assert.Equal(Kept.Single(), Now.Picture);
        using (var copy = new Bitmap(Now.Picture!))
        {
            Assert.Equal(new Size(256, 256), copy.Size);
            Assert.Equal(Color.Red.ToArgb(), copy.GetPixel(0, 0).ToArgb());
        }
        // Other changes leave it, and the list itself has no word of it.
        store.Mark(Now, "AB", null);
        Assert.NotNull(store.Rename(Now, "job").Picture);
        store.Rename(Provider.Claude, "job", "work");
        Assert.DoesNotContain("\"Picture\"", File.ReadAllText(Path.Combine(store.Root, "accounts.json")));
        var first = Now.Picture;
        store.Mark(Now, null, null, Made("b.png", Color.Blue));
        Assert.NotEqual(first, Now.Picture);
        Assert.Single(Kept);
        store.Mark(Now, null, null, "");
        Assert.Equal((null, "AB", "Pink"), (Now.Picture, Now.Initials, Now.Colour));
        Assert.Empty(Kept);
    }

    [Fact]
    public void Two_accounts_can_share_one_and_the_default_can_have_one()
    {
        var chosen = Made("a.png", Color.Red);
        store.Mark(work, null, null, chosen);
        store.Mark(Provider.Grok, Account.DefaultName, null, null, chosen);
        Assert.Single(Kept);
        store.Mark(Now, null, null, "");
        Assert.Equal(Kept.Single(), store.All().Single(a => a is { Provider: Provider.Grok, IsDefault: true }).Picture);
    }

    [Fact]
    public void What_is_no_picture_is_refused_and_changes_nothing()
    {
        var text = Path.Combine(folder, "a.png");
        File.WriteAllText(text, "no picture");
        Assert.Contains("couldn't be opened", Assert.Throws<GraftException>(() => store.Mark(work, "AB", null, text)).Message);
        Assert.Throws<GraftException>(() => store.Mark(work, null, null, Path.Combine(folder, "none.png")));
        Assert.Equal((null, null), (Now.Picture, Now.Initials));
        Assert.Empty(Kept);
    }

    [Fact]
    public void A_changed_file_leads_to_no_other_folder()
    {
        store.Mark(work, null, null, Made("a.png", Color.Red));
        var marks = Path.Combine(store.Root, "marks.json");
        File.WriteAllText(marks, File.ReadAllText(marks).Replace(Path.GetFileName(Kept.Single()), "../accounts.json"));
        Assert.Null(Now.Picture);
    }

    [Fact]
    public void The_icon_of_shortcuts_has_the_mark()
    {
        var exe = Path.Combine(Environment.SystemDirectory, "notepad.exe");
        string Icon(Account account) => AccountIcon.Make(account, exe, Path.Combine(folder, "icons"))!;
        var plain = Icon(work);
        Assert.Equal("claude-work.ico", Path.GetFileName(plain));
        store.Mark(work, null, null, Made("a.png", Color.Lime));
        var pictured = Icon(Now);
        Assert.NotEqual(plain, pictured);
        using (var icon = new Icon(pictured, 48, 48))
        using (var drawn = icon.ToBitmap()) Assert.Equal(Color.Lime.ToArgb(), drawn.GetPixel(33, 33).ToArgb());
        Assert.Equal(4, new[] { plain, pictured, Icon(work with { Initials = "AB" }), Icon(work with { Colour = "Teal" }) }.Distinct().Count());
        // A picture that is gone leaves the letter.
        Assert.NotNull(Icon(work with { Picture = Path.Combine(folder, "gone.png") }));
    }
}
