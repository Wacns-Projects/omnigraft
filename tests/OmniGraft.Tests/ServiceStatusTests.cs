using System.IO.Compression;
using System.Net;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

public class ServiceStatusTests
{
    // Made up, in the form of the two pages.
    private const string Claude = """
        {"page":{"name":"Claude","url":"https://evil.example"},"incidents":[
          {"name":"Slow sign-in","status":"monitoring","impact":"minor","created_at":"2026-12-24T10:00:00.000Z","started_at":"2026-12-24T09:30:00.000Z","shortlink":"https://evil.example/a","components":[{"name":"claude.ai"}]},
          {"name":"  Errors\n for\u202e several\u001b[31m models ","status":"investigating","impact":"major","created_at":"2026-12-24T11:00:00.000Z","components":[{"name":"Claude Code"},{"name":"Claude for Government"}]},
          {"name":"Only elsewhere","status":"identified","impact":"critical","created_at":"2026-12-24T11:00:00Z","components":[{"name":"Claude Platform on AWS"},{"name":"Claude for Government"}]},
          {"name":"Planned work","status":"in_progress","impact":"maintenance","components":[]},
          {"name":"No impact set","status":"investigating","impact":"none","created_at":"2026-12-24T12:00:00Z","components":[]},
          {"name":"Only for programs","status":"identified","impact":"major","components":[{"name":"Claude Console (platform.claude.com)"},{"name":"Claude API (api.anthropic.com)"}]}]}
        """;
    private const string OpenAi = """
        {"page":{"name":"OpenAI"},"incidents":[
          {"id":"1","name":"Over","status":"resolved","impact":"major","created_at":"2026-12-20T01:03:17Z","resolved_at":"2026-12-20T03:45:50Z"},
          {"id":"2","name":"Errors in Codex","status":"identified","impact":"minor","created_at":"2026-12-24T01:03:17Z","incident_updates":[]}]}
        """;

    [Fact]
    public void Only_faults_that_are_not_over_and_touch_the_accounts_are_kept_as_plain_text()
    {
        Assert.Equal([new("Errors for several[31m models", "major", new(2026, 12, 24, 11, 0, 0, TimeSpan.Zero), false), new("Slow sign-in", "minor", new(2026, 12, 24, 9, 30, 0, TimeSpan.Zero), true),
            new("No impact set", "none", new(2026, 12, 24, 12, 0, 0, TimeSpan.Zero), false)],
            ServiceStatus.Parse(Provider.Claude, Claude)!);
        Assert.Equal([new("Errors in Codex", "minor", new(2026, 12, 24, 1, 3, 17, TimeSpan.Zero), false)], ServiceStatus.Parse(Provider.ChatGpt, OpenAi)!);
        Assert.Empty(ServiceStatus.Parse(Provider.Claude, """{"incidents":[]}""")!);
    }

    [Fact]
    public void A_long_title_is_shortened_and_a_missing_one_or_time_does_no_harm()
    {
        var fault = Assert.Single(ServiceStatus.Parse(Provider.Claude, $$"""{"incidents":[{"name":"{{new string('x', 5000)}}","status":"identified","impact":"minor","created_at":"soon"}]}""")!);
        Assert.Equal((120, null), (fault.Title.Length, fault.Since));
        Assert.EndsWith("…", fault.Title);
        Assert.Equal("", Assert.Single(ServiceStatus.Parse(Provider.Claude, """{"incidents":[{"name":7,"status":"identified","impact":"minor"}]}""")!).Title);
    }

    [Theory]
    [InlineData("")]
    [InlineData("<!DOCTYPE html>")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("""{"incidents":7}""")]
    [InlineData("""{"incidents":["a"]}""")]
    public void Anything_else_counts_as_unread(string text) => Assert.Null(ServiceStatus.Parse(Provider.Claude, text));

