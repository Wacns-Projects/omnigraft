using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

public sealed class PastDictationsTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 29, 12, 0, 0, TimeSpan.Zero);
    private readonly string root = Directory.CreateTempSubdirectory("omnigraft-test-").FullName;
    private readonly PastDictations past;
    public PastDictationsTests() => past = new(root);
    public void Dispose() => Directory.Delete(root, true);
    private string Place => Path.Combine(root, "dictations.jsonl");
    private static PastDictation One(string text, double daysAgo = 0, double seconds = 2) => new(Guid.NewGuid(), Now.AddDays(-daysAgo), text, seconds);
    private string[] Texts(int days = 30) => [.. past.Load(Now, days).Dictations.Select(d => d.Text)];

    [Fact]
    public void They_come_back_with_the_newest_first_and_leave_no_file_when_none_is_left()
    {
        Assert.Empty(Texts());
        past.Trim(Now, 30);
        past.Remove(new HashSet<Guid> { Guid.NewGuid() });
        // Reading, trimming and deleting make no file.
        Assert.Empty(Directory.GetFiles(root));
        var (a, b) = (One("a\u2028ä “x”", 1), One("b"));
        past.Add(a, Now, 30);
        past.Add(b, Now, 30);
        var (all, whole) = new PastDictations(root).Load(Now, 30);
        Assert.True(whole);
        Assert.Equal([b, a], all);
        past.Remove(new HashSet<Guid> { b.Id });
        Assert.Equal([a.Text], Texts());
        past.Remove(new HashSet<Guid> { a.Id });
        Assert.Empty(Directory.GetFiles(root));
    }

    [Fact]
    public void What_is_too_old_isnt_shown_and_leaves_the_file()
    {
        past.Add(One("old", 8), Now, 30);
        past.Add(One("new"), Now, 30);
        Assert.Equal(["new"], Texts(7));
        Assert.Contains("old", File.ReadAllText(Place));
        past.Trim(Now, 7);
        Assert.DoesNotContain("old", File.ReadAllText(Place));
        past.Trim(Now.AddDays(7), 7);
        Assert.False(File.Exists(Place));
    }

    [Fact]
    public void Erasing_everything_takes_them_along() => Assert.Contains(PastDictations.FileName, Erase.Items);

    [Fact]
    public void Only_the_newest_thousand_stay()
    {
        File.WriteAllLines(Place, Enumerable.Range(0, PastDictations.Most).Select(i => System.Text.Json.JsonSerializer.Serialize(One($"n{i}"))));
        past.Add(One("last"), Now, 30);
        var texts = Texts();
        Assert.Equal((PastDictations.Most, "last", "n1"), (texts.Length, texts[0], texts[^1]));
    }

    [Fact]
    public void A_damaged_line_costs_only_itself_and_a_file_in_use_is_never_written_over()
    {
        past.Add(One("a"), Now, 30);
        File.AppendAllText(Place, "{ broken\nnull\n{\"Text\":null}\n");
        var (all, whole) = past.Load(Now, 30);
        Assert.Equal((1, false), (all.Count, whole));
        var before = File.ReadAllText(Place);
        using (File.Open(Place, FileMode.Open, FileAccess.Read, FileShare.None)) Assert.ThrowsAny<IOException>(() => past.Add(One("b"), Now, 30));
        Assert.Equal(before, File.ReadAllText(Place));
        past.Remove(new HashSet<Guid> { all[0].Id });
        Assert.False(File.Exists(Place));
    }

    [Fact]
    public void The_sum_counts_words_only_where_spaces_part_them()
    {
        Assert.Equal(new DictationSum(0, null, TimeSpan.Zero, null), DictationSum.Of([]));
        Assert.Equal(4, One("It’s 5 – well-known things.").Words);
        Assert.Null(One("こんにちは").Words);
        Assert.Null(One("สวัสดี OK").Words);
        // The seconds of one that can't be counted don't make the others look slow.
        Assert.Equal(new DictationSum(3, 5, TimeSpan.FromSeconds(66), 50), DictationSum.Of([One("one two", seconds: 2), One("three four five", seconds: 4), One("こんにちは", seconds: 60)]));
        // Too little to tell.
        Assert.Null(DictationSum.Of([One("one two", seconds: 1)]).PerMinute);
    }
}
