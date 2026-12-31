using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace OmniGraft.Core;

/// <summary>A folder at a storage service of the person's own that speaks WebDAV, such as Nextcloud, for the settings that several PCs share. A folder in ours holds the same files, and only files with
/// the names of ours are ever read, written or deleted there.</summary>
/// <param name="isNew">One that was typed just now. It is only known until OmniGraft ends, and has a folder of its own, so that the one in use stays as it is.</param>
public sealed partial class WebFolder(string root, HttpClient? web = null, bool isNew = false)
{
    public const string FileName = "web-folder.json", MirrorName = "OmniGraft settings", PendingName = "OmniGraft settings to look at";
    private const int Longest = 1 << 19, Most = 50;
    private static readonly HttpClient Web = new(Internet.Handler(InternetUse.Storage, connect: TimeSpan.FromSeconds(10))) { Timeout = TimeSpan.FromSeconds(30), MaxResponseContentBufferSize = 1 << 20 };
    private static readonly HttpMethod List = new("PROPFIND"), Make = new("MKCOL");
    [GeneratedRegex(@"^pc-[0-9a-f]{32}\.json\z")] private static partial Regex Ours();

    private sealed record Saved(string Address, string User, string Password);
    private readonly HttpClient client = web ?? Web;
    /// What each file had for a mark when it was fetched last, so that one that didn't change isn't fetched every minute.
    private readonly Dictionary<string, string> marks = [];
    private string Place => Path.Combine(root, FileName);
    private Saved? typed;
    public string Mirror => Path.Combine(root, isNew ? PendingName : MirrorName);

    /// Only the name of the server, as the rest of the address often has the name of the person.
    public string? Host => Read() is { } its && Uri.TryCreate(its.Address, UriKind.Absolute, out var uri) ? uri.Host : null;

    /// The address with everything it needs, or what is wrong with it.
    public static (Uri? Its, string? Problem) Look(string typed)
    {
        var text = typed.Trim();
        if (!text.Contains("://")) text = "https://" + text;
        if (!Uri.TryCreate(text.TrimEnd('/') + "/", UriKind.Absolute, out var uri) || uri.Host.Length == 0) return (null, Phrase.Of("This is no address of a folder. It looks like https://cloud.example.com/remote.php/dav/files/me/OmniGraft."));
        if (uri.UserInfo.Length > 0) return (null, Phrase.Of("Leave the name and the password out of the address. They have boxes of their own."));
        if (uri.Query.Length + uri.Fragment.Length > 0) return (null, Phrase.Of("Leave out what follows the ? or # in the address."));
        // The password would go there for everybody on the way to read.
        return uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback ? (uri, null) : (null, Phrase.Of("Only an address with https can be used, as your password goes there."));
    }

