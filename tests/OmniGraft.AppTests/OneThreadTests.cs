using System.Text.RegularExpressions;
using Xunit;

namespace OmniGraft.AppTests;

public sealed partial class OneThreadTests
{
    /// Seen on GitHub's PC: two accounts were read at once, and the one that had seen less wrote the line above them last.
    [Fact]
    public void Tests_that_wait_for_a_model_do_one_thing_at_a_time()
    {
        var folder = Path.Combine(AppTests.AppSource(), "..", "..", "tests", "OmniGraft.AppTests");
        var wrong = Directory.GetFiles(folder, "*.cs").GroupBy(f => Path.GetFileName(f).Split('.')[0], File.ReadAllText).Select(g => (g.Key, Text: string.Concat(g)))
            // It is about being without a window's thread.
            .Where(c => c.Key != nameof(AsksTests) && Waits().IsMatch(c.Text) && Makes().IsMatch(c.Text) && !c.Text.Contains("SetSynchronizationContext(new OneThread())")).Select(c => c.Key);
        Assert.Empty(wrong);
    }

    [GeneratedRegex(@"public async Task \w+\(")] private static partial Regex Waits();
    [GeneratedRegex(@"new (MainModel|AgentsModel|StorageModel)\(")] private static partial Regex Makes();
}
