using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

/// <summary>A new folder under the temp folder, removed afterwards without following links.</summary>
public sealed class ScratchFolder : IDisposable
{
    public string Root { get; } = Directory.CreateTempSubdirectory("omnigraft-test-").FullName;

    public string At(params string[] parts) => Path.Combine([Root, .. parts]);

    public string Folder(params string[] parts) => Directory.CreateDirectory(At(parts)).FullName;

    public string File(string text, params string[] parts)
    {
        var path = At(parts);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        System.IO.File.WriteAllText(path, text);
        return path;
    }

    public void Dispose()
    {
        // Not Files.DeleteTree: that is what is being tested.
        var skipLinks = new EnumerationOptions { RecurseSubdirectories = false, AttributesToSkip = 0 };
        Clear(new DirectoryInfo(Root));

        void Clear(DirectoryInfo folder)
        {
            if (!folder.Attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                folder.Attributes = FileAttributes.Directory;
                foreach (var file in folder.GetFiles("*", skipLinks)) { file.Attributes = FileAttributes.Normal; file.Delete(); }
                foreach (var child in folder.GetDirectories("*", skipLinks)) Clear(child);
            }
            folder.Delete();
        }
    }
}

public sealed class FilesTests : IDisposable
{
    private readonly ScratchFolder _temp = new();
    public void Dispose() => _temp.Dispose();

    [Theory]
    [InlineData("plain")]
    [InlineData("with spaces")]
    [InlineData("100%TEMP%")]
    [InlineData("été-日本")]
    public void DeletingATreeDropsLinksAndKeepsTheirTargets(string name)
    {
        var kept = _temp.File("keep me", name + " outside", "inner", "file.txt");
        var tree = _temp.Folder(name);
        var link = Path.Combine(tree, "a", "link " + name);
        Directory.CreateDirectory(Path.GetDirectoryName(link)!);
        Files.CreateJunction(link, _temp.At(name + " outside"));
        Assert.Equal("keep me", File.ReadAllText(Path.Combine(link, "inner", "file.txt")));

        Files.DeleteTree(tree);

        Assert.False(Path.Exists(tree));
        Assert.Equal("keep me", File.ReadAllText(kept));
    }

    [Fact]
    public void DeletingALinkItselfKeepsItsTarget()
    {
        var kept = _temp.File("keep me", "outside", "file.txt");
        Files.CreateJunction(_temp.At("link"), _temp.At("outside"));
        Files.DeleteTree(_temp.At("link"));
        Assert.False(Path.Exists(_temp.At("link")));
        Assert.True(File.Exists(kept));
    }

    [Fact]
    public void DeletesLinksWhoseTargetIsGone()
    {
        Files.CreateJunction(Path.Combine(_temp.Folder("tree"), "link"), _temp.Folder("outside"));
        Directory.Delete(_temp.At("outside"));
        Files.DeleteTree(_temp.At("tree"));
        Assert.False(Path.Exists(_temp.At("tree")));
    }

    [Fact]
    public void DeletesReadOnlyAndHiddenFilesAndFolders()
    {
        File.SetAttributes(_temp.File("", "tree", "a", "b", "ro.txt"), FileAttributes.ReadOnly | FileAttributes.Hidden);
        File.SetAttributes(_temp.File("", "tree", "a", "system.txt"), FileAttributes.System | FileAttributes.Hidden);
        foreach (var folder in new[] { _temp.At("tree", "a", "b"), _temp.At("tree", "a"), _temp.At("tree") })
            File.SetAttributes(folder, FileAttributes.Directory | FileAttributes.ReadOnly | FileAttributes.Hidden);
        Files.DeleteTree(_temp.At("tree"));
        Assert.False(Path.Exists(_temp.At("tree")));
    }

    [Fact]
    public void AReadOnlyFolderBehindALinkStaysReadOnly()
    {
        var file = _temp.File("", "outside", "ro.txt");
        File.SetAttributes(file, FileAttributes.ReadOnly);
        File.SetAttributes(_temp.At("outside"), FileAttributes.Directory | FileAttributes.ReadOnly);
        var link = Path.Combine(_temp.Folder("tree"), "link");
        Files.CreateJunction(link, _temp.At("outside"));
        Assert.True(Files.IsLink(link));
        Assert.False(Files.IsLink(_temp.At("outside")));

        Files.DeleteTree(_temp.At("tree"));

        Assert.True(File.GetAttributes(file).HasFlag(FileAttributes.ReadOnly));
        Assert.True(File.GetAttributes(_temp.At("outside")).HasFlag(FileAttributes.ReadOnly));
    }

    [Fact]
    public void DeletingAMissingTreeDoesNothing() => Files.DeleteTree(_temp.At("nothing"));

    [Fact]
    public void AJunctionNeverReplacesWhatIsThere()
    {
        var file = _temp.File("mine", "folder", "file.txt");
        Assert.Throws<IOException>(() => Files.CreateJunction(_temp.At("folder"), _temp.Folder("target")));
        Assert.Equal("mine", File.ReadAllText(file));
        Assert.Throws<IOException>(() => Files.CreateJunction(_temp.At("link"), @"\\server\share"));
        Assert.False(Path.Exists(_temp.At("link")));
    }

    [Theory]
    [InlineData(@"C:\a\b", @"C:\a", true)]
    [InlineData(@"C:\A\b", @"c:\a\", true)]
    [InlineData(@"C:\a", @"C:\a", false)]
    [InlineData(@"C:\ab", @"C:\a", false)]
    [InlineData(@"C:\a\..\b", @"C:\a", false)]
    [InlineData(@"C:\a", @"C:\", true)]
    public void InsideMeansBelowTheFolder(string path, string root, bool inside) =>
        Assert.Equal(inside, Files.IsInside(path, root));

    [Fact]
    public void SameComparesWholePaths()
    {
        Assert.True(Files.Same(@"C:\Work\x\..\Data\", @"c:\work\data"));
        Assert.False(Files.Same(@"C:\work\data", @"C:\work\data-2"));
        Assert.False(Files.Same("", @"C:\work"));
    }

    [Fact]
    public void AtomicWriteReplacesTheFileAndLeavesNothingElse()
    {
        var path = _temp.At("new folder 100%", "é.json");
        Files.WriteAtomic(path, "one");
        Files.WriteAtomic(path, "two é");
        Assert.Equal("two é", File.ReadAllText(path));
        Assert.Single(Directory.GetFileSystemEntries(Path.GetDirectoryName(path)!));
    }

    [Fact]
    public void AFailedAtomicWriteKeepsTheOldFile()
    {
        var path = _temp.File("old", "list.json");
        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.ThrowsAny<Exception>(() => Files.WriteAtomic(path, "new"));
        Assert.Equal("old", File.ReadAllText(path));
        Assert.Single(Directory.GetFileSystemEntries(_temp.Root));
    }

    [Fact]
    public void AnAtomicWriteWaitsForAReaderToFinish()
    {
        var path = _temp.File("old", "list.json");
        var reader = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        // With a thread of its own, because the shared ones can all be busy for longer than the write waits.
        var closing = new Thread(() => { Thread.Sleep(100); reader.Dispose(); });
        closing.Start();
        Files.WriteAtomic(path, "new");
        closing.Join();
        Assert.Equal("new", File.ReadAllText(path));
    }
}