    [Fact]
    public async Task A_request_goes_to_the_makers_page_and_holds_nothing_about_the_person()
    {
        foreach (var (app, address) in new[] { (Provider.Claude, "https://status.claude.com/api/v2/incidents/unresolved.json"), (Provider.ChatGpt, "https://status.openai.com/api/v2/incidents.json"),
            (Provider.Kimi, "https://status.moonshot.cn/api/v2/incidents/unresolved.json"), (Provider.Grok, "https://status.x.ai/feed.xml") })
        {
            var web = new Web(HttpStatusCode.OK, app == Provider.Grok ? Feed(Item("a", "Grok Build: Terminal UI")) : OpenAi);
            Assert.Single((await ServiceStatus.ReadAsync(app, new HttpClient(web), default))!);
            Assert.Equal($"GET {address} User-Agent: OmniGraft", Assert.Single(web.Requests));
        }
        var none = new Web(HttpStatusCode.OK, OpenAi);
        Assert.Null(await ServiceStatus.ReadAsync(Provider.Antigravity, new HttpClient(none), default));
        Assert.Empty(none.Requests);
    }

    [Fact]
    public async Task A_page_that_fails_or_leads_elsewhere_counts_as_unread()
    {
        Assert.Null(await ServiceStatus.ReadAsync(Provider.Claude, new HttpClient(new Web(HttpStatusCode.BadGateway, OpenAi)), default));
        Assert.Null(await ServiceStatus.ReadAsync(Provider.Claude, new HttpClient(new Web(HttpStatusCode.Redirect, OpenAi)), default));
        Assert.Null(await ServiceStatus.ReadAsync(Provider.Claude, new HttpClient(new Web(HttpStatusCode.OK, "", new HttpRequestException("offline"))), default));
        Assert.Null(await ServiceStatus.ReadAsync(Provider.Claude, new HttpClient(new Web(HttpStatusCode.OK, "", new TaskCanceledException("slow"))), default));
    }

    [Fact]
    public async Task A_damaged_compressed_answer_counts_as_unread()
    {
        var damaged = new StreamContent(new GZipStream(new MemoryStream("not compressed at all"u8.ToArray()), CompressionMode.Decompress));
        Assert.Null(await ServiceStatus.ReadAsync(Provider.Claude, new HttpClient(new Web(HttpStatusCode.OK, "") { Content = damaged }), default));
    }

    [Fact]
    public async Task Only_a_caller_that_asks_for_it_is_told_that_there_is_no_connection()
    {
        static Task<IReadOnlyList<ServiceFault>?> Read(HttpRequestError error, bool throwsOffline) =>
            ServiceStatus.ReadAsync(Provider.Claude, new HttpClient(new Web(HttpStatusCode.OK, "", new HttpRequestException(error))), default, throwsOffline);
        foreach (var error in new[] { HttpRequestError.NameResolutionError, HttpRequestError.ConnectionError })
        {
            Assert.Null(await Read(error, false));
            await Assert.ThrowsAsync<HttpRequestException>(() => Read(error, true));
        }
        // A server did answer here.
        Assert.Null(await Read(HttpRequestError.InvalidResponse, true));
    }

    [Fact]
    public void A_fault_of_the_API_that_is_also_in_Claude_Code_is_kept() =>
        Assert.Single(ServiceStatus.Parse(Provider.Claude, """{"incidents":[{"name":"Errors","status":"identified","impact":"minor","components":[{"name":"Claude API (api.anthropic.com)"},{"name":"Claude Code"}]}]}""")!);

    [Fact]
    public void The_command_says_what_it_found_and_when_there_was_nothing_to_check()
    {
        static List<string> Said(params (Provider, IReadOnlyList<ServiceFault>?)[] answers) => StatusView.Lines(answers).Select(l => (l.IsProblem ? "! " : "") + l.Text).ToList();
        Assert.Equal(["None of the apps whose status page OmniGraft knows was found here. Name one to check it anyway, such as 'omnigraft status claude'."], Said());
        Assert.Equal(["ChatGPT: OpenAI reports 3 faults. https://status.openai.com", "  A (major, may be fixed by now)", "  B", "  C (may be fixed by now)"],
            Said((Provider.ChatGpt, [new("A", "major", null, true), new("B", "none", null, false), new("C", "none", null, true)])));
        Assert.Equal(["Claude: Anthropic reports no fault. https://status.claude.com", "! ChatGPT: the status page couldn't be read. It is at https://status.openai.com",
            "Antigravity: not checked. Google's public status pages cover only its edition for enterprises."], Said((Provider.Claude, []), (Provider.ChatGpt, null), (Provider.Antigravity, null)));
    }

