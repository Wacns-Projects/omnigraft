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

    [Fact]
    public void A_request_to_S3_is_signed_as_in_the_example_of_its_maker()
    {
        // From "Authenticating Requests: Using the Authorization Header" of Amazon, with the key it shows there.
        using var request = new HttpRequestMessage(HttpMethod.Get, "https://examplebucket.s3.amazonaws.com/?max-keys=2&prefix=J");
        S3.Sign(request, [], "us-east-1", "AKIAIOSFODNN7EXAMPLE", "wJalrXUtnFEMI/K7MDENG/bPxRfiCYEXAMPLEKEY", new(2013, 5, 24, 0, 0, 0, TimeSpan.Zero));
        Assert.EndsWith("Signature=34b48302e7b5fa45bde8084f4b7868a86f0a534bc59db6670ed5711ef69dc6f7", Assert.Single(request.Headers.GetValues("Authorization")));
        Assert.Equal("20130524T000000Z", Assert.Single(request.Headers.GetValues("x-amz-date")));
    }

    [Theory]
    [InlineData("https://s3.eu-central-1.amazonaws.com/box/my things (1)", "eu-central-1", "/box/my%20things%20%281%29/a.json", "/box?delimiter=%2F&list-type=2&prefix=my%20things%20%281%29%2Fpc-")]
    [InlineData("https://box.s3.us-west-2.amazonaws.com/sub", "us-west-2", "/sub/a.json", "/?delimiter=%2F&list-type=2&prefix=sub%2Fpc-")]
    [InlineData("https://s3-backup.s3.eu-central-1.amazonaws.com/sub", "eu-central-1", "/sub/a.json", "/?delimiter=%2F&list-type=2&prefix=sub%2Fpc-")]
    [InlineData("https://box.s3.cn-north-1.amazonaws.com.cn/sub", "cn-north-1", "/sub/a.json", "/?delimiter=%2F&list-type=2&prefix=sub%2Fpc-")]
    [InlineData("https://s3.dualstack.eu-west-1.amazonaws.com/box/sub", "eu-west-1", "/box/sub/a.json", "/box?delimiter=%2F&list-type=2&prefix=sub%2Fpc-")]
    [InlineData("https://s3.example.com:9000/box", "us-east-1", "/box/a.json", "/box?delimiter=%2F&list-type=2&prefix=pc-")]
    public void The_bucket_and_the_folder_are_found_in_the_address(string typed, string region, string file, string list)
    {
        var address = WebFolder.Look(typed, isS3: true).Its!;
        Assert.Equal((region, file, list), (S3.Region("", address), S3.File(address, "a.json").PathAndQuery, S3.List(address, "pc-").PathAndQuery));
        Assert.Equal(("auto", null), (S3.Region(" Auto ", address), S3.Region("a b", address)));
    }

    /// A bucket that checks each signature by making it again from what arrived.
    private sealed class Bucket : HttpMessageHandler
    {
        public Dictionary<string, string> Files { get; } = [];
        public List<string> Asked { get; } = [];
        public string? Refuses { get; set; }
        public int InOnePart { get; set; } = 1000;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            var body = request.Content is { } sent ? await sent.ReadAsByteArrayAsync(cancel) : [];
            Asked.Add($"{request.Method} {request.RequestUri!.PathAndQuery}");
            using var again = new HttpRequestMessage(request.Method, request.RequestUri);
            S3.Sign(again, body, "eu-north-1", "key", "a secret", Now);
            string Signed(HttpRequestMessage its) => its.Headers.GetValues("Authorization").Single();
            if (Refuses is not null || Signed(again) != Signed(request)) return new(HttpStatusCode.Forbidden) { Content = new StringContent($"<Error><Code>{Refuses ?? "SignatureDoesNotMatch"}</Code></Error>") };
            var path = Uri.UnescapeDataString(request.RequestUri.AbsolutePath);
            switch (request.Method.Method)
            {
                case "PUT": Files[path["/box/".Length..]] = Encoding.UTF8.GetString(body); return new(HttpStatusCode.OK);
                case "DELETE": Files.Remove(path["/box/".Length..]); return new(HttpStatusCode.NoContent);
                case "GET" when path == "/box":
                    var from = System.Web.HttpUtility.ParseQueryString(request.RequestUri.Query)["continuation-token"] is { } token ? int.Parse(token[5..]) : 0;
                    return new(HttpStatusCode.OK) { Content = new StringContent($"<ListBucketResult xmlns=\"http://s3.amazonaws.com/doc/2006-03-01/\">{(from + InOnePart < Files.Count ? $"<IsTruncated>true</IsTruncated><NextContinuationToken>at +/{from + InOnePart}</NextContinuationToken>" : "<IsTruncated>false</IsTruncated>")}{string.Concat(Files.Skip(from).Take(InOnePart).Select(f => $"<Contents><Key>{f.Key}</Key><ETag>{f.Value.Length}</ETag></Contents>"))}</ListBucketResult>") };
                default: return Files.TryGetValue(path["/box/".Length..], out var text) ? new(HttpStatusCode.OK) { Content = new StringContent(text) } : new(HttpStatusCode.NotFound);
            }
        }
    }

    private static readonly DateTimeOffset Now = new(2027, 1, 2, 3, 4, 5, TimeSpan.Zero);
    private sealed class Clock : TimeProvider { public override DateTimeOffset GetUtcNow() => Now; }

    [Fact]
    public async Task A_folder_in_S3_works_like_one_with_WebDAV()
    {
        var bucket = new Bucket { Files = { [$"my things/sub/{Mine}"] = "x", [Mine] = "x", ["my things/holiday.jpg"] = "x", [$"my things/{Other}"] = "{}" } };
        var its = new WebFolder(temp.Folder("own"), new(bucket), clock: new Clock());
        const string address = "https://s3.example.com/box/my things";
        Assert.Contains("doesn’t accept this key", (await Assert.ThrowsAsync<GraftException>(() => its.ConnectAsync(address, "key", "wrong", "eu-north-1"))).Message);
        Assert.Contains("both parts", (await Assert.ThrowsAsync<GraftException>(() => its.ConnectAsync(address, "", "a secret", "eu-north-1"))).Message);
        Assert.False(File.Exists(temp.At("own", WebFolder.FileName)));
        await its.ConnectAsync(address, "key", "a secret", "eu-north-1");
        Assert.DoesNotContain("a secret", File.ReadAllText(temp.At("own", WebFolder.FileName)));
        await its.PullAsync();
        Assert.Equal([Other], Directory.GetFiles(its.Mirror).Select(Path.GetFileName));
        bucket.Asked.Clear();
        await its.PullAsync();
        // Nothing is ever made there but our own file: no bucket and no folder.
        Assert.Equal(["GET /box?delimiter=%2F&list-type=2&prefix=my%20things%2Fpc-"], bucket.Asked);
        // A file that comes in a later part of the list isn't taken for a deleted one.
        bucket.InOnePart = 1;
        await its.PullAsync();
        Assert.Equal([Other], Directory.GetFiles(its.Mirror).Select(Path.GetFileName));
        File.WriteAllText(Path.Combine(its.Mirror, Mine), "{\"a\":1}");
        await its.PushAsync(Mine);
        Assert.Equal("{\"a\":1}", bucket.Files[$"my things/{Mine}"]);
        await its.RemoveAsync(Mine);
        Assert.Equal(4, bucket.Files.Count);
        foreach (var (code, says) in new[] { ("NoSuchBucket", "no bucket"), ("RequestTimeTooSkewed", "clock"), ("AuthorizationHeaderMalformed", "another region"), ("AccessDenied", "doesn’t allow") })
        {
            bucket.Refuses = code;
            Assert.Contains(says, (await Assert.ThrowsAsync<GraftException>(() => its.PullAsync())).Message);
        }
        Assert.Contains("bucket is missing", WebFolder.Look("https://s3.example.com", isS3: true).Problem);
    }

    [Fact]
    public async Task What_was_set_up_before_S3_goes_on()
    {
        var service = new Service { Files = { [Other] = "{}" } };
        await new WebFolder(temp.Folder("own"), new(service)).ConnectAsync(Address, "me", "app password");
        // Exactly the three that were always there.
        Assert.Equal(["Address", "User", "Password"], System.Text.Json.JsonDocument.Parse(File.ReadAllText(temp.At("own", WebFolder.FileName))).RootElement.EnumerateObject().Select(p => p.Name));
        var password = System.Security.Cryptography.ProtectedData.Protect(Encoding.UTF8.GetBytes("app password"), Encoding.UTF8.GetBytes($"OmniGraft storage\n{Address}/\nme"), System.Security.Cryptography.DataProtectionScope.CurrentUser);
        temp.File($$"""{"Address":"{{Address}}/","User":"me","Password":"{{Convert.ToBase64String(password)}}"}""", "own", WebFolder.FileName);
        var its = new WebFolder(temp.At("own"), new(service));
        await its.PullAsync();
        Assert.Single(Directory.GetFiles(its.Mirror));
    }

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
