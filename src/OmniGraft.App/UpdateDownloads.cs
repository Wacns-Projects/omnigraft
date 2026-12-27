using System.Net.Http;
using OmniGraft.Core;
using Velopack.Sources;

namespace OmniGraft.App;

/// <summary>What Velopack asks GitHub, through the same way as everything else. Otherwise it does what Velopack does by itself.</summary>
internal sealed class UpdateDownloads : HttpClientFileDownloader
{
    protected override HttpClient CreateHttpClient(IDictionary<string, string>? headers, double timeout)
    {
        var client = new HttpClient(Internet.Handler(InternetUse.Updates, redirects: true)) { Timeout = TimeSpan.FromMinutes(timeout) };
        client.DefaultRequestHeaders.UserAgent.Add(UserAgent);
        foreach (var (name, value) in headers ?? new Dictionary<string, string>()) client.DefaultRequestHeaders.Add(name, value);
        return client;
    }
}
