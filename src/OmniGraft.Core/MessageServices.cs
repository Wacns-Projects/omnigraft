using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace OmniGraft.Core;

/// <summary>Services that a limit notification can be sent to. All of them take it without an account of ours, by an interface that their makers describe for everybody.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<MessageService>))]
public enum MessageService { Ntfy, Telegram, Discord, Slack, Web }

/// <summary>What a message is about. An own web address is told, so that a flow there can choose.</summary>
public enum MessageEvent { Limit, Agent, Test }

/// <summary>The box of the form that something is wrong with.</summary>
public enum MessagePart { Server, Chat, Secret }

/// <summary>Where messages go. Secret is what lets somebody write there: the topic of ntfy, the token of a Telegram bot, or the address of a webhook. It is never shown, noted or put into an error.</summary>
public sealed partial record MessageTarget
{
    private MessageTarget(MessageService service, string server, string chat, string secret) => (Service, Server, Chat, Secret) = (service, server, chat, secret);

    public const string UsualServer = "https://ntfy.sh";
    public MessageService Service { get; }
    /// Only of ntfy, which people can run themselves, and of an own address, without its path.
    public string Server { get; }
    /// Only of Telegram.
    public string Chat { get; }
    public string Secret { get; }
    public string Host => HostOf(Service, Server);

    public static string HostOf(MessageService service, string server) => service switch
    {
        MessageService.Telegram => "api.telegram.org", MessageService.Discord => "discord.com", MessageService.Slack => "hooks.slack.com",
        MessageService.Web => OwnAddress(server)?.IdnHost ?? "", _ => Address(server)?.IdnHost ?? "",
    };

    /// Without the secret, whoever writes it down.
    public override string ToString() => $"{Service}, {Host}";

    [GeneratedRegex(@"\A[-_A-Za-z0-9]{1,64}\z")] private static partial Regex Topic();
    [GeneratedRegex(@"\A[0-9]{4,20}:[-_A-Za-z0-9]{20,100}\z")] private static partial Regex BotToken();
    [GeneratedRegex(@"\A(-?[0-9]{1,20}|@[A-Za-z][A-Za-z0-9_]{3,40})\z")] private static partial Regex ChatId();
    [GeneratedRegex(@"\A/api/(?:v[0-9]+/)?(webhooks/[0-9]{5,25}/[-_A-Za-z0-9]{20,120})/?\z")] private static partial Regex DiscordPath();
    [GeneratedRegex(@"\A/(services/[A-Za-z0-9]{2,30}/[A-Za-z0-9]{2,30}/[A-Za-z0-9]{8,80})/?\z")] private static partial Regex SlackPath();

    /// Only https, and nothing in it that would be sent on or could hold a password.
    private static Uri? Address(string typed)
    {
        var text = typed.Trim();
        if (text.Length > 0 && !text.Contains("://")) text = "https://" + text;
        return Uri.TryCreate(text, UriKind.Absolute, out var uri) && uri is { Scheme: "https", UserInfo: "", Query: "", Fragment: "" } && uri.Host.Length > 0 ? uri : null;
    }

    /// n8n and others run at home as well, where there is no https. A question mark is fine here, as it is the person's own address.
    private static Uri? OwnAddress(string typed) => typed.Length <= 2000 && !typed.Any(c => c <= ' ') && Uri.TryCreate(typed, UriKind.Absolute, out var its) && its is { UserInfo: "", Fragment: "", Host.Length: > 0 }
        && (its.Scheme == Uri.UriSchemeHttps || its.Scheme == Uri.UriSchemeHttp && ApiService.IsNear(its)) ? its : null;

    /// Where it would go, from what is typed so far.
    public static string HostOf(MessageService service, string server, string secret) => service == MessageService.Web ? OwnAddress(secret.Trim())?.IdnHost ?? "" : HostOf(service, server);

