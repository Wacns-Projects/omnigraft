using System.Net;
using System.Text;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

public sealed class WebFolderTests : IDisposable
{
    private readonly ScratchFolder temp = new();
    public void Dispose() => temp.Dispose();
    private const string Address = "https://cloud.example.com/dav/me/OmniGraft", Mine = "pc-00000000000000000000000000000001.json", Other = "pc-00000000000000000000000000000002.json";

    /// A service with one folder.
    private sealed class Service : HttpMessageHandler
    {
        public Dictionary<string, string> Files { get; } = [];
        public List<string> Asked { get; } = [];
        public bool HasFolder { get; set; } = true;
        public string Accepts { get; set; } = "me:app password";

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            var name = request.RequestUri!.AbsolutePath["/dav/me/OmniGraft/".Length..];
            Asked.Add($"{request.Method} {name}".Trim());
            if (request.Headers.Authorization?.Parameter != Convert.ToBase64String(Encoding.UTF8.GetBytes(Accepts))) return new(HttpStatusCode.Unauthorized);
            switch (request.Method.Method)
            {
                case "MKCOL": HasFolder = true; return new(HttpStatusCode.Created);
                case "PROPFIND" when !HasFolder: return new(HttpStatusCode.NotFound);
                case "PROPFIND":
                    var files = Files.Select(f => $"<d:response><d:href>/dav/me/OmniGraft/{f.Key}</d:href><d:propstat><d:prop><d:getetag>\"{f.Value.Length}\"</d:getetag></d:prop></d:propstat></d:response>");
                    return new(HttpStatusCode.MultiStatus) { Content = new StringContent($"<d:multistatus xmlns:d=\"DAV:\"><d:response><d:href>/dav/me/OmniGraft/</d:href></d:response>{string.Concat(files)}</d:multistatus>") };
                case "PUT": Files[name] = await request.Content!.ReadAsStringAsync(cancel); return new(HttpStatusCode.Created);
                case "DELETE": return new(Files.Remove(name) ? HttpStatusCode.NoContent : HttpStatusCode.NotFound);
                default: return Files.TryGetValue(name, out var text) ? new(HttpStatusCode.OK) { Content = new StringContent(text) } : new(HttpStatusCode.NotFound);
            }
        }
    }

    [Fact]
    public async Task Only_our_files_are_brought_and_sent_and_one_that_did_not_change_is_not_fetched_again()
    {
        var service = new Service { HasFolder = false };
        var its = new WebFolder(temp.Folder("own"), new(service));
        await its.ConnectAsync(Address, "me", "app password");
        Assert.True(service.HasFolder);
        Assert.Equal("cloud.example.com", its.Host);
        Assert.DoesNotContain("app password", File.ReadAllText(temp.At("own", WebFolder.FileName)));
        service.Files[Other] = "{}";
        service.Files["holiday.jpg"] = "x";
        service.Files["..%2Fsettings.json"] = "x";
        await its.PullAsync();
        Assert.Equal([Other], Directory.GetFiles(its.Mirror).Select(Path.GetFileName));
        service.Asked.Clear();
        await its.PullAsync();
        Assert.Equal(["PROPFIND"], service.Asked);
        File.WriteAllText(Path.Combine(its.Mirror, Mine), "{\"a\":1}");
        await its.PushAsync(Mine);
        Assert.Equal("{\"a\":1}", service.Files[Mine]);
        // Gone there, gone here.
        service.Files.Remove(Other);
        await its.PullAsync();
        Assert.Equal([Mine], Directory.GetFiles(its.Mirror).Select(Path.GetFileName));
        await its.RemoveAsync(Mine);
        Assert.DoesNotContain(Mine, service.Files.Keys);
        Assert.Contains("holiday.jpg", service.Files.Keys);
    }

    [Fact]
    public async Task Nothing_is_saved_until_the_service_accepts_it()
    {
        var its = new WebFolder(temp.Folder("own"), new(new Service()));
        Assert.Contains("doesn’t accept", (await Assert.ThrowsAsync<GraftException>(() => its.ConnectAsync(Address, "me", "wrong"))).Message);
        Assert.False(File.Exists(temp.At("own", WebFolder.FileName)));
        // What is typed in a window changes nothing until the person agrees.
        var (used, typed) = (new WebFolder(temp.Folder("own"), new(new Service())), new WebFolder(temp.Folder("own"), new(new Service { Files = { [Other] = "{}" } }), isNew: true));
        await typed.ConnectAsync(Address, "me", "app password");
        await typed.PullAsync();
        Assert.Null(used.Host);
        Assert.Single(Directory.GetFiles(typed.Mirror));
        used.TakeOver(typed);
        Assert.Equal(("cloud.example.com", null), (used.Host, typed.Host));
        Assert.False(Directory.Exists(typed.Mirror));
        used.Forget();
        Assert.Contains("missing", (await Assert.ThrowsAsync<GraftException>(() => its.PullAsync())).Message);
    }

    [Theory]
    [InlineData("http://cloud.example.com/dav", "https")]
    [InlineData("https://me:secret@cloud.example.com/dav", "out of the address")]
    [InlineData("https://cloud.example.com/dav?x=1", "Leave out")]
    [InlineData("", "no address")]
    public void An_address_that_would_give_the_password_away_is_refused(string address, string why) => Assert.Contains(why, WebFolder.Look(address).Problem);

    private sealed class Answers(string trace) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            { Content = request.RequestUri!.AbsolutePath == "/__down" ? new ByteArrayContent(new byte[PublicAddress.Bytes]) : new StringContent(trace) });
    }

    [Fact]
    public async Task The_public_address_comes_with_its_country_and_the_speed()
    {
        var its = await PublicAddress.AskAsync(default, new(new Answers("fl=1\nip=203.0.113.7\nloc=DE\n")));
        Assert.Equal(("203.0.113.7", "Germany"), (its.Address, its.Country));
        Assert.True(its.Speed > 0);
        Assert.Equal("", (await PublicAddress.AskAsync(default, new(new Answers("ip=2001:db8::1\nloc=XX")))).Country);
        await Assert.ThrowsAsync<GraftException>(() => PublicAddress.AskAsync(default, new(new Answers("<html>"))));
    }
}
