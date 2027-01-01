using System.Text;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

/// <summary>The texts of OpenClaw and Hermes, in made-up folders.</summary>
public sealed class OtherAssistantsTests : IDisposable
{
    private readonly ScratchFolder temp = new();
    private readonly Dictionary<string, string> variables = [];
    private OtherAssistants Its => new(new(temp.At("home"), temp.At("local"), variables.GetValueOrDefault), temp.At("own", OtherAssistants.BackupName));
    public void Dispose() => temp.Dispose();

    private string Claw(string text, params string[] parts) => temp.File(text, ["home", ".openclaw", .. parts]);
    private string Hermes(string text, params string[] parts) => temp.File(text, ["local", "hermes", .. parts]);
    private AssistantFolder Only => Assert.Single(Its.Look());
    private AssistantFile File(string name) => Its.Look().SelectMany(f => f.Files).Single(f => f.Name == name);
    private static byte[] Bytes(AssistantFile its) => System.IO.File.ReadAllBytes(its.Path);

    [Fact]
    public void Without_a_folder_there_is_nothing()
    {
        Assert.Empty(Its.Found());
        Assert.Empty(Its.Look());
    }

    [Fact]
    public void Only_the_files_with_known_names_are_shown()
    {
        foreach (var name in new[] { "AGENTS.md", "SOUL.md", "MEMORY.md", "TOOLS.md", "notes.md", ".env" }) Claw("a", "workspace", name);
        Claw("a", "workspace", "memory", "2027-01-01.md"); Claw("a", "workspace", "memory", "main.sqlite"); Claw("a", "workspace", "memory", "deep", "x.md");
        Claw("a", "workspace", "skills", "report", "SKILL.md"); Claw("a", "workspace", "skills", "report", "keys.md"); Claw("a", "workspace", "skills", ".hidden", "SKILL.md");
        Claw("secret", "credentials", "auth.json");
        foreach (var name in new[] { "SOUL.md", ".env", "auth.json", "config.yaml", "state.db" }) Hermes("a", name);
        Hermes("a", "memories", "MEMORY.md"); Hermes("a", "memories", "USER.md"); Hermes("a", "memories", "USER.md.lock"); Hermes("a", "skills", "work", "report", "SKILL.md"); Hermes("a", "skills", "plain", "SKILL.md");
        var all = Its.Look();
        Assert.Equal([OtherAssistant.OpenClaw, OtherAssistant.Hermes], all.Select(f => f.Of));
        Assert.Equal(["AGENTS.md", "SOUL.md", "MEMORY.md", @"memory\2027-01-01.md", @"skills\report\SKILL.md"], all[0].Files.Select(f => f.Name));
        Assert.Equal(["SOUL.md", @"memories\MEMORY.md", @"memories\USER.md", @"skills\plain\SKILL.md", @"skills\work\report\SKILL.md"], all[1].Files.Select(f => f.Name));
    }

    [Theory]
    [InlineData(".env", AssistantFileKind.Memory)] [InlineData(@"..\auth.json", AssistantFileKind.Work)] [InlineData(@"memory\..\..\openclaw.md", AssistantFileKind.Day)] [InlineData(@"memory\x.sqlite", AssistantFileKind.Day)]
    [InlineData(@"skills\a\keys.md", AssistantFileKind.Skill)] [InlineData(@"skills\..\SKILL.md", AssistantFileKind.Skill)] [InlineData("AGENTS.md", AssistantFileKind.Day)]
    public void Another_file_is_refused_whoever_names_it(string name, AssistantFileKind kind)
    {
        Claw("secret", "workspace", "AGENTS.md"); Claw("secret", "workspace", ".env"); Claw("secret", "auth.json"); Claw("secret", "openclaw.md");
        var its = new AssistantFile(OtherAssistant.OpenClaw, kind, name, temp.At("home", ".openclaw", "workspace"));
        Assert.Throws<GraftException>(() => Its.Read(its));
        Assert.Throws<GraftException>(() => Its.Save(its, "x", ""));
    }

    [Fact]
    public void Links_are_not_followed()
    {
        var outside = temp.Folder("outside");
        temp.File("secret", "outside", "MEMORY.md"); temp.File("secret", "outside", "day.md"); temp.File("secret", "outside", "SKILL.md");
        Claw("a", "workspace", "AGENTS.md");
        Files.CreateJunction(temp.At("home", ".openclaw", "workspace", "memory"), outside);
        temp.Folder("home", ".openclaw", "workspace", "skills");
        Files.CreateJunction(temp.At("home", ".openclaw", "workspace", "skills", "odd"), outside);
        Hermes("a", "SOUL.md");
        Files.CreateJunction(temp.At("local", "hermes", "memories"), outside);
        Assert.Equal(["AGENTS.md", "SOUL.md"], Its.Look().SelectMany(f => f.Files).Select(f => f.Name));
        Assert.Throws<GraftException>(() => Its.Read(new(OtherAssistant.Hermes, AssistantFileKind.Memory, @"memories\MEMORY.md", temp.At("local", "hermes"))));
        Assert.Equal("secret", System.IO.File.ReadAllText(temp.At("outside", "MEMORY.md")));
    }