    // Made up, in the form of status.moonshot.cn.
    [Fact]
    public void A_fault_of_Kimi_keeps_its_Chinese_title_and_one_only_for_programs_is_left_out()
    {
        const string page = """
            {"incidents":[
              {"name":"登录异常","status":"investigating","impact":"critical","started_at":"2026-12-24T17:25:13.773+08:00","components":[{"name":"Sign In / Sign Up"}]},
              {"name":"Slow answers","status":"monitoring","impact":"minor","components":[{"name":"K3"},{"name":"Open API"}]},
              {"name":"Only for programs","status":"identified","impact":"critical","components":[{"name":"Open API"},{"name":"Open Platform Portal"}]}]}
            """;
        Assert.Equal([new("登录异常", "critical", new(2026, 12, 24, 9, 25, 13, 773, TimeSpan.Zero), false), new("Slow answers", "minor", null, true)], ServiceStatus.Parse(Provider.Kimi, page)!);
    }

    /// Made up, in the form of status.x.ai/feed.xml. It has one entry for each part that a fault is in, all with the same guid, and the newest word on it first.
    private static string Item(string guid, string part, string title = "Errors", string severity = "disruption", string began = "Thu, 24 Dec 2026 09:30:00 GMT", string state = "investigating", params string[] said) => $"""
        <item><title>[{part}] {title}</title><link>https://evil.example/x</link><guid isPermaLink="false">{guid}</guid>
        <description><![CDATA[<h3>Status: {state.ToUpperInvariant()}</h3><p>Severity: {severity}</p><hr /><h4>Updates:</h4>{string.Concat((said.Length > 0 ? said : ["Investigating"]).Select(s => $"<div><p><strong>x</strong></p><h3>{s}</h3><p>Words of the maker.</p></div>"))}]]></description>
        <pubDate>{began}</pubDate><category>{severity}</category><category>{state}</category></item>
        """;
    private static string Feed(params string[] items) => $"""<?xml version="1.0" encoding="UTF-8" ?><rss version="2.0"><channel><title>Status</title>{string.Concat(items)}</channel></rss>""";

    /// No open entry was ever seen, so its words are not known. Only what is over or planned is left out.
    [Theory]
    [InlineData("ongoing", "Update", true)]
    [InlineData("unresolved", "Update", true)]
    [InlineData("in progress", "Identified", true)]
    [InlineData("investigating", "Something new", true)]
    [InlineData("resolved", "Update", false)]
    [InlineData("ongoing", "Resolved", false)]
    [InlineData("completed", "Update", false)]
    [InlineData("in progress", "Scheduled maintenance", false)]
    [InlineData("scheduled", "Update", false)]
    public void A_fault_of_Grok_with_words_that_are_not_known_is_shown_unless_one_says_that_it_is_over(string state, string said, bool isShown) =>
        Assert.Equal(isShown ? 1 : 0, ServiceStatus.Parse(Provider.Grok, Feed(Item("a", "Grok Build: Terminal UI", state: state, said: [said])))!.Count);

    [Fact]
    public void A_fault_of_Grok_of_an_unknown_weight_is_shown_without_one()
    {
        var fault = Assert.Single(ServiceStatus.Parse(Provider.Grok, Feed(Item("a", "Grok Build: Terminal UI", severity: "partial")))!);
        Assert.Equal(("Errors", ServiceStatus.NoImpact), (fault.Title, fault.Impact));
    }

