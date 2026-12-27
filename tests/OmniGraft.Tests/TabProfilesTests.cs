using System.Text;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

/// The line for Tab in made-up profiles. None of this PC is looked at.
public sealed class TabProfilesTests : IDisposable
{
    private const string Policy = "ExecutionPolicy", Chosen = @"Software\Microsoft\PowerShell\1\ShellIds\Microsoft.PowerShell", Ruled = @"Software\Policies\Microsoft\Windows\PowerShell", RuledSeven = @"Software\Policies\Microsoft\PowerShellCore";
    private static readonly string Line = TabCompletion.Line(TabCompletion.PowerShell);
    private readonly ScratchFolder temp = new();
    private readonly Dictionary<(bool, string, string), object> registry = [];
    private readonly TabProfiles tabs;
    private readonly string seven, five;

    public TabProfilesTests()
    {
        tabs = Of(temp.Folder("pwsh"));
        // As every PowerShell 7 brings it.
        temp.File("""{ "Microsoft.PowerShell:ExecutionPolicy": "RemoteSigned" }""", "pwsh", "powershell.config.json");
        (seven, five) = (temp.At("documents", "PowerShell", "Microsoft.PowerShell_profile.ps1"), temp.At("documents", "WindowsPowerShell", "Microsoft.PowerShell_profile.ps1"));
    }
    public void Dispose() => temp.Dispose();
    private TabProfiles Of(string? newer) => new(temp.At("documents"), newer, (machine, key, name) => registry.GetValueOrDefault((machine, key, name)));
    private static void Make(string file, byte[] bytes) { Directory.CreateDirectory(Path.GetDirectoryName(file)!); File.WriteAllBytes(file, bytes); }

    [Fact]
    public void AddsItOnlyWherePowerShellReadsAProfile()
    {
        Assert.False(tabs.Look().IsOn);
        tabs.Add();
        Assert.Equal(Line + "\r\n", File.ReadAllText(seven));
        // It would show an error in each new window.
        Assert.False(File.Exists(five));
        Assert.True(tabs.Look().IsOn);
        Assert.Equal([("PowerShell 7", true, true), ("Windows PowerShell 5.1", false, false)], tabs.Look().Shells.Select(s => (s.Name, s.HasLine, s.Problem is null)));

        // It can still be taken out, and turned on again for the other one.
        registry[(false, Chosen, Policy)] = "RemoteSigned";
        Assert.True(tabs.Look().IsOn);
        tabs.Add();
        Assert.Equal(Line + "\r\n", File.ReadAllText(five));
        Assert.Equal(Line + "\r\n", File.ReadAllText(seven));
        tabs.Remove();
        Assert.False(File.Exists(seven) || File.Exists(five));
    }

    [Theory]
    [InlineData("", "\r\n")]
    [InlineData("Set-Alias a b", "\r\n")]
    [InlineData("Set-Alias a b\r\n", "\r\n")]
    [InlineData("one\ntwo\n", "\n")]
    public void KeepsWhatIsInAProfileLetterForLetter(string before, string end)
    {
        foreach (var (letters, mark) in new (Encoding, byte[])[] { (Encoding.Latin1, []), (Encoding.Latin1, [0xEF, 0xBB, 0xBF]), (Encoding.Unicode, [0xFF, 0xFE]), (Encoding.BigEndianUnicode, [0xFE, 0xFF]) })
        {
            // Not UTF-8, as an old editor writes it.
            byte[] old = [.. mark, .. letters.GetBytes(before.Length == 0 ? "" : "# caf\u00E9" + end + before)];
            Make(seven, old);
            tabs.Add();
            var added = File.ReadAllBytes(seven);
            Assert.Equal(old, added[..old.Length]);
            Assert.EndsWith((before.Length > 0 && !before.EndsWith('\n') ? end : "") + Line + end, letters.GetString(added));
            tabs.Add();
            Assert.Equal(added, File.ReadAllBytes(seven));
            tabs.Remove();
            if (before.Length == 0 && mark.Length == 0) { Assert.False(File.Exists(seven)); continue; }
            if (before.Length > 0) Assert.Equal([.. old, .. letters.GetBytes(before.EndsWith('\n') ? "" : end)], File.ReadAllBytes(seven));
        }
    }

