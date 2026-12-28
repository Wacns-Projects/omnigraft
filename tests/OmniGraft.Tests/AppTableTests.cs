using System.Reflection;
using System.Runtime.CompilerServices;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

public sealed class AppTableTests
{
    private static string Page([CallerFilePath] string here = "") => File.ReadAllText(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "docs", "what-works.md")).ReplaceLineEndings("\n");

    [Fact]
    public void The_page_says_what_the_code_does() => Assert.Equal(AppTable.Markdown(), Page());

    [Fact]
    public void Each_line_asks_code_that_is_used_elsewhere_and_none_is_forgotten()
    {
        var parts = typeof(AppParts).GetMethods(BindingFlags.Public | BindingFlags.Static).Where(m => m.ReturnType == typeof(bool)).Select(m => m.Name).ToList();
        Assert.True(parts.Count > 8);
        Assert.DoesNotContain(parts, p => !AppTable.Lines.Any(l => l.From.Contains($"AppParts.{p}")));
        // No line decides by itself which app it is.
        Assert.DoesNotContain(AppTable.Lines, l => l.From.Contains("Provider.") || l.From.Contains("true"));
    }

    [Fact]
    public void Each_missing_one_has_a_reason() =>
        Assert.All(AppTable.Lines, l => Assert.All(Enum.GetValues<Provider>().Where(p => !l.Has(p)), p => Assert.EndsWith(".", l.Why(p))));
}
