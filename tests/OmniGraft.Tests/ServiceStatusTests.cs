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
            ServiceStatus.Parse(Claude)!);
        Assert.Equal([new("Errors in Codex", "minor", new(2026, 12, 24, 1, 3, 17, TimeSpan.Zero), false)], ServiceStatus.Parse(OpenAi)!);
        Assert.Empty(ServiceStatus.Parse("""{"incidents":[]}""")!);
    }

    [Fact]
    public void A_long_title_is_shortened_and_a_missing_one_or_time_does_no_harm()
    {
        var fault = Assert.Single(ServiceStatus.Parse($$"""{"incidents":[{"name":"{{new string('x', 5000)}}","status":"identified","impact":"minor","created_at":"soon"}]}""")!);
        Assert.Equal((120, null), (fault.Title.Length, fault.Since));
        Assert.EndsWith("…", fault.Title);
        Assert.Equal("", Assert.Single(ServiceStatus.Parse("""{"incidents":[{"name":7,"status":"identified","impact":"minor"}]}""")!).Title);
    }

    [Theory]
    [InlineData("")]
    [InlineData("<!DOCTYPE html>")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("""{"incidents":7}""")]
    [InlineData("""{"incidents":["a"]}""")]
    public void Anything_else_counts_as_unread(string text) => Assert.Null(ServiceStatus.Parse(text));

    [Fact]
    public async Task A_request_goes_to_the_makers_page_and_holds_nothing_about_the_person()
    {
        foreach (var (app, address) in new[] { (Provider.Claude, "https://status.claude.com/api/v2/incidents/unresolved.json"), (Provider.ChatGpt, "https://status.openai.com/api/v2/incidents.json") })
        {
            var web = new Web(HttpStatusCode.OK, OpenAi);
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
        Assert.Single(ServiceStatus.Parse("""{"incidents":[{"name":"Errors","status":"identified","impact":"minor","components":[{"name":"Claude API (api.anthropic.com)"},{"name":"Claude Code"}]}]}""")!);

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