    [Fact]
    public void A_folder_that_became_a_link_after_reading_is_not_written_to()
    {
        Hermes("one", "memories", "MEMORY.md");
        var its = File(@"memories\MEMORY.md");
        var was = Its.Read(its);
        Directory.Move(temp.At("local", "hermes", "memories"), temp.At("moved"));
        Files.CreateJunction(temp.At("local", "hermes", "memories"), temp.At("moved"));
        Assert.Throws<GraftException>(() => Its.Save(its, "two", was.Hash));
        Assert.Equal("one", System.IO.File.ReadAllText(temp.At("moved", "MEMORY.md")));
    }

    [Fact]
    public void The_workspace_comes_from_the_settings()
    {
        temp.File("a", "mine", "SOUL.md");
        Claw("\uFEFF{ // mine\n \"token\": \"secret\", \"agents\": { \"defaults\": { \"workspace\": \"" + temp.At("mine").Replace(@"\", @"\\") + "\", }, }, }", "openclaw.json");
        Assert.Equal(temp.At("mine"), Assert.Single(Only.Files).Root);
        // ~ is the home folder.
        temp.File("a", "home", "work", "USER.md");
        Claw("""{ "agents": { "defaults": { "workspace": "~/work" } } }""", "openclaw.json");
        Assert.Equal(temp.At("home", "work"), Assert.Single(Only.Files).Root);
        // The settings count before the variable, which counts before the usual place.
        temp.File("a", "other", "USER.md");
        variables["OPENCLAW_WORKSPACE_DIR"] = temp.At("other");
        Assert.Equal(temp.At("home", "work"), Assert.Single(Only.Files).Root);
        Claw("{}", "openclaw.json");
        Assert.Equal(temp.At("other"), Assert.Single(Only.Files).Root);
    }

    [Theory]
    [InlineData("{ agents: { defaults: { workspace: '~/x' } } }")] [InlineData("""{ "$include": "./more.json" }""")] [InlineData("""{ "agents": { "$include": "./more.json" } }""")]
    [InlineData("""{ "agents": { "defaults": { "workspace": "${HOME}/x" } } }""")] [InlineData("""{ "agents": { "defaults": { "workspace": "work" } } }""")] [InlineData("""{ "agents": { "defaults": { "workspace": 3 } } }""")]
    [InlineData("""{ "agents": { "defaults": { "workspace": "\\\\server\\x" } } }""")]
    public void Settings_that_are_not_sure_show_no_files(string settings)
    {
        Claw("a", "workspace", "AGENTS.md");
        Claw(settings, "openclaw.json");
        Assert.NotNull(Only.Problem);
        Assert.Empty(Only.Files);
    }

    [Fact]
    public void Other_places_come_from_their_variables()
    {
        temp.File("a", "state", "workspace", "AGENTS.md");
        variables["OPENCLAW_STATE_DIR"] = temp.At("state");
        Assert.Equal(temp.At("state", "workspace"), Assert.Single(Only.Files).Root);
        variables.Clear();
        temp.File("a", "home", ".openclaw-second", "workspace", "AGENTS.md");
        variables["OPENCLAW_PROFILE"] = "second";
        Assert.Equal(temp.At("home", ".openclaw-second", "workspace"), Assert.Single(Only.Files).Root);
        variables["OPENCLAW_PROFILE"] = @"..\second";
        Assert.Empty(Its.Found());
        variables.Clear();
        temp.File("a", "h", "SOUL.md");
        variables["HERMES_HOME"] = temp.At("h");
        Assert.Equal(temp.At("h"), Assert.Single(Only.Files).Root);
        variables["HERMES_HOME"] = @"%USERPROFILE%\h";
        Assert.Empty(Its.Found());
    }

    [Fact]
    public void A_change_keeps_the_line_ends_and_the_text_from_before()
    {
        Claw("one\r\ntwo\r\n", "workspace", "AGENTS.md");
        var its = File("AGENTS.md");
        var was = Its.Read(its);
        Assert.Null(Its.Earlier(its));
        // The same text in another form is no change.
        Assert.Equal(was, Its.Save(its, "one\ntwo\n", was.Hash));
        Assert.Null(Its.Earlier(its));
        var now = Its.Save(its, "one\nthree é\n", was.Hash);
        Assert.Equal(Encoding.UTF8.GetBytes("one\r\nthree é\r\n"), Bytes(its));
        Assert.Equal((now, "one\r\ntwo\r\n"), (Its.Read(its), Its.Earlier(its)));
        // Nothing is left beside it.
        Assert.Single(Directory.GetFileSystemEntries(its.Root));
        // The mark at its beginning stays, and one line end of Windows among others changes none of them.
        System.IO.File.WriteAllBytes(its.Path, Encoding.UTF8.GetBytes("\uFEFFone\r\ntwo\nthree\n"));
        now = Its.Save(its, "one\ntwo\nfour\n", Its.Read(its).Hash);
        Assert.Equal(Encoding.UTF8.GetBytes("\uFEFFone\ntwo\nfour\n"), Bytes(its));
        for (var i = 0; i < 15; i++) now = Its.Save(its, $"text {i}", now.Hash);
        Assert.Equal((10, "text 13"), (Directory.GetFiles(temp.At("own", OtherAssistants.BackupName)).Length, Its.Earlier(its)));
    }

    [Fact]
    public void What_the_assistant_wrote_meanwhile_is_not_lost()
    {
        var path = Claw("one", "workspace", "MEMORY.md");
        var its = File("MEMORY.md");
        var was = Its.Read(its);
        System.IO.File.WriteAllText(path, "one and more");
        var now = Assert.Throws<AssistantFileChangedException>(() => Its.Save(its, "mine", was.Hash)).Now;
        Assert.Equal(("one and more", "one and more"), (now.Text, System.IO.File.ReadAllText(path)));
        Its.Save(its, "mine", now.Hash);
        Assert.Equal(("mine", "one and more"), (System.IO.File.ReadAllText(path), Its.Earlier(its)));
        System.IO.File.Delete(path);
        Assert.Throws<GraftException>(() => Its.Save(its, "again", Its.Read(its).Hash));
        Assert.False(System.IO.File.Exists(path));
    }

    [Fact]
    public void Entries_of_Hermes_are_written_as_it_reads_them()
    {
        Hermes("first\n§\nsecond", "memories", "MEMORY.md");
        var its = File(@"memories\MEMORY.md");
        Its.Save(its, "  first \r\n § \r\n\r\n§\r\nwith § in it\r\nand a line\r\n§", Its.Read(its).Hash);
        Assert.Equal("first\n§\nwith § in it\nand a line", Encoding.UTF8.GetString(Bytes(its)));
        Assert.Equal(["a", "b"], OtherAssistants.Entries("§\na\n§\n§\nb"));
    }

    [Fact]
    public void Hermes_gets_no_more_than_it_takes_in()
    {
        Hermes("a", "memories", "USER.md"); Hermes("a", "memories", "MEMORY.md");
        var (user, memory) = (File(@"memories\USER.md"), File(@"memories\MEMORY.md"));
        Assert.Equal((1375, 2200, 0), (user.Most, memory.Most, new AssistantFile(OtherAssistant.Hermes, AssistantFileKind.Character, "SOUL.md", "x").Most));
        // Counted with the separators between entries, and a face as one sign.
        Assert.Equal((3, 7), (OtherAssistants.Letters("a 😀\n§\n"), OtherAssistants.Letters("a 😀\n§\nb")));
        var full = new string('a', 1370) + "\n§\n😀b";
        Assert.Equal(1375, OtherAssistants.Letters(full));
        var was = Its.Read(user);
        Assert.Contains("1 letter too long", Assert.Throws<GraftException>(() => Its.Save(user, full + "c", was.Hash)).Message);
        Assert.Equal("a", Its.Read(user).Text);
        Its.Save(user, full, was.Hash);
        // One that is too long already can be made shorter in steps.
        System.IO.File.WriteAllText(memory.Path, new string('a', 3000));
        Its.Save(memory, new string('a', 2500), Its.Read(memory).Hash);
        Assert.Equal(2500, Bytes(memory).Length);
    }

    [Fact]
    public void Nothing_is_saved_while_Hermes_saves()
    {
        Hermes("a", "memories", "USER.md");
        var its = File(@"memories\USER.md");
        var was = Its.Read(its);
        using (var held = new FileStream(Hermes("", "memories", "USER.md.lock"), FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite))
        {
            held.Lock(0, 1);
            Assert.Contains("is saving", Assert.Throws<GraftException>(() => Its.Save(its, "b", was.Hash)).Message);
        }
        Its.Save(its, "b", was.Hash);
        Assert.Equal("b", Its.Read(its).Text);
    }

    [Fact]
    public void What_is_no_text_or_too_large_is_not_shown()
    {
        var path = Claw("a", "workspace", "SOUL.md");
        var its = File("SOUL.md");
        foreach (var bytes in new byte[][] { [0xFF, 0xFE, 0x41, 0], [0x41, 0, 0x42], [0xC3, 0x28], new byte[OtherAssistants.Longest + 1] })
        {
            System.IO.File.WriteAllBytes(path, bytes);
            Assert.Throws<GraftException>(() => Its.Read(its));
            Assert.Throws<GraftException>(() => Its.Save(its, "x", ""));
            Assert.Equal(bytes, Bytes(its));
        }
    }
}
