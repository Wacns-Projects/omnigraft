using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

/// <summary>Every kind of link that a path can go through. Those that lead away name a computer that can't exist, and nothing may be asked of it.</summary>
public sealed class MadeFilesLinksTests : IDisposable
{
    private const uint Mounted = 0xA0000003, Symbolic = 0xA000000C;
    private const string Away = @"\\nowhere.invalid\share", AwayInside = @"\??\UNC\nowhere.invalid\share", Asked = @"Network \\nowhere.invalid";
    private static readonly HashSet<string> Nobody = [];
    private readonly ScratchFolder temp = new();

    public MadeFilesLinksTests() => Wsl.RunningForTests.Value = () => [];
    public void Dispose() { Wsl.RunningForTests.Value = null; temp.Dispose(); }

    [Fact]
    public void Only_a_link_that_is_understood_is_followed_and_never_to_another_computer()
    {
        var file = temp.File("x", "real", "a.txt");
        var drive = DriveName(Path.GetPathRoot(temp.Root)!);
        var named = "Volume{11111111-2222-3333-4444-555555555555}";
        Directory.CreateSymbolicLink(temp.At("away"), Away);
        Directory.CreateSymbolicLink(temp.At(named), Away);
        (string Kind, string Expected, Func<string> Look)[] kinds =
        [
            ("no link", "There", () => Look(temp.At("real"))),
            ("a junction", "There", () => Look(Raw("j1", Names(Mounted, @"\??\" + temp.At("real"))))),
            ("a junction to nothing", "Gone", () => Look(Raw("j2", Names(Mounted, @"\??\" + temp.At("none"))))),
            ("a junction to another computer", Asked, () => Look(Raw("j3", Names(Mounted, AwayInside)))),
            ("a junction that says it leads elsewhere", Asked, () => Look(Raw("j4", Names(Mounted, AwayInside, shown: temp.At("real"))))),
            ("a junction to a device", "Unclear", () => Look(Raw("j5", Names(Mounted, @"\??\GLOBALROOT\Device\Mup\nowhere.invalid\share")))),
            ("a drive in a folder", "There", () => Look(Raw("d1", Names(Mounted, @"\??\" + drive)), file[3..])),
            ("a folder of a drive by its name", "Unclear", () => Look(Raw("d2", Names(Mounted, $@"\??\{drive}{temp.At("away")[3..]}")))),
            ("a symbolic link to a drive by its name", "Unclear", () => Look(Raw("d3", Names(Symbolic, @"\??\" + drive)), file[3..])),
            ("a symbolic link", "There", () => Look(Symbol("s1", temp.At("real")))),
            ("a symbolic link from its own folder", "There", () => Look(Symbol("s2", "real"))),
            ("a symbolic link to itself", "Unclear", () => Look(Symbol("s3", temp.At("s3")))),
            ("a symbolic link to another computer", Asked, () => Look(temp.At("away"))),
            ("one in the long form", Asked, () => Look(Symbol("s4", @"\\?\UNC\nowhere.invalid\share"))),
            ("one with the name of a drive in it", Asked, () => Look(Symbol("s5", Away + @"\Volume{1}"))),
            ("one to a link with the name of a drive", Asked, () => Look(Symbol("s6", named))),
            ("one that says it leads elsewhere", Asked, () => Look(Raw("s7", Names(Symbolic, AwayInside, shown: temp.At("real"))))),
            ("one after another", Asked, () => { Raw("s8", Names(Mounted, @"\??\" + temp.Root)); return Look(temp.At("s8", "away")); }),
            ("one to a drive of another computer", "Network Q:", () => Look(Symbol("s9", @"Q:\work"))),
            ("one into a Linux that is off", "LinuxOff", () => Look(Symbol("s10", @"\\wsl$\Nowhere\home"))),
            ("one of Linux", "Unclear", () => Look(Raw("o1", Own(0xA000001D, [2, 0, 0, 0, .. "/mnt/nas"u8])))),
            ("one of a kind that nobody knows", "Unclear", () => Look(Raw("o2", Foreign(0x20000042)))),
            // As files in the cloud and small ones of Windows are. They lead nowhere.
            ("a mark that is no link", "There", () => { Mark(temp.File("x", "o3.txt"), Foreign(0x00000042)); return Look(temp.Root, "o3.txt"); }),
            ("a drive that is a folder", "There", () => OnDrive(@"\??\" + temp.At("real"))),
            ("a drive that is a link", Asked, () => OnDrive(@"\??\" + temp.At("away"))),
            ("a drive that is another computer", Asked, () => OnDrive(AwayInside)),
        ];
        try
        {
            var wrong = kinds.Select(k => (k.Kind, k.Expected, Actual: k.Look())).Where(k => k.Expected != k.Actual).Select(k => $"Expected {k.Expected}, actual {k.Actual}: {k.Kind}").ToList();
            Assert.True(wrong.Count == 0, string.Join("\n", wrong));
        }
        finally
        {
            foreach (var link in new DirectoryInfo(temp.Root).EnumerateDirectories("*", new EnumerationOptions { AttributesToSkip = 0 }).Where(d => d.Attributes.HasFlag(FileAttributes.ReparsePoint)).ToList()) link.Delete();
        }
    }

    /// Another computer follows its own junctions. A symbolic link there would be followed from this PC, to anywhere.
    [Fact]
    public void Behind_what_was_allowed_no_link_leads_on()
    {
        temp.File("x", "real", "a.txt");
        Files.CreateJunction(temp.At("junction"), temp.At("real"));
        Directory.CreateSymbolicLink(temp.At("symbolic"), temp.At("real"));
        var drive = temp.Root[..2].ToUpperInvariant();
        MadeState On(string link) => MadeFiles.Look(MadeFiles.Of(temp.At(link, "a.txt"), "", null, null), new HashSet<string> { drive }, _ => true).State;
        Assert.Equal((MadeState.There, MadeState.There, MadeState.Unclear), (On("real"), On("junction"), On("symbolic")));
        foreach (var link in new[] { "junction", "symbolic" }) Directory.Delete(temp.At(link));
    }

    /// Explorer is shown what is left, which must not lead through a link that nobody looked at.
    [Fact]
    public void What_is_gone_says_how_far_its_path_is_known()
    {
        temp.Folder("real");
        Files.CreateJunction(temp.At("link"), temp.At("real"));
        var look = MadeFiles.Look(MadeFiles.Of(temp.At("link", "none", "deeper", "a.txt"), "", null, null), Nobody, _ => false);
        Assert.Equal((MadeState.Gone, temp.At("real").ToUpperInvariant()), (look.State, look.Real.ToUpperInvariant()));
        Directory.Delete(temp.At("link"));
    }

    private static string Look(string folder, string file = "a.txt")
    {
        var look = MadeFiles.Look(MadeFiles.Of($@"{folder}\{file}", "", null, null), Nobody, drive => drive == "Q");
        return $"{look.State} {look.Computer}".Trim();
    }

    private string Symbol(string name, string target) => Directory.CreateSymbolicLink(temp.At(name), target).FullName;
    private string Raw(string name, byte[] data) { var folder = temp.Folder(name); Mark(folder, data); return folder; }

    /// Only for this person, and only while it is looked at.
    private static string OnDrive(string target)
    {
        var drive = "ZYXWVUTS".Select(d => $"{d}:").First(d => !Directory.Exists(d + '\\'));
        Assert.True(DefineDosDevice(9, drive, target));
        try { return Look(drive); }
        finally { DefineDosDevice(15, drive, target); }
    }

    private static string DriveName(string root)
    {
        var name = new StringBuilder(60);
        Assert.True(GetVolumeNameForVolumeMountPoint(root, name, name.Capacity));
        return name.ToString()[4..];
    }

    /// What Windows saves of a junction or a symbolic link: where it leads, and what is shown of that.
    private static byte[] Names(uint tag, string target, string? shown = null)
    {
        var (its, other) = (Encoding.Unicode.GetBytes(target), Encoding.Unicode.GetBytes(shown ?? target));
        byte[] names = [.. BitConverter.GetBytes((ushort)0), .. BitConverter.GetBytes((ushort)its.Length), .. BitConverter.GetBytes((ushort)(its.Length + 2)), .. BitConverter.GetBytes((ushort)other.Length),
            .. tag == Symbolic ? new byte[4] : [], .. its, 0, 0, .. other, 0, 0];
        return Own(tag, names);
    }

    private static byte[] Own(uint tag, byte[] rest) => [.. BitConverter.GetBytes(tag), .. BitConverter.GetBytes(rest.Length), .. rest];
    /// A kind that isn't from Microsoft has the number of its maker.
    private static byte[] Foreign(uint tag) => [.. BitConverter.GetBytes(tag), 4, 0, 0, 0, .. Guid.NewGuid().ToByteArray(), 1, 2, 3, 4];

    private static void Mark(string path, byte[] data)
    {
        using var handle = CreateFile(path, 0x40000000, 0, 0, 3, 0x02200000, 0);
        Assert.True(!handle.IsInvalid && DeviceIoControl(handle, 0x000900A4, data, data.Length, 0, 0, out _, 0), $"{path}: {Marshal.GetLastPInvokeError()}");
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string name, uint access, uint share, nint security, uint disposition, uint flags, nint template);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(SafeFileHandle handle, uint code, byte[] input, int inputLength, nint output, int outputLength, out int length, nint overlapped);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool DefineDosDevice(uint flags, string name, string target);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool GetVolumeNameForVolumeMountPoint(string root, StringBuilder name, int length);
}