    [Fact]
    public void KnowsALineThatThePersonPutThere()
    {
        var all = Path.Combine(Path.GetDirectoryName(seven)!, "profile.ps1");
        Make(all, Encoding.UTF8.GetBytes("# mine\r\n  " + Line + "\r\nSet-Alias a b\r\n"));
        Assert.True(tabs.Look().IsOn);
        tabs.Add();
        Assert.False(File.Exists(seven));
        tabs.Remove();
        Assert.Equal("# mine\r\nSet-Alias a b\r\n", File.ReadAllText(all));
        // Turned into a comment, it is off.
        File.WriteAllText(all, "# " + Line);
        Assert.False(tabs.Look().IsOn);
        tabs.Remove();
        Assert.Equal("# " + Line, File.ReadAllText(all));
    }

    [Fact]
    public void LeavesAProfileAloneThatItCouldBreak()
    {
        foreach (var bytes in new[] { Encoding.ASCII.GetBytes("a\r\n# SIG # Begin signature block\r\n# x\r\n# SIG # End signature block\r\n"), [0xFF, 0xFE, 0, 0, 65, 0, 0, 0], [65, 0, 66, 0], [0xFF, 0xFE, 65] })
        {
            Make(seven, bytes);
            Assert.NotNull(tabs.Look().Shells[0].Problem);
            Assert.Throws<GraftException>(tabs.Add);
            Assert.Equal(bytes, File.ReadAllBytes(seven));
        }
        // Signed with the line in it. Taking it out would break the signature, and with it the whole profile.
        var signed = Line + "\r\n# SIG # Begin signature block\r\n# x\r\n# SIG # End signature block\r\n";
        File.WriteAllText(seven, signed);
        Assert.Throws<GraftException>(tabs.Remove);
        Assert.Equal(signed, File.ReadAllText(seven));
        File.WriteAllText(seven, "mine");
        File.SetAttributes(seven, FileAttributes.ReadOnly);
        Assert.Throws<GraftException>(tabs.Add);
        File.SetAttributes(seven, FileAttributes.Normal);
        Assert.Equal("mine", File.ReadAllText(seven));
    }

    [Theory]
    [InlineData(null, null, false)]
    [InlineData("AllSigned", "Bypass", false)]
    [InlineData("Undefined", "RemoteSigned", true)]
    [InlineData("remotesigned", "Restricted", true)]
    public void AsksWhatWindowsPowerShellMayRun(string? own, string? machine, bool may)
    {
        if (own is not null) registry[(false, Chosen, Policy)] = own;
        if (machine is not null) registry[(true, Chosen, Policy)] = machine;
        Assert.Equal(may, Of(null).Look().Shells.Single().Problem is null);
        // What an administrator rules comes before.
        (registry[(true, Ruled, "EnableScripts")], registry[(true, Ruled, Policy)]) = (1, may ? "AllSigned" : "RemoteSigned");
        Assert.Equal(!may, Of(null).Look().Shells.Single().Problem is null);
        registry[(true, Ruled, "EnableScripts")] = 0;
        Assert.NotNull(Of(null).Look().Shells.Single().Problem);
        Assert.Throws<GraftException>(Of(null).Add);
        Assert.False(Directory.Exists(temp.At("documents")));
    }

    [Fact]
    public void AsksWhatPowerShell7MayRun()
    {
        string? Problem() => tabs.Look().Shells[0].Problem;
        Assert.Null(Problem());
        // Without any choice PowerShell runs no scripts. Only for the one from the Store it can't be read.
        temp.File("{}", "pwsh", "powershell.config.json");
        Assert.NotNull(Problem());
        Assert.Null(Of(temp.Folder("WindowsApps")).Look().Shells[0].Problem);
        // Nor where only a small program leads to it, as with Scoop.
        Assert.Null(Of(temp.Folder("shims")).Look().Shells[0].Problem);
        temp.File("""{ "Microsoft.PowerShell:ExecutionPolicy": "RemoteSigned", "PowerShellPolicies": { "ScriptExecution": { "EnableScripts": false } } }""", "pwsh", "powershell.config.json");
        Assert.NotNull(Problem());
        temp.File("""{ "PowerShellPolicies": { "ScriptExecution": { "EnableScripts": true, "ExecutionPolicy": "RemoteSigned" } } }""", "pwsh", "powershell.config.json");
        Assert.Null(Problem());
        temp.File("""{ "Microsoft.PowerShell:ExecutionPolicy": "AllSigned" }""", "pwsh", "powershell.config.json");
        Assert.NotNull(Problem());
        temp.File("""{ "Microsoft.PowerShell:ExecutionPolicy": "RemoteSigned" }""", "documents", "PowerShell", "powershell.config.json");
        Assert.Null(Problem());
        registry[(true, RuledSeven, "EnableScripts")] = 0;
        Assert.NotNull(Problem());
        registry[(true, RuledSeven, "UseWindowsPowerShellPolicySetting")] = 1;
        (registry[(true, Ruled, "EnableScripts")], registry[(true, Ruled, Policy)]) = (1, "RemoteSigned");
        Assert.Null(Problem());
    }

