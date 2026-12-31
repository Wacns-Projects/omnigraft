using System.Net;
using System.Text.Json;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

/// What is sent to a messaging service, and where. Nothing here leaves the PC: a made-up service answers.
public sealed class MessageServicesTests
{
    // Put together here, or a search for lost secrets would take them for real ones.
    internal static readonly string BotToken = "123456789" + ":" + new string('A', 35), WebhookToken = string.Concat(Enumerable.Repeat("madeup", 8));
    private static readonly string Discord = "https://discord.com/api/" + "webhooks/" + "123456789012345678/" + WebhookToken, Slack = "https://hooks.slack.com/" + "services/" + "T0MADEUP/B0MADEUP/" + "madeupmadeupmadeup";

    private const string Own = "https://flows.example.com/webhook/made-up-path?key=made-up";
    private static MessageTarget Of(MessageService service) => service switch
    {
        MessageService.Telegram => MessageTarget.Read(service, "", "-1001234", BotToken).Its!,
        MessageService.Discord => MessageTarget.Read(service, "", "", Discord).Its!,
        MessageService.Slack => MessageTarget.Read(service, "", "", Slack).Its!,
        MessageService.Web => MessageTarget.Read(service, "", "", Own).Its!,
        _ => MessageTarget.Read(service, "", "", "made-up_Topic").Its!,
    };

