using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace OmniGraft.Core;

/// <summary>A version of Claude that can be downloaded, and where it is.</summary>
public sealed record ClaudeOffer(Version Version, Uri Address);

/// <summary>Installs a newer Claude for Windows when the person asks for it. The package comes from Anthropic's own link for administrators,
/// https://claude.com/docs/desktop/deploy-windows. Windows checks its signature, and here it is checked that it is the same app as the one installed.</summary>
public static partial class ClaudeInstall
{
    private const string Site = "claude.ai", Store = "downloads.claude.ai";
    private const long Most = 2_000_000_000;
    private static readonly TimeSpan Silence = TimeSpan.FromSeconds(30);

    [GeneratedRegex(@"^/releases/win32/(?:x64|arm64)/(\d{1,5}\.\d{1,6}\.\d{1,6}(?:\.\d{1,6})?)/[^/]+\.msix$")] private static partial Regex Release();

    internal static string Link(Architecture pc) => $"https://{Site}/api/desktop/win32/{(pc == Architecture.Arm64 ? "arm64" : "x64")}/msix/latest/redirect";

    private static HttpClient Client(HttpMessageHandler? web) =>
        new(web ?? Internet.Handler(InternetUse.Claude), disposeHandler: web is null) { Timeout = Timeout.InfiniteTimeSpan, DefaultRequestHeaders = { { "User-Agent", "OmniGraft" } } };

    /// Asks which version is the newest. Nothing is downloaded, as the link leads on to an address with the version in it.
    public static async Task<ClaudeOffer> NewestAsync(CancellationToken cancel, HttpMessageHandler? web = null)
    {
        using var quiet = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        quiet.CancelAfter(Silence);
        try
        {
            using var client = Client(web);
            using var answer = await client.GetAsync(Link(RuntimeInformation.OSArchitecture), HttpCompletionOption.ResponseHeadersRead, quiet.Token);
            if ((int)answer.StatusCode is < 300 or >= 400) throw Answered(Site, answer.StatusCode);
            return Offer(answer.Headers.Location) ?? throw new GraftException(Phrase.Of("Anthropic’s link for the newest Claude leads somewhere that OmniGraft doesn’t know, so nothing was downloaded."));
        }
        catch (Exception e) when (IsLost(e, cancel)) { throw Lost(); }
    }

    internal static ClaudeOffer? Offer(Uri? address) => address is { IsAbsoluteUri: true, Scheme: "https", Host: Store, IsDefaultPort: true, UserInfo: "" }
        && Release().Match(address.AbsolutePath) is { Success: true } its && Version.TryParse(its.Groups[1].Value, out var version)
            ? new(new(version.Major, version.Minor, Math.Max(version.Build, 0), Math.Max(version.Revision, 0)), address) : null;

    /// Into a new folder of its own, which the caller deletes.
    public static async Task DownloadAsync(ClaudeOffer offer, string file, IProgress<int> progress, CancellationToken cancel, HttpMessageHandler? web = null, Func<string, long, bool>? hasRoom = null)
    {
        using var quiet = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        quiet.CancelAfter(Silence);
        try
        {
            using var client = Client(web);
            using var answer = await client.GetAsync(offer.Address, HttpCompletionOption.ResponseHeadersRead, quiet.Token);
            if (!answer.IsSuccessStatusCode) throw Answered(Store, answer.StatusCode);
            if (answer.Content.Headers.ContentLength is not (> 0 and < Most) || answer.Content.Headers.ContentLength is not { } bytes) throw Wrong();
            // Windows unpacks it to more than twice its size.
            if (!(hasRoom ?? Files.HasRoom)(file, bytes * 4)) throw new GraftException($"{Phrase.Of("There isn’t enough room on the disk.")} {Phrase.Of($"{bytes * 4 / 1e6:0} MB have to be free.")}");
            await using var from = await answer.Content.ReadAsStreamAsync(quiet.Token);
            await using var to = new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            var buffer = new byte[1 << 17];
            long done = 0;
            for (int read; (read = await from.ReadAsync(buffer, quiet.Token)) > 0;)
            {
                quiet.CancelAfter(Silence);
                if ((done += read) > bytes) throw Wrong();
                await to.WriteAsync(buffer.AsMemory(0, read), cancel);
                progress.Report((int)(done * 100 / bytes));
            }
            if (done < bytes) throw Lost();
        }
        catch (Exception e) when (IsLost(e, cancel)) { throw Lost(); }
    }

