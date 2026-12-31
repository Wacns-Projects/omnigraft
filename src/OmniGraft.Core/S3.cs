using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace OmniGraft.Core;

/// <summary>What storage that speaks S3 needs besides WebDAV: a signature of each request (AWS Signature Version 4) in place of the secret itself, and lists by the beginning of a name, as it has no folders.</summary>
internal static partial class S3
{
    public const string UsualRegion = "us-east-1";
    [GeneratedRegex(@"^[a-z0-9-]{1,40}\z")] private static partial Regex Regions();
    /// The servers of Amazon name their region, and some also the bucket: photos.s3.eu-central-1.amazonaws.com.
    [GeneratedRegex(@"^(?<bucket>.+\.)?s3(\.dualstack)?[.-](?<region>[a-z]{2}(-[a-z]+)+-\d)\.amazonaws\.com(\.cn)?\z", RegexOptions.IgnoreCase)] private static partial Regex Amazon();

    /// The region that was typed, or the one in the address, or the one that most other services take.
    public static string? Region(string typed, Uri address)
    {
        var region = typed.Trim().ToLowerInvariant();
        if (region.Length == 0) return Amazon().Match(address.IdnHost) is { Success: true } its ? its.Groups["region"].Value.ToLowerInvariant() : UsualRegion;
        return Regions().IsMatch(region) ? region : null;
    }