    private sealed class Service(Func<HttpResponseMessage> answer) : HttpMessageHandler
    {
        public List<(string Address, JsonElement Body, string Headers)> Got { get; } = [];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal("application/json", request.Content!.Headers.ContentType!.MediaType);
            Got.Add((request.RequestUri!.AbsoluteUri, JsonDocument.Parse(await request.Content.ReadAsStringAsync(cancel)).RootElement, $"{request.Headers}"));
            return answer();
        }
    }

    private static async Task<(string Address, JsonElement Body, string Headers)> Sent(MessageTarget target, string title = "Claude usage is low", string text = "work: 5-hour limit, 9% left.")
    {
        var service = new Service(() => new(HttpStatusCode.OK));
        using var http = new HttpClient(service);
        await MessageSender.SendAsync(target, title, text, http, default);
        return Assert.Single(service.Got);
    }

    private static List<string> Names(JsonElement body) => [.. body.EnumerateObject().Select(p => p.Name)];

    [Fact]
    public async Task Each_service_gets_the_two_texts_and_nothing_else()
    {
        var ntfy = await Sent(Of(MessageService.Ntfy));
        // The topic is as good as a password, so it stands in no address.
        Assert.Equal("https://ntfy.sh/", ntfy.Address);
        Assert.Equal(["topic", "title", "message"], Names(ntfy.Body));
        Assert.Equal(("made-up_Topic", "Claude usage is low", "work: 5-hour limit, 9% left."), (ntfy.Body.GetProperty("topic").GetString(), ntfy.Body.GetProperty("title").GetString(), ntfy.Body.GetProperty("message").GetString()));

        var telegram = await Sent(Of(MessageService.Telegram));
        Assert.Equal($"https://api.telegram.org/bot{BotToken}/sendMessage", telegram.Address);
        Assert.Equal(["chat_id", "text"], Names(telegram.Body));
        Assert.Equal(("-1001234", "Claude usage is low\nwork: 5-hour limit, 9% left."), (telegram.Body.GetProperty("chat_id").GetString(), telegram.Body.GetProperty("text").GetString()));

        var discord = await Sent(Of(MessageService.Discord));
        Assert.Equal(Discord, discord.Address);
        Assert.Equal("**Claude usage is low**\nwork: 5-hour limit, 9% left.", discord.Body.GetProperty("content").GetString());
        Assert.Equal(0, discord.Body.GetProperty("allowed_mentions").GetProperty("parse").GetArrayLength());

        var slack = await Sent(Of(MessageService.Slack));
        Assert.Equal(Slack, slack.Address);
        Assert.Equal("Claude usage is low\nwork: 5-hour limit, 9% left.", slack.Body.GetProperty("text").GetString());
        Assert.All(new[] { ntfy, telegram, discord, slack }, s => Assert.Equal("User-Agent: OmniGraft", s.Headers.Trim()));
    }

    [Fact]
    public async Task A_name_can_neither_call_people_nor_become_a_link_and_a_long_text_still_fits()
    {
        const string name = "<!channel> @everyone [x](https://example.com) *a*";
        var discord = (await Sent(Of(MessageService.Discord), text: name)).Body.GetProperty("content").GetString()!;
        Assert.Contains(@"\<!channel\> @everyone \[x\]\(https://example.com\) \*a\*", discord);
        Assert.Contains("&lt;!channel&gt;", (await Sent(Of(MessageService.Slack), text: name)).Body.GetProperty("text").GetString());
        foreach (var service in Enum.GetValues<MessageService>())
        {
            var (_, body, _) = await Sent(Of(service), text: new string('*', 5000));
            Assert.InRange(body.GetRawText().Length, 100, 4000);
            if (service == MessageService.Discord) Assert.InRange(body.GetProperty("content").GetString()!.Length, 100, 2000);
        }
    }

    [Fact]
    public async Task An_own_address_gets_the_kind_of_event_and_may_be_at_home()
    {
        var service = new Service(() => new(HttpStatusCode.OK));
        using var http = new HttpClient(service);
        await MessageSender.SendAsync(Of(MessageService.Web), "Claude has finished", "work", http, default, MessageEvent.Agent);
        var (address, body, _) = Assert.Single(service.Got);
        Assert.Equal(Own, address);
        Assert.Equal(["source", "event", "title", "text", "time"], Names(body));
        Assert.Equal(("agent", "work"), (body.GetProperty("event").GetString(), body.GetProperty("text").GetString()));
        Assert.Equal("localhost", MessageTarget.Read(MessageService.Web, "", "", "http://localhost:5678/webhook/x").Its!.Host);
        var saved = Of(MessageService.Web);
        Assert.Equal(saved, MessageSecret.Reveal(saved.Service, saved.Server, "", MessageSecret.Hide(saved)));
    }

    public static TheoryData<MessageService, string, string, string, MessagePart> Wrong => new()
    {
        { MessageService.Web, "", "", "", MessagePart.Secret }, { MessageService.Web, "", "", "http://flows.example.com/x", MessagePart.Secret }, { MessageService.Web, "", "", "https://sam:pass@flows.example.com/x", MessagePart.Secret }, { MessageService.Web, "", "", "file:///c:/made-up", MessagePart.Secret },
        { MessageService.Ntfy, "http://ntfy.sh", "", "topic", MessagePart.Server }, { MessageService.Ntfy, "https://sam:pass@ntfy.example.com", "", "topic", MessagePart.Server },
        { MessageService.Ntfy, "https://ntfy.example.com/?a=b", "", "topic", MessagePart.Server }, { MessageService.Ntfy, "file:///c:/a", "", "topic", MessagePart.Server },
        { MessageService.Ntfy, "", "", "", MessagePart.Secret }, { MessageService.Ntfy, "", "", "a/b", MessagePart.Secret }, { MessageService.Ntfy, "", "", new string('a', 65), MessagePart.Secret },
        { MessageService.Telegram, "", "12", "", MessagePart.Secret }, { MessageService.Telegram, "", "12", "123:abc/../x", MessagePart.Secret }, { MessageService.Telegram, "", "a chat", BotToken, MessagePart.Chat },
        { MessageService.Discord, "", "", "https://example.com/api/webhooks/123456789012345678/" + WebhookToken, MessagePart.Secret }, { MessageService.Discord, "", "", Discord.Replace("https", "http"), MessagePart.Secret },
        { MessageService.Discord, "", "", Discord.Replace("discord.com", "discord.com:8443"), MessagePart.Secret }, { MessageService.Discord, "", "", Discord.Replace("discord.com", "discord.com.example.com"), MessagePart.Secret },
        { MessageService.Discord, "", "", Discord + "/../../../users", MessagePart.Secret }, { MessageService.Discord, "", "", Slack, MessagePart.Secret },
        { MessageService.Slack, "", "", Discord, MessagePart.Secret }, { MessageService.Slack, "", "", "https://hooks.slack.com/madeup", MessagePart.Secret },
    };

    [Theory]
    [MemberData(nameof(Wrong))]
    public void Only_https_and_the_services_own_addresses_are_taken_and_no_problem_repeats_what_was_typed(MessageService service, string server, string chat, string secret, MessagePart part)
    {
        var (its, at, problem) = MessageTarget.Read(service, server, chat, secret);
        Assert.Null(its);
        Assert.Equal(part, at);
        Assert.NotEmpty(problem);
        if (secret.Length > 5) Assert.DoesNotContain(secret, problem);
        Assert.DoesNotContain("sam", problem);
    }

    [Fact]
    public void Addresses_are_taken_as_people_copy_them()
    {
        Assert.Equal("https://ntfy.example.com/push", MessageTarget.Read(MessageService.Ntfy, " ntfy.example.com/push/ ", "", "t").Its!.Server);
        Assert.Equal(Discord, MessageTarget.Read(MessageService.Discord, "", "", " " + Discord.Replace("discord.com/api", "ptb.discord.com/api/v10") + "/ ").Its!.Secret);
        Assert.Equal("@madeup_news", MessageTarget.Read(MessageService.Telegram, "", "@madeup_news", BotToken).Its!.Chat);
    }

    [Fact]
    public async Task What_goes_wrong_is_said_without_the_secret()
    {
        foreach (var service in Enum.GetValues<MessageService>())
        {
            var target = Of(service);
            Assert.DoesNotContain(target.Secret, $"{target}");
            async Task<string> Problem(Func<HttpResponseMessage> answer)
            {
                using var http = new HttpClient(new Service(answer));
                var e = await Assert.ThrowsAsync<GraftException>(() => MessageSender.SendAsync(target, "a", "b", http, default));
                Assert.DoesNotContain(target.Secret, $"{e}");
                return e.Message;
            }
            Assert.Contains("refused it (code 404)", await Problem(() => new(HttpStatusCode.NotFound)));
            Assert.Contains("no more messages for a while", await Problem(() => new(HttpStatusCode.TooManyRequests)));
            Assert.Contains("doesn’t follow it", await Problem(() => new(HttpStatusCode.Found) { Headers = { Location = new("https://example.com") } }));
            Assert.Contains("the code 503", await Problem(() => new(HttpStatusCode.ServiceUnavailable)));
            Assert.Equal($"{target.Host} can’t be reached.", await Problem(() => throw new HttpRequestException($"no way to {target.Secret}")));
            Assert.Equal($"{target.Host} didn’t answer in time.", await Problem(() => throw new TaskCanceledException()));
        }
    }

    [Fact]
    public void The_saved_secret_can_be_read_only_for_its_own_service_and_server()
    {
        var target = MessageTarget.Read(MessageService.Ntfy, "https://ntfy.example.com", "", "made-up_Topic").Its!;
        var hidden = MessageSecret.Hide(target);
        Assert.DoesNotContain("made-up", hidden);
        Assert.Equal(target, MessageSecret.Reveal(target.Service, target.Server, "", hidden));
        Assert.Null(MessageSecret.Reveal(target.Service, "https://other.example.com", "", hidden));
        Assert.Null(MessageSecret.Reveal(MessageService.Slack, target.Server, "", hidden));
        Assert.Null(MessageSecret.Reveal(target.Service, target.Server, "", "-"));
        Assert.Null(MessageSecret.Reveal(target.Service, target.Server, "", ""));
    }
}
