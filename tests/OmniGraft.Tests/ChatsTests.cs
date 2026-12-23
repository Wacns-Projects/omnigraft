using System.Text;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

public sealed class ChatsTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "og-chats-" + Guid.NewGuid().ToString("N"));
    public ChatsTests() => Directory.CreateDirectory(root);
    public void Dispose() => Directory.Delete(root, true);

    /// Hands out a few bytes at a time, as a slow disk could.
    private sealed class Slowly(byte[] bytes, int step) : MemoryStream(bytes)
    {
        public override int Read(byte[] buffer, int offset, int count) => base.Read(buffer, offset, Math.Min(step, count));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(7)]
    [InlineData(1 << 20)]
    public void EachLineComesWithThePlaceWhereItBegins(int step)
    {
        var text = "one\n\nzwölf\nthree\nunfinis";
        var bytes = Encoding.UTF8.GetBytes(text);
        var lines = new List<(string, long)>();
        var end = TokenRecords.EachLine(new Slowly(bytes, step), (line, at) => { lines.Add((Encoding.UTF8.GetString(line.Span), at)); return true; }, default);
        Assert.Equal([("one", 0), ("zwölf", 5), ("three", 12)], lines);
        Assert.Equal(18, end);
        Assert.All(lines, l => Assert.Equal(l.Item1, Encoding.UTF8.GetString(bytes, (int)l.Item2, Encoding.UTF8.GetByteCount(l.Item1))));
    }

    [Fact]
    public void ALineBeyondTheFirstBufferKeepsItsPlace()
    {
        var longer = new string('x', 3 << 20);
        var lines = new List<(int, long)>();
        TokenRecords.EachLine(new MemoryStream(Encoding.UTF8.GetBytes($"a\n{longer}\nb\n")), (line, at) => { lines.Add((line.Length, at)); return true; }, default);
        Assert.Equal([(1, 0), (longer.Length, 2), (1, longer.Length + 3)], lines);
    }

    [Fact]
    public void ALineThatIsTooLongComesWithoutItsTextAndTheNextOneIsRight()
    {
        const int size = 9 << 20;
        var lines = new List<(int, long)>();
        TokenRecords.EachLine(new MemoryStream(Encoding.UTF8.GetBytes($"a\n{new string('x', size)}\nbc\n")), (line, at) => { lines.Add((line.Length, at)); return true; }, default, longest: 2 << 20);
        Assert.Equal([(1, 0), (0, 2), (2, size + 3)], lines);
    }

    [Fact]
    public void NoMoreLinesComeAfterARefusal()
    {
        var lines = 0;
        var end = TokenRecords.EachLine(new MemoryStream("a\nb\nc\n"u8.ToArray()), (_, _) => ++lines < 2, default);
        Assert.Equal((2, 4L), (lines, end));
    }

    [Theory]
    [InlineData(4000, false)]
    [InlineData(4001, true)]
    public void OnlyLongTextIsCut(int length, bool cut) =>
        Assert.Equal((cut, Math.Min(length, 4000)), (ChatFiles.Cut(Step(new('a', length))).IsCut, ChatFiles.Cut(Step(new('a', length))).Text.Length));

    [Fact]
    public void ACharacterOfTwoHalvesIsNotCutApart() => Assert.Equal(new string('a', 3999), ChatFiles.Cut(Step(new string('a', 3999) + "😀 and more")).Text);

    private static ChatStep Step(string text) => new(StepKind.Reply, null, "", text, default);

    [Fact]
    public void ACopyInAnotherFolderIsAnotherChat()
    {
        Chat In(string home) => new(new Account { Provider = Provider.Claude, Name = "work", DataDir = home, HomeDir = home }, "1", "f", "", "", default);
        Assert.Equal(In(root).Key, In(root.ToUpperInvariant() + "\\").Key);
        Assert.NotEqual(In(root).Key, In(root + "2").Key);
    }

    [Fact]
    public void AnAccountWithoutRecordsHasNoChats() => Assert.All(Enum.GetValues<Provider>(), p =>
        Assert.Empty(ChatFiles.List(new() { Provider = p, Name = "work", DataDir = Path.Combine(root, "data"), HomeDir = Path.Combine(root, "home") }, default).Chats));
}
