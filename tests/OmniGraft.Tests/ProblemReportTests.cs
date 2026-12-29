using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

public sealed class ProblemReportTests
{
    private const string Project = "https://github.com/some/project";
    private static readonly Version Eleven = new(10, 0, 26300, 0);
    // All made up. One for each kind of thing that must never be shared.
    private static readonly string[] Private = ["jane", "doe", "example.org", "acme", "sk-ant-oat01", "eyJ", "secret", "Users", "\\", "@", "chat about"];
    private const string Path = @"C:\Users\jane.doe\acme-client", Mail = "jane.doe@example.org", Token = "sk-ant-oat01-secret", Chat = "chat about eyJsecret";

    private static ProblemReport Of(Checkup found, string? own = "0.7.3", int? accounts = 3, int failed = 1) =>
        ProblemReport.Of(found, own, true, Eleven, Architecture.X64, _ => (accounts, failed), true, true);

    private static Checkup With(string? version, string? problem = null, OwnBrowser.Browser? browser = null) =>
        new(Enum.GetValues<Provider>().Select(p => new AppCheck(p, Path + @"\app.exe", version, null, Path + @"\cli.exe", version)).ToList(), Path, true, browser, 3, problem);

    /// Every line there can be. What isn't listed here is not allowed.
    private const string Version = @"([0-9]+(\.[0-9]+){1,3}|version not known)";
    private static readonly Regex Allowed = new($@"^(|OmniGraft {Version}, (not )?installed with the setup|Windows 1[01], [0-9]+\.[0-9]+\.[0-9]+, [a-z0-9]+|Claude|ChatGPT|Antigravity|Kimi|Grok"
        + $@"|  App: (not found|{Version})(, [0-9.]+ downloaded)?|  Command: (not found|{Version})|  Accounts: (not known|[0-9]+(, last usage check failed for [0-9]+)?)|List of accounts: (fine|can't be read)"
        + "|Browser for accounts on the web: (Microsoft Edge|Google Chrome|not found)|Starts with Windows: (no|yes|yes, but Windows blocks it))$");

    public static TheoryData<string> Texts => new(Path, Mail, Token, Chat, "1.2.3 " + Mail, "1.2.3+" + Token, "1.2.3-" + Chat, "1.2.3\n" + Path, "jane 1.2.3");

    [Theory]
    [MemberData(nameof(Texts))]
    public void Nothing_private_gets_into_the_report_whatever_a_source_says(string text)
    {
        var report = Of(With(text, problem: text, browser: new(text, text, text)), own: text);
        foreach (var shared in new[] { report.Text, Uri.UnescapeDataString(report.IssueAddress(Project)[Project.Length..]) })
            Assert.All(Private, p => Assert.DoesNotContain(p, shared, StringComparison.OrdinalIgnoreCase));
        Assert.All(report.Text.Split('\n'), l => Assert.Matches(Allowed, l));
    }