    /// Throws when it isn't the same app from the same maker in the version that was offered.
    public static void Check(string file, string installed, Version version)
    {
        XElement? its = null;
        try
        {
            using var zip = ZipFile.OpenRead(file);
            using var manifest = zip.GetEntry("AppxManifest.xml")?.Open();
            if (manifest is not null) its = XDocument.Load(manifest).Root?.Elements().FirstOrDefault(e => e.Name.LocalName == "Identity");
        }
        catch (Exception e) when (e is InvalidDataException or System.Xml.XmlException) { }
        string Of(string name) => its?.Attribute(name)?.Value ?? "";
        // Name_version_processor_resource_publisher.
        if (installed.Split('_') is not [var app, _, _, _, var maker] || !Of("Name").Equals(app, StringComparison.OrdinalIgnoreCase)
            || !IdOf(Of("Publisher")).Equals(maker, StringComparison.OrdinalIgnoreCase) || !Version.TryParse(Of("Version"), out var said) || said != version) throw Wrong();
    }

    /// Windows' short form of a publisher's name: 64 bits of its hash in 13 letters.
    internal static string IdOf(string publisher)
    {
        const string letters = "0123456789abcdefghjkmnpqrstvwxyz";
        var bits = string.Concat(SHA256.HashData(Encoding.Unicode.GetBytes(publisher)).Take(8).Select(b => $"{b:b8}")) + "0";
        return string.Concat(bits.Chunk(5).Select(c => letters[Convert.ToInt32(new(c), 2)]));
    }

    /// The package that is installed, or null for the .exe version.
    public static string? Package() => Apps.FindDesktop(Provider.Claude) is { } app ? Apps.PackageOf(app.Exe) : null;

    /// Every Claude has to be closed. Throws what Windows said when it isn’t installed. Without mayAsk, Windows shows no question for an administrator.
    public static async Task InstallAsync(string file, bool mayAsk = true)
    {
        var (code, said) = await RunAsync($"Add-AppxPackage -Path {Commands.Quoted(file)} -ErrorAction Stop");
        // Claude has a service for Cowork, which some PCs let only an administrator install. Another person's account wouldn't get the app.
        if (mayAsk && code != 0 && said.Contains("0x80073D28", StringComparison.OrdinalIgnoreCase) && IsAdministrator() && ClaudePolicy.OfThisPerson() is { } windows)
        {
            code = await windows.RunAsAdministratorAsync($"$env:PSModulePath=$null; try {{ Add-AppxPackage -Path {Commands.Quoted(file)} -ErrorAction Stop }} catch {{ exit 1 }}")
                ?? throw new GraftException(Phrase.Of("Nothing was installed, as Windows didn’t get its yes."));
        }
        if (code != 0) throw new GraftException(Said(said));
    }

    internal static string Said(string said) => Code().Match(said) is { Success: true } its ? its.Value.ToUpperInvariant() switch
    {
        "0X80073D02" => Phrase.Of("Windows didn’t install it, as a Claude is still open. Close every Claude, also those of other tools, then try again."),
        "0X80073D28" => Phrase.Of("Windows lets only an administrator install this version. Ask the administrator of this PC."),
        "0X80073D06" => Phrase.Of("A newer version is installed already."),
        var other => Phrase.Of($"Windows didn’t install it. Its error is {"0x" + other[2..]}."),
    } : Phrase.Of("Windows didn’t install it, and didn’t say why.");

    [GeneratedRegex("0x[0-9a-f]{8}", RegexOptions.IgnoreCase)] private static partial Regex Code();

    private static async Task<(int Code, string Said)> RunAsync(string script)
    {
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"))
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true, WorkingDirectory = Environment.SystemDirectory,
            ArgumentList = { "-NoProfile", "-NonInteractive", "-Command", $"$ProgressPreference='SilentlyContinue'; try {{ {script} }} catch {{ [Console]::Error.WriteLine($_.Exception.Message); exit 1 }}" },
        };
        // That of a newer PowerShell has modules that this one can't load.
        start.Environment.Remove("PSModulePath");
        using var process = Process.Start(start) ?? throw new GraftException(Phrase.Of("Windows didn’t install it, and didn’t say why."));
        var (error, output) = (process.StandardError.ReadToEndAsync(), process.StandardOutput.ReadToEndAsync());
        await process.WaitForExitAsync();
        return (process.ExitCode, await error + await output);
    }

    /// Also one whose rights Windows holds back until it is asked.
    private static bool IsAdministrator()
    {
        using var person = WindowsIdentity.GetCurrent();
        return person.Claims.Any(c => c.Value == "S-1-5-32-544");
    }

    private static bool IsLost(Exception e, CancellationToken cancel) => !cancel.IsCancellationRequested
        && e is OperationCanceledException or HttpRequestException or HttpIOException or IOException { InnerException: System.Net.Sockets.SocketException };
    private static GraftException Answered(string host, HttpStatusCode code) => new(Phrase.Of($"{host} answered with error {(int)code}. Try again later."));
    private static GraftException Lost() => new(Phrase.Of("The download stopped. Check your connection, then try again."));
    private static GraftException Wrong() => new(Phrase.Of("This wasn’t the file that OmniGraft expects, so it was deleted. Try again later."));
}