    [Fact]
    public void WhatIsAddedInOnePlaceIsNotedWhenAnotherFails()
    {
        registry[(false, Chosen, Policy)] = "RemoteSigned";
        var store = new AccountStore(temp.At("store")) { UserPath = new MadeUpPath { Value = ("C:\\Tools", true) } };
        var shorts = new ShortCommands(store);
        Make(five, Encoding.ASCII.GetBytes("mine"));
        using (new FileStream(five, FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.Throws<GraftException>(() => tabs.SetUp(shorts));
        Assert.Equal((true, true), (tabs.Look().IsOn, shorts.Tab));
        Assert.Equal("mine", File.ReadAllText(five));
        tabs.Add();
        using (new FileStream(five, FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.Throws<GraftException>(() => tabs.Set(shorts, false));
        // Never wanted again, wherever it could be taken out.
        Assert.Equal((false, false), (File.Exists(seven), shorts.Tab));
    }

    [Fact]
    public void AProfileKeepsItsOtherNamesAndMarks()
    {
        Make(seven, Encoding.ASCII.GetBytes("# mine\r\n"));
        var other = temp.At("dotfiles.ps1");
        Assert.True(CreateHardLink(other, seven, 0));
        File.WriteAllText(seven + ":note", "kept");
        tabs.Add();
        Assert.Contains(Line, File.ReadAllText(other));
        tabs.Remove();
        Assert.Equal(("# mine\r\n", "kept"), (File.ReadAllText(other), File.ReadAllText(seven + ":note")));
    }
    [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool CreateHardLink(string file, string there, nint nothing);

    [Fact]
    public void UninstallingTakesItOutInOddCasesToo()
    {
        var store = new AccountStore(temp.At("store")) { UserPath = new MadeUpPath { Value = ("C:\\Tools", true) } };
        var (shorts, program) = (new ShortCommands(store), temp.File("the program", "app", "omnigraft.exe"));
        void Install() { shorts.SetUp(program); tabs.SetUp(shorts); }
        void Uninstall(TabProfiles its) { shorts.RemoveAll(program); its.Uninstall(shorts); }

        // PowerShell 7 went first. That isn't the person's no to Tab.
        Install();
        Uninstall(Of(null));
        Assert.Equal((false, true), (File.Exists(seven), shorts.Tab));
        // Nor is a profile that can't be read now.
        Install();
        using (new FileStream(seven, FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.Throws<GraftException>(() => Uninstall(tabs));
        Assert.True(shorts.Tab);
        // A list that can't be read any more. The switch takes the line out all the same.
        Install();
        File.WriteAllText(Path.Combine(store.Root, "short-commands.json"), "{");
        Assert.Throws<GraftException>(() => tabs.Set(shorts, false));
        Assert.False(File.Exists(seven));
        File.Delete(Path.Combine(store.Root, "short-commands.json"));
        Install();
        File.WriteAllText(Path.Combine(store.Root, "short-commands.json"), "{");
        Uninstall(tabs);
        Assert.False(File.Exists(seven));
    }

    [Fact]
    public void TheInstallerAddsItOnceAndUninstallingTakesItOut()
    {
        var path = new MadeUpPath { Value = ("C:\\Tools", true) };
        var store = new AccountStore(temp.At("store")) { UserPath = path };
        var (shorts, program) = (new ShortCommands(store), temp.File("the program", "app", "omnigraft.exe"));
        bool Install() => shorts.SetUp(program) && tabs.SetUp(shorts);
        void Uninstall() { shorts.RemoveAll(program); tabs.Uninstall(shorts); }

        Assert.True(Install());
        Assert.True(tabs.Look().IsOn);
        // The first start comes after it, and shows the setup guide.
        Assert.True(Erase.IsUnused(store.Root));
        Uninstall();
        Assert.False(File.Exists(seven));
        Assert.True(Install());
        // Taken away by hand or by the switch, it stays away.
        File.Delete(seven);
        Uninstall();
        Assert.False(Install());
        Assert.False(tabs.Look().IsOn);
        tabs.Set(shorts, true);
        Uninstall();
        Assert.True(Install());
        tabs.Set(shorts, false);
        Assert.False(File.Exists(seven));
        Uninstall();
        Assert.False(Install());
        Assert.False(File.Exists(seven));

        // Another omnigraft still needs it.
        tabs.Set(shorts, true);
        shorts.RemoveItself();
        path.Value = (Path.GetDirectoryName(program)!, true);
        Uninstall();
        Assert.True(tabs.Look().IsOn);
    }
}