    [GeneratedRegex(@"^.+\.s3[.-](.+\.)?amazonaws\.com(\.cn)?\z", RegexOptions.IgnoreCase)] private static partial Regex WithBucket();
    private static bool NamesBucket(Uri address) => WithBucket().IsMatch(address.IdnHost);
    private static string[] Parts(Uri address) => [.. address.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries).Select(Uri.UnescapeDataString)];
    public static bool HasBucket(Uri address) => NamesBucket(address) || Parts(address).Length > 0;

    /// What the names of the files in the folder begin with, seen from the bucket.
    private static string Before(Uri address) => string.Concat(Parts(address).Skip(NamesBucket(address) ? 0 : 1).Select(p => p + "/"));

    public static Uri File(Uri address, string name) => At(address, Parts(address).Append(name));
    /// Asked for no more than ours, as a bucket can hold millions of files.
    /// Folders inside it are left out. The signature wants the questions in the order of their names.
    /// <param name="next">Where a list goes on that came in several parts.</param>
    public static Uri List(Uri address, string beginning, string? next = null) =>
        new($"{At(address, NamesBucket(address) ? [] : Parts(address).Take(1))}?{(next is null ? "" : $"continuation-token={Encode(next)}&")}delimiter=%2F&list-type=2&prefix={Encode(Before(address) + beginning)}");
    private static Uri At(Uri address, IEnumerable<string> parts) => new($"{address.GetLeftPart(UriPartial.Authority)}/{string.Join('/', parts.Select(Encode))}");

    /// As the signature wants it: everything but letters, digits and - _ . ~
    private static string Encode(string text)
    {
        var made = new StringBuilder();
        foreach (var each in Encoding.UTF8.GetBytes(text))
            if (char.IsAsciiLetterOrDigit((char)each) || (char)each is '-' or '_' or '.' or '~') made.Append((char)each); else made.Append('%').Append(each.ToString("X2", CultureInfo.InvariantCulture));
        return made.ToString();
    }

    /// Signs what File or List made. The secret stays here: only what was calculated with it goes along.
    public static void Sign(HttpRequestMessage request, byte[] body, string region, string key, string secret, DateTimeOffset now)
    {
        var (address, time, hash) = (request.RequestUri!, now.UtcDateTime.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture), Hex(SHA256.HashData(body)));
        const string signed = "host;x-amz-content-sha256;x-amz-date";
        var host = address.IsDefaultPort ? address.IdnHost : $"{address.IdnHost}:{address.Port}";
        // The path is taken apart and put together again, as the Uri may have changed how a character is written.
        var path = string.Join('/', address.AbsolutePath.Split('/').Select(p => Encode(Uri.UnescapeDataString(p))));
        var asked = string.Join('\n', request.Method.Method, path, address.Query.TrimStart('?'), $"host:{host}", $"x-amz-content-sha256:{hash}", $"x-amz-date:{time}", "", signed, hash);
        var scope = $"{time[..8]}/{region}/s3/aws4_request";
        var toSign = string.Join('\n', "AWS4-HMAC-SHA256", time, scope, Hex(SHA256.HashData(Encoding.UTF8.GetBytes(asked))));
        var with = Encoding.UTF8.GetBytes("AWS4" + secret);
        foreach (var part in scope.Split('/')) with = HMACSHA256.HashData(with, Encoding.UTF8.GetBytes(part));
        request.Headers.Host = host;
        request.Headers.Add("x-amz-content-sha256", hash);
        request.Headers.Add("x-amz-date", time);
        request.Headers.TryAddWithoutValidation("Authorization", $"AWS4-HMAC-SHA256 Credential={key}/{scope},SignedHeaders={signed},Signature={Hex(HMACSHA256.HashData(with, Encoding.UTF8.GetBytes(toSign)))}");
    }

    private static string Hex(byte[] bytes) => Convert.ToHexStringLower(bytes);

    /// The names in the folder with their marks, from an answer to List. Null when it is no such answer.
    public static List<(string Name, string Mark)>? Names(string answer, Uri address, out string? next)
    {
        next = null;
        if (Read(answer) is not { Name.LocalName: "ListBucketResult" } list) return null;
        var before = Before(address);
        // Not every service gives the names of the elements the same beginning.
        string Of(XElement file, string what) => file.Elements().FirstOrDefault(e => e.Name.LocalName == what)?.Value ?? "";
        if (Of(list, "IsTruncated") == "true" && Of(list, "NextContinuationToken") is { Length: > 0 } more) next = more;
        return [.. list.Elements().Where(e => e.Name.LocalName == "Contents").Select(f => (Name: Of(f, "Key"), Mark: Of(f, "ETag"))).Where(f => f.Name.StartsWith(before, StringComparison.Ordinal)).Select(f => (f.Name[before.Length..], f.Mark))];
    }

    private static XElement? Read(string answer)
    {
        try
        {
            using var reader = XmlReader.Create(new StringReader(answer), new() { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            return XDocument.Load(reader).Root;
        }
        catch (XmlException) { return null; }
    }

    /// Why it refused, by the code in its answer. The rest of the answer can hold the key, so it is never shown. Null when the number says it all.
    public static string? Refusal(HttpStatusCode code, string answer) => Read(answer)?.Elements().FirstOrDefault(e => e.Name.LocalName == "Code")?.Value switch
    {
        "InvalidAccessKeyId" or "SignatureDoesNotMatch" => Phrase.Of("Your storage service doesn’t accept this key. Look at the access key ID and the secret access key again."),
        "RequestTimeTooSkewed" => Phrase.Of("Your storage service says that the clock of this PC is wrong. Set it right, then try again."),
        "AuthorizationHeaderMalformed" or "PermanentRedirect" or "TemporaryRedirect" or "InvalidRegionName" => Phrase.Of("The bucket is in another region. Look at your storage service for its region."),
        "NoSuchBucket" => Phrase.Of("There is no bucket with this name. OmniGraft doesn’t make one, so make it at your storage service first."),
        _ => code switch
        {
            HttpStatusCode.Moved or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect => Phrase.Of("The bucket is in another region. Look at your storage service for its region."),
            HttpStatusCode.Unauthorized => Phrase.Of("Your storage service doesn’t accept this key. Look at the access key ID and the secret access key again."),
            HttpStatusCode.MethodNotAllowed or HttpStatusCode.NotFound or HttpStatusCode.NotImplemented => NotHere,
            _ => null,
        },
    };

    public static string NotHere => Phrase.Of("There is no S3 storage at this address. Look in the settings of your storage service for its S3 address, also called endpoint.");
}