    [Fact]
    public void A_damaged_feed_of_Grok_takes_no_time()
    {
        var item = $"<item><title>[Grok Build] x</title><description>&lt;h3&gt;{new string(' ', 700)}x</description><category>outage</category></item>";
        var watch = System.Diagnostics.Stopwatch.StartNew();
        ServiceStatus.Parse(Provider.Grok, Feed(item));
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), $"{watch.Elapsed}");
    }

    [Fact]
    public void A_fault_of_Grok_counts_once_with_its_gravest_word_and_only_while_it_is_not_over()
    {
        var found = ServiceStatus.Parse(Provider.Grok, Feed(
            Item("over", "Grok Build: Terminal UI", state: "resolved", said: ["Resolved", "Investigating"]),
            // The words don't agree, so it isn't surely open.
            Item("over too", "Grok Build: Terminal UI", state: "resolved", said: ["Investigating"]), Item("and this", "Grok Build: Terminal UI", state: "monitoring", said: ["Resolved", "Monitoring"]),
            Item("two", "Grok Build: Desktop", "Slow &quot;answers&quot;\u202e"), Item("two", "Grok Build: Terminal UI", "Slow &quot;answers&quot;\u202e", began: "Thu, 24 Dec 2026 09:10:00 GMT", state: "monitoring", said: ["Monitoring", "Investigating"]),
            Item("web", "Grok: grok.com", "No sign-in", "outage"), Item("small", "Something new", "A note", "info"),
            Item("odd", "Grok: grok.com", severity: "maintenance"), Item("planned", "Grok: grok.com", state: "scheduled", said: ["Scheduled"])));
        Assert.Equal([new("No sign-in", "major", new(2026, 12, 24, 9, 30, 0, TimeSpan.Zero), false), new("Slow \"answers\"", "minor", new(2026, 12, 24, 9, 10, 0, TimeSpan.Zero), true), new("A note", "none", new(2026, 12, 24, 9, 30, 0, TimeSpan.Zero), false)], found!);
    }

    [Theory]
    [InlineData("Grok API: Chat (Global, api.x.ai)"), InlineData("Grok Bot"), InlineData("Grok Bot: Imagine"), InlineData("Grok: iOS"), InlineData("Grok: Android"), InlineData("Grok: Imagine"), InlineData("Grok: Voice")]
    [InlineData("Grok Build: Agent SDK"), InlineData("Grok Build: Automations"), InlineData("Grok Build: Cloud Agents"), InlineData("Grok Build: Dashboard"), InlineData("Grok Build: Desktop"), InlineData("Grok Build: Review Agents (Bugbot)")]
    [InlineData("Grok Build: cursor.com"), InlineData("Grok Build: iOS"), InlineData("Origin")]
    public void A_fault_of_Grok_only_in_what_the_command_does_not_use_is_left_out(string part)
    {
        Assert.Empty(ServiceStatus.Parse(Provider.Grok, Feed(Item("a", part)))!);
        Assert.Single(ServiceStatus.Parse(Provider.Grok, Feed(Item("a", part), Item("a", "Third-party Model Providers")))!);
    }

    [Theory]
    [InlineData(""), InlineData("<!DOCTYPE html><html></html>"), InlineData("<html><body/></html>"), InlineData("""{"incidents":[]}"""), InlineData("<rss version='2.0'></rss>")]
    [InlineData("<!DOCTYPE rss [<!ENTITY a 'b'>]><rss version='2.0'><channel><title>&a;</title></channel></rss>")]
    public void Anything_but_the_feed_of_Grok_counts_as_unread(string text) => Assert.Null(ServiceStatus.Parse(Provider.Grok, text));

    [Fact]
    public void An_entry_of_the_feed_with_parts_missing_does_no_harm()
    {
        Assert.Empty(ServiceStatus.Parse(Provider.Grok, Feed())!);
        Assert.Empty(ServiceStatus.Parse(Provider.Grok, Feed("<item></item>", "<item><title>x</title><category>outage</category></item>"))!);
        var fault = Assert.Single(ServiceStatus.Parse(Provider.Grok, Feed(Item("", "Grok Build: Terminal UI", new string('x', 5000), began: "soon"), "<item/>"))!);
        Assert.Equal((120, null), (fault.Title.Length, fault.Since));
    }

    [Fact]
    public void The_command_says_the_same_of_Kimi_and_Grok()
    {
        Assert.Equal(["Kimi: Moonshot AI reports no fault. https://status.moonshot.cn", "! Grok: the status page couldn't be read. It is at https://status.x.ai"],
            StatusView.Lines([(Provider.Kimi, []), (Provider.Grok, null)]).Select(l => (l.IsProblem ? "! " : "") + l.Text));
        Assert.Contains("status.moonshot.cn", Internet.Places.Single(p => p.Use == InternetUse.Faults).Hosts);
        Assert.Contains("status.x.ai", Internet.Places.Single(p => p.Use == InternetUse.Faults).Hosts);
    }

    private sealed class Web(HttpStatusCode status, string body, Exception? error = null) : HttpMessageHandler
    {
        public List<string> Requests { get; } = [];
        public HttpContent? Content { get; init; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            Requests.Add($"{request.Method} {request.RequestUri} {string.Join("; ", request.Headers.Select(h => $"{h.Key}: {string.Join(",", h.Value)}"))}{(request.Content is null ? "" : " with content")}");
            return error is not null ? Task.FromException<HttpResponseMessage>(error) : Task.FromResult(new HttpResponseMessage(status) { Content = Content ?? new StringContent(body) });
        }
    }
}