    [Fact]
    public void Past_notifications_and_other_files_leave_no_trace_in_the_report()
    {
        using var temp = new ScratchFolder();
        var store = new AccountStore(temp.At("own")) { Variable = (_, _) => null };
        ProblemReport Now() => Of(Checkup.Of(store, [], () => null));
        var before = Now().Text;
        new PastNotices(store.Root).Add([new(Guid.NewGuid(), DateTimeOffset.UtcNow, NoticeKind.Limit, Mail, $"{Path} {Chat}") { App = Token, Account = "jane", Limit = "acme", Held = "secret" }], DateTimeOffset.UtcNow);
        Assert.Contains("jane.doe", File.ReadAllText(temp.At("own", "notices.jsonl")));
        new PastDictations(store.Root).Add(new(Guid.NewGuid(), DateTimeOffset.UtcNow, $"{Mail} {Chat}", 3), DateTimeOffset.UtcNow, 30);
        Assert.Contains("jane.doe", File.ReadAllText(temp.At("own", "dictations.jsonl")));
        File.WriteAllText(temp.At("own", "accounts.json"), $"{{ {Token} {Mail}");
        // Of the second file, only that it can't be read.
        Assert.Equal(before.Replace("List of accounts: fine", "List of accounts: can't be read"), Now().Text);
        Assert.All(Private, p => Assert.DoesNotContain(p, Now().Text, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void The_report_has_no_place_for_a_text()
    {
        var (seen, todo) = (new HashSet<Type>(), new Stack<Type>([typeof(ProblemReport)]));
        while (todo.TryPop(out var type))
        {
            if (!seen.Add(type)) continue;
            foreach (var its in type.GetProperties(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance).Where(p => p.Name is not ("EqualityContract" or nameof(ProblemReport.Text))))
            {
                var held = Nullable.GetUnderlyingType(its.PropertyType) ?? (its.PropertyType.IsGenericType ? its.PropertyType.GetGenericArguments()[0] : its.PropertyType);
                Assert.True(held.IsEnum || held == typeof(int) || held == typeof(bool) || held == typeof(System.Version) || held.Namespace == typeof(ProblemReport).Namespace, $"{type.Name}.{its.Name} is a {held.Name}");
                if (held.Namespace == typeof(ProblemReport).Namespace && !held.IsEnum) todo.Push(held);
            }
        }
        Assert.Equal(3, seen.Count);
    }

    [Fact]
    public void It_says_the_versions_and_the_state_in_words_and_numbers()
    {
        var found = new Checkup([new(Provider.Claude, Path, "1.24012.3", new(1, 24310, 0), Path, "2.3.41 (build)"), new(Provider.ChatGpt, Path, null, null, null, null)], Path, true, new("chrome", "x", Path), 3, null);
        Assert.Equal("""
            OmniGraft 0.7.3, installed with the setup
            Windows 11, 10.0.26300, x64

            Claude
              App: 1.24012.3, 1.24310.0 downloaded
              Command: 2.3.41
              Accounts: 3, last usage check failed for 1

            ChatGPT
              App: version not known
              Command: not found
              Accounts: 3, last usage check failed for 1

            List of accounts: fine
            Browser for accounts on the web: Google Chrome
            Starts with Windows: yes, but Windows blocks it
            """.ReplaceLineEndings("\n"), Of(found).Text);
        Assert.Contains("List of accounts: can't be read", Of(found with { AccountsProblem = "x" }).Text);
        // None and not known are different things to whoever reads the report.
        Assert.Contains("\n  Accounts: not known\n", Of(found, accounts: null, failed: 0).Text);
        Assert.Contains("\n  Accounts: 0\n", Of(found, accounts: 0, failed: 0).Text);
    }

    [Theory]
    [InlineData("26.1215.4120.0", "26.1215.4120.0")]
    [InlineData("2.3.41-beta.2", "2.3.41")]
    [InlineData("1.2.3.4.5", null)]
    [InlineData("v1.2.3", null)]
    [InlineData("7", null)]
    [InlineData("99999999999.1", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void A_version_is_only_its_numbers(string? written, string? plain) => Assert.Equal(plain, ProblemReport.Plain(written)?.ToString());

    [Fact]
    public void The_address_leads_to_the_form_with_the_whole_report_in_it()
    {
        var report = Of(With("1.2.3"));
        var address = report.IssueAddress(Project);
        Assert.StartsWith(Project + "/issues/new?template=bug.yml&version=0.7.3&windows=10.0.26300&doctor=", address);
        Assert.Equal(report.Text, Uri.UnescapeDataString(address[(address.IndexOf("&doctor=") + 8)..]));
        Assert.True(Uri.TryCreate(address, UriKind.Absolute, out _));
    }

    [Fact]
    public void The_address_is_never_too_long_for_a_browser()
    {
        var most = "999999999.999999999.999999999.999999999";
        var longest = Of(With(most, "x", new("edge", "", "")), most, int.MaxValue, int.MaxValue);
        Assert.InRange(longest.IssueAddress(Project).Length, 1, ProblemReport.LongestAddress);
        // A report that doesn't fit is left out as a whole, and the person is told to paste it.
        var small = longest.IssueAddress(Project, 600);
        Assert.InRange(small.Length, 1, 600);
        Assert.EndsWith("&doctor=" + Uri.EscapeDataString("Copy the report in OmniGraft and paste it here."), small);
    }

    [Fact]
    public void The_form_on_GitHub_has_the_fields_that_are_filled_in()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(System.IO.Path.Combine(folder!.FullName, "OmniGraft.slnx"))) folder = folder.Parent;
        var form = File.ReadAllText(System.IO.Path.Combine(folder.FullName, ".github", "ISSUE_TEMPLATE", "bug.yml"));
        foreach (Match field in Regex.Matches(Of(With("1.2.3")).IssueAddress(Project), "&([a-z-]+)=")) Assert.Matches($@"(?m)^\s+id: {field.Groups[1].Value}\r?$", form);
    }

    [Theory]
    [InlineData(new byte[] { 3, 0, 0, 0, 1, 2, 3, 4, 5, 6, 7, 8 }, true)]
    [InlineData(new byte[] { 2, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }, false)]
    // Not known, so nothing is said.
    [InlineData(new byte[] { 7, 0, 0, 0, 1, 2, 3, 4, 5, 6, 7, 8 }, false)]
    [InlineData(new byte[] { 3 }, false)]
    [InlineData(new byte[0], false)]
    [InlineData("3", false)]
    [InlineData(3, false)]
    [InlineData(null, false)]
    public void Only_what_Windows_surely_turned_off_counts_as_blocked(object? value, bool blocked) => Assert.Equal(blocked, StartupApproval.IsBlocked(value));
}