    /// What was typed, or what is wrong with it and where. The words never repeat it, as it can be a secret.
    public static (MessageTarget? Its, MessagePart Part, string Problem) Read(MessageService service, string server, string chat, string secret)
    {
        (server, chat, secret) = (server.Trim(), chat.Trim(), secret.Trim());
        switch (service)
        {
            case MessageService.Telegram:
                if (secret.Length == 0) return (null, MessagePart.Secret, Phrase.Of("Type the token of your bot. BotFather in Telegram gives you one."));
                if (!BotToken().IsMatch(secret)) return (null, MessagePart.Secret, Phrase.Of("This is no token of a Telegram bot. It is a number, a colon and a long row of letters."));
                if (!ChatId().IsMatch(chat)) return (null, MessagePart.Chat, Phrase.Of("Type the number of the chat, or the name of a public channel with @ before it."));
                return (new(service, "", chat, secret), default, "");
            case MessageService.Discord or MessageService.Slack:
                var isDiscord = service == MessageService.Discord;
                if (secret.Length == 0) return (null, MessagePart.Secret, Phrase.Of("Paste the address of the webhook."));
                var at = Address(secret);
                var path = at is null || !at.IsDefaultPort ? null
                    : isDiscord && at.IdnHost is "discord.com" or "discordapp.com" or "ptb.discord.com" or "canary.discord.com" ? DiscordPath().Match(at.AbsolutePath)
                    : !isDiscord && at.IdnHost == "hooks.slack.com" ? SlackPath().Match(at.AbsolutePath) : null;
                if (path is not { Success: true }) return (null, MessagePart.Secret, Phrase.Of(isDiscord ? "This is no address of a Discord webhook. It begins with https://discord.com/api/webhooks/." : "This is no address of a Slack webhook. It begins with https://hooks.slack.com/services/."));
                return (new(service, "", "", $"https://{(isDiscord ? "discord.com/api" : "hooks.slack.com")}/{path.Groups[1].Value}"), default, "");
            case MessageService.Web:
                if (secret.Length == 0) return (null, MessagePart.Secret, Phrase.Of("Paste the address of the webhook."));
                if (OwnAddress(secret) is not { } own) return (null, MessagePart.Secret, Phrase.Of("This address can’t be used. It begins with https://, or http:// for one on this PC or in your own network, and has no name or password before its host."));
                return (new(service, own.GetLeftPart(UriPartial.Authority), "", own.AbsoluteUri), default, "");
            default:
                if (Address(server.Length == 0 ? UsualServer : server) is not { } its) return (null, MessagePart.Server, Phrase.Of("This is no address of an ntfy server. It begins with https:// and has no name or password in it."));
                if (secret.Length == 0) return (null, MessagePart.Secret, Phrase.Of("Type the topic that your phone follows in ntfy."));
                if (!Topic().IsMatch(secret)) return (null, MessagePart.Secret, Phrase.Of("A topic has at most 64 signs: letters from A to Z, digits, - and _."));
                return (new(service, its.GetLeftPart(UriPartial.Path).TrimEnd('/'), "", secret), default, "");
        }
    }
}

/// <summary>The secret of a message service, encrypted for this Windows account and only for this service and server.</summary>
public static class MessageSecret
{
    // Somebody who changes only the server in the file doesn't get the secret sent there.
    private static byte[] For(MessageService service, string server) => Encoding.UTF8.GetBytes(string.Join('\n', "OmniGraft message", service, server));

    public static string Hide(MessageTarget target) => Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(target.Secret), For(target.Service, target.Server), DataProtectionScope.CurrentUser));

    /// As it was saved, or null when nothing is or it can't be read on this PC.
    public static MessageTarget? Reveal(MessageService service, string server, string chat, string hidden)
    {
        if (hidden.Length == 0) return null;
        try { return MessageTarget.Read(service, server, chat, Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(hidden), For(service, server), DataProtectionScope.CurrentUser))).Its; }
        catch (Exception e) when (e is CryptographicException or FormatException) { return null; }
    }
}

/// <summary>Sends one message to a service. It goes to that address alone: no redirect is followed, and an error names neither the address nor the secret in it.</summary>
public static class MessageSender
{
    /// Every service takes that much, also when each sign is written as two.
    private const int Most = 900;

    private static readonly HttpClient Web = new(Internet.Handler(InternetUse.Messages, connect: TimeSpan.FromSeconds(10))) { Timeout = TimeSpan.FromSeconds(20), MaxResponseContentBufferSize = 1 << 16 };

