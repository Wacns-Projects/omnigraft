using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

public class ProfilePathsTests
{
    private const string Jane = @"X:\Users\Jane Doe";
    private static string Hide(string text, string profile = Jane) => ProfilePaths.Hide(text, profile, p => p.Replace("Jane Doe", "JANEDO~1"));

    [Theory]
    [InlineData(@"'X:\Users\Jane Doe\a.txt' is in use.", @"'%USERPROFILE%\a.txt' is in use.")]
    [InlineData(@"x:\USERS\jane doe\a.txt", @"%USERPROFILE%\a.txt")]
    [InlineData(@"X:\Users\JANEDO~1\AppData", @"%USERPROFILE%\AppData")]
    [InlineData("X:/Users/Jane Doe/a.txt", "%USERPROFILE%/a.txt")]
    [InlineData(@"\\?\X:\Users\Jane Doe\a.txt", @"%USERPROFILE%\a.txt")]
    [InlineData(@"\\.\X:\Users\JANEDO~1\a.txt", @"%USERPROFILE%\a.txt")]
    [InlineData(@"\??\X:\Users\Jane Doe\a.txt", @"%USERPROFILE%\a.txt")]
    [InlineData(@"{""a"":""X:\\Users\\Jane Doe\\a.txt""}", @"{""a"":""%USERPROFILE%\\a.txt""}")]
    [InlineData("file:///X:/Users/Jane%20Doe/a.txt", "file:///%USERPROFILE%/a.txt")]
    [InlineData(@"It is X:\Users\Jane Doe. And X:\Users\Jane Doe", "It is %USERPROFILE%. And %USERPROFILE%")]
    public void The_folder_of_the_person_is_taken_out_however_it_is_written(string text, string left) => Assert.Equal(left, Hide(text));

    [Theory]
    [InlineData(@"X:\Users\Jane Doering\a.txt")]
    [InlineData(@"X:\Users\Jane Doe.old\a.txt")]
    [InlineData(@"X:\Users\Jane Doe-2\a.txt")]
    [InlineData(@"Y:\Users\Jane Doe")]
    [InlineData(@"X:\Users\Public\a.txt")]
    [InlineData("Nothing was found.")]
    public void Other_folders_stay(string text) => Assert.Equal(text, Hide(text));

    [Fact]
    public void A_profile_on_another_computer_is_taken_out_too()
    {
        const string far = @"\\server\homes\jane";
        Assert.Equal(@"%USERPROFILE%\a, %USERPROFILE%\b, %USERPROFILE%/c", Hide(@"\\server\homes\jane\a, \\?\UNC\server\homes\jane\b, //server/homes/jane/c", far));
        Assert.Equal(@"C:\a", Hide(@"C:\a", @"C:\"));
    }

    [Fact]
    public void Windows_own_short_name_and_the_folder_behind_a_link_are_known()
    {
        using var temp = new ScratchFolder();
        var real = temp.Folder("A folder with a long name");
        var link = temp.At("link");
        Files.CreateJunction(link, real);
        Assert.Equal(@"%USERPROFILE%\a, %USERPROFILE%\b", ProfilePaths.Hide($@"{link}\a, {Files.Real(real)}\b", link));
        var text = new System.Text.StringBuilder(260);
        // Some drives have no short names, and then none is written either.
        if (GetShortPathName(real, text, text.Capacity) > 0) Assert.Equal(@"%USERPROFILE%\a", ProfilePaths.Hide($@"{text}\a", real));
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll", EntryPoint = "GetShortPathNameW", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern int GetShortPathName(string path, System.Text.StringBuilder text, int size);
}
