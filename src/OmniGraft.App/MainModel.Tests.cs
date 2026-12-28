using System.Reflection;
using OmniGraft.Core;

namespace OmniGraft.App;

/// Test versions, which come before a version is out for everybody.
internal sealed partial class MainModel
{
    /// GitHub answers only so many of these questions in an hour, for all programs on this connection.
    private static readonly TimeSpan TestsEvery = TimeSpan.FromHours(1);

    /// Whether this copy is one, as it was built.
    public static bool IsTestVersion { get; } = typeof(MainModel).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().Any(a => a is { Key: "TestVersion", Value: "true" });
    public static string VersionText => IsTestVersion ? Phrase.Of($"{VersionNumber} (test version)") : VersionNumber;

    public bool GetsTestVersions
    {
        get => Settings.TestVersions;
        set
        {
            if (value == Settings.TestVersions) return;
            Settings.TestVersions = value;
            // Whatever was found came with the other choice. The next look finds what fits this one.
            (lastLooked, lastChecked, Settings.UpdatesChecked) = (null, null, null);
            if (!value) LeaveTests();
            Changed();
            Changed(nameof(TestVersionsNote));
            SaveSettings();
            _ = CheckForUpdateAsync();
        }
    }

    /// Nothing that is out only for tests stays on offer. The version that runs stays until a higher one is out for everybody.
    private void LeaveTests()
    {
        (Settings.FoundVersion, paused) = ("", null);
        // One that the person chose to install, and that only waits for other work to end, is still installed.
        if (newVersion is not { } version || updating && !IsDownloading) return;
        // First, as a download that ends looks whether it is still wanted.
        (newVersion, readyVersion) = (null, null);
        CancelDownload();
        Forget(version);
        _ = Task.Run(backend.DropUpdate);
        UpdateOffer = "";
        // It says that the download waits, or was cancelled.
        if (updateMessage.Contains(version, StringComparison.Ordinal)) SayUpdate("");
        UpdateStateChanged();
    }

    /// What is out, and whether it was downloaded already. Once more when the person chose otherwise meanwhile, as the answer wouldn't fit.
    private async Task<(string? Version, bool IsHere)> AskForUpdateAsync()
    {
        while (true)
        {
            var withTests = Settings.TestVersions;
            // It can have been published again with other contents.
            var found = await Task.Run(async () => (await backend.FindUpdate(withTests), backend.HasUpdate()));
            if (withTests == Settings.TestVersions) return found;
        }
    }

    public string TestVersionsNote => TestNoteOf(Settings.TestVersions, IsTestVersion);
    internal static string TestNoteOf(bool wanted, bool isOne) => (wanted, isOne) switch
    {
        (false, false) => Phrase.Of("Versions that aren’t out for everybody yet. They can have faults that nobody has found."),
        (true, false) => Phrase.Of("You get the next one as soon as OmniGraft finds it. If you turn this off, you keep the version you have until a newer one is out for everybody."),
        (true, true) => Phrase.Of($"You have test version {VersionNumber}. If you turn this off, you keep it until a newer version is out for everybody."),
        (false, true) => Phrase.Of($"You still have test version {VersionNumber}, and keep it until a newer version is out for everybody. OmniGraft never goes back to an older one, which could damage your settings."),
    };
}