    public static Task SendAsync(MessageTarget target, string title, string text, MessageEvent about, CancellationToken cancel) => SendAsync(target, title, text, Web, cancel, about);

    internal static async Task SendAsync(MessageTarget target, string title, string text, HttpClient http, CancellationToken cancel, MessageEvent about = MessageEvent.Limit)
    {
        using var request = RequestOf(target, title, text, about);
        HttpResponseMessage response;
        try { response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancel); }
        // Made anew, as the one of .NET can have the address in it.
        catch (HttpRequestException) { throw new GraftException(Phrase.Of($"{target.Host} can’t be reached.")); }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested) { throw new GraftException(Phrase.Of($"{target.Host} didn’t answer in time.")); }
        using (response)
            if (!response.IsSuccessStatusCode) throw new GraftException(ProblemOf(target, response.StatusCode));
    }

    private static string ProblemOf(MessageTarget target, HttpStatusCode code) => (int)code switch
    {
        429 => Phrase.Of($"{target.Host} takes no more messages for a while."),
        >= 300 and < 400 => Phrase.Of($"{target.Host} answered with another address. OmniGraft doesn’t follow it."),
        400 or 401 or 403 or 404 or 410 => target.Service switch
        {
            MessageService.Telegram => Phrase.Of($"Telegram refused it (code {(int)code}). Check the token and the chat, and write to your bot once, as it can’t begin a chat by itself."),
            MessageService.Ntfy => Phrase.Of($"{target.Host} refused it (code {(int)code}). The topic may need a sign-in there, which OmniGraft can’t give."),
            _ => Phrase.Of($"{target.Host} refused it (code {(int)code}). The webhook may have been deleted."),
        },
        _ => Phrase.Of($"{target.Host} answered with the code {(int)code}."),
    };

    internal static HttpRequestMessage RequestOf(MessageTarget target, string title, string text, MessageEvent about = MessageEvent.Limit)
    {
        (title, text) = (Cut(title, 200), Cut(text, Most));
        var (address, body) = target.Service switch
        {
            // To the root of the server, with the topic in the message, so that it stands in no address.
            MessageService.Ntfy => (target.Server + "/", new JsonObject { ["topic"] = target.Secret, ["title"] = title, ["message"] = text }),
            // Without a parse mode, so all of it is plain text.
            MessageService.Telegram => ($"https://api.telegram.org/bot{target.Secret}/sendMessage", new JsonObject { ["chat_id"] = target.Chat, ["text"] = $"{title}\n{text}" }),
            // It calls nobody, whatever the name of an account is.
            MessageService.Discord => (target.Secret, new JsonObject { ["content"] = $"**{Marked(title)}**\n{Marked(text)}", ["allowed_mentions"] = new JsonObject { ["parse"] = new JsonArray() } }),
            // Words that stay the same in every language, for whatever reads it.
            MessageService.Web => (target.Secret, new JsonObject { ["source"] = "OmniGraft", ["event"] = about switch { MessageEvent.Agent => "agent", MessageEvent.Test => "test", _ => "limit" }, ["title"] = title, ["text"] = text, ["time"] = DateTimeOffset.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", System.Globalization.CultureInfo.InvariantCulture) }),
            _ => (target.Secret, new JsonObject { ["text"] = Escaped($"{title}\n{text}"), ["mrkdwn"] = false }),
        };
        var request = new HttpRequestMessage(HttpMethod.Post, address) { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };
        request.Headers.Add("User-Agent", "OmniGraft");
        return request;
    }

    private static string Cut(string text, int most) => text.Length <= most ? text : text[..(char.IsHighSurrogate(text[most - 2]) ? most - 2 : most - 1)] + "…";
    /// So that Discord shows a sign instead of taking it for formatting or a link.
    private static string Marked(string text) => string.Concat(text.Select(c => @"\*_~`|<>[]()#".Contains(c) ? $@"\{c}" : $"{c}"));
    /// Slack's own way. A link or a call for everybody would need these signs.
    private static string Escaped(string text) => text.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");
}