    /// Asks the service first, and makes the folder there when only that one is missing.
    public async Task ConnectAsync(string address, string user, string password, CancellationToken cancel = default)
    {
        var (uri, problem) = Look(address);
        if (uri is null) throw new GraftException(problem!);
        var its = new Saved(uri.AbsoluteUri, user, "");
        if (await NamesAsync(its, password, cancel).ConfigureAwait(false) is null)
        {
            using var made = await SendAsync(its, password, Make, "", null, cancel).ConfigureAwait(false);
            Require(made);
        }
        Use(its with { Password = Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(password), For(its), DataProtectionScope.CurrentUser)) });
    }

    /// The one that was typed is the one in use from now on.
    public void TakeOver(WebFolder other)
    {
        Use(other.Read() ?? throw new GraftException(Phrase.Of("The address of your storage service is missing. Set it up again.")));
        other.Forget();
    }

    private void Use(Saved its)
    {
        var was = Read();
        Directory.CreateDirectory(Mirror);
        if (was?.Address != its.Address) foreach (var file in Files()) File.Delete(file);
        marks.Clear();
        if (isNew) typed = its; else Core.Files.WriteAtomic(Place, JsonSerializer.Serialize(its));
    }

    /// Brings what is there now into our folder.
    public async Task PullAsync(CancellationToken cancel = default)
    {
        var (its, password) = Known();
        var there = await NamesAsync(its, password, cancel).ConfigureAwait(false) ?? throw new GraftException(Phrase.Of("The folder at your storage service is gone."));
        Directory.CreateDirectory(Mirror);
        foreach (var (name, mark) in there.Take(Most))
        {
            if (mark.Length > 0 && marks.GetValueOrDefault(name) == mark && File.Exists(Path.Combine(Mirror, name))) continue;
            using var answer = await SendAsync(its, password, HttpMethod.Get, name, null, cancel).ConfigureAwait(false);
            if (answer.StatusCode == HttpStatusCode.NotFound) continue;
            Require(answer);
            var text = await answer.Content.ReadAsByteArrayAsync(cancel).ConfigureAwait(false);
            if (text.Length > Longest) continue;
            Core.Files.WriteAtomic(Path.Combine(Mirror, name), Encoding.UTF8.GetString(text));
            marks[name] = mark;
        }
        foreach (var file in Files().Where(f => there.All(t => t.Name != Path.GetFileName(f)))) File.Delete(file);
    }

    public async Task PushAsync(string name, CancellationToken cancel = default)
    {
        var (its, password) = Known();
        using var content = new ByteArrayContent(await File.ReadAllBytesAsync(Path.Combine(Mirror, name), cancel).ConfigureAwait(false)) { Headers = { ContentType = new("application/json") } };
        marks.Remove(name);
        using var answer = await SendAsync(its, password, HttpMethod.Put, name, content, cancel).ConfigureAwait(false);
        Require(answer);
    }

    public async Task RemoveAsync(string name, CancellationToken cancel = default)
    {
        var (its, password) = Known();
        using var answer = await SendAsync(its, password, HttpMethod.Delete, name, null, cancel).ConfigureAwait(false);
        if (answer.StatusCode != HttpStatusCode.NotFound) Require(answer);
    }

    public void Forget()
    {
        if (!isNew) { File.Delete(Place); return; }
        typed = null;
        marks.Clear();
        foreach (var file in Files()) File.Delete(file);
        if (Directory.Exists(Mirror) && !Directory.EnumerateFileSystemEntries(Mirror).Any()) Directory.Delete(Mirror);
    }

    private IEnumerable<string> Files() => Directory.Exists(Mirror) ? Directory.GetFiles(Mirror).Where(f => Ours().IsMatch(Path.GetFileName(f))) : [];
    private static byte[] For(Saved its) => Encoding.UTF8.GetBytes(string.Join('\n', "OmniGraft storage", its.Address, its.User));

    private Saved? Read()
    {
        if (isNew) return typed;
        try { return Core.Files.ReadIfThere(Place) is { } text ? JsonSerializer.Deserialize<Saved>(text) : null; }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { return null; }
    }

    private (Saved Its, string Password) Known()
    {
        if (Read() is not { } its) throw new GraftException(Phrase.Of("The address of your storage service is missing. Set it up again."));
        try { return (its, Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(its.Password), For(its), DataProtectionScope.CurrentUser))); }
        catch (Exception e) when (e is CryptographicException or FormatException) { throw new GraftException(Phrase.Of("The password of your storage service can’t be read on this PC. Set it up again.")); }
    }

    /// The names of our files there with their marks, or null when there is no such folder.
    private async Task<List<(string Name, string Mark)>?> NamesAsync(Saved its, string password, CancellationToken cancel)
    {
        using var answer = await SendAsync(its, password, List, "", null, cancel).ConfigureAwait(false);
        if (answer.StatusCode == HttpStatusCode.NotFound) return null;
        Require(answer);
        // Every WebDAV service answers with this one.
        if (answer.StatusCode != HttpStatusCode.MultiStatus) throw new GraftException(Phrase.Of("There is no WebDAV folder at this address. Look in the settings of your storage service for its WebDAV address."));
        try
        {
            using var stream = await answer.Content.ReadAsStreamAsync(cancel).ConfigureAwait(false);
            using var reader = XmlReader.Create(stream, new() { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            XNamespace dav = "DAV:";
            return XDocument.Load(reader).Descendants(dav + "response").Select(r => (Name: Uri.UnescapeDataString((r.Element(dav + "href")?.Value ?? "").TrimEnd('/').Split('/')[^1]),
                Mark: r.Descendants(dav + "getetag").FirstOrDefault()?.Value ?? "")).Where(f => Ours().IsMatch(f.Name)).ToList();
        }
        catch (Exception e) when (e is XmlException or UriFormatException) { throw new GraftException(Phrase.Of("The storage service gave an answer that OmniGraft can’t read.")); }
    }

    private async Task<HttpResponseMessage> SendAsync(Saved its, string password, HttpMethod method, string name, HttpContent? content, CancellationToken cancel)
    {
        using var request = new HttpRequestMessage(method, new Uri(new Uri(its.Address), name)) { Content = content };
        if (its.User.Length > 0) request.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{its.User}:{password}")));
        if (method == List) request.Headers.Add("Depth", "1");
        try { return await client.SendAsync(request, cancel).ConfigureAwait(false); }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException && !cancel.IsCancellationRequested) { throw new GraftException(Phrase.Of("Your storage service can’t be reached now.")); }
    }

    private static void Require(HttpResponseMessage answer)
    {
        if (answer.IsSuccessStatusCode) return;
        throw new GraftException(answer.StatusCode switch
        {
            HttpStatusCode.Unauthorized => Phrase.Of("Your storage service doesn’t accept this name and password. Many want an app password instead of the usual one."),
            HttpStatusCode.Forbidden => Phrase.Of("Your storage service doesn’t allow this in that folder."),
            HttpStatusCode.Conflict => Phrase.Of("The folder above this one isn’t there. Make it at your storage service first."),
            HttpStatusCode.InsufficientStorage => Phrase.Of("Your storage service has no room left."),
            HttpStatusCode.MethodNotAllowed or HttpStatusCode.NotFound or HttpStatusCode.NotImplemented => Phrase.Of("There is no WebDAV folder at this address. Look in the settings of your storage service for its WebDAV address."),
            var code => Phrase.Of($"Your storage service answered with error {(int)code}."),
        });
    }
}
