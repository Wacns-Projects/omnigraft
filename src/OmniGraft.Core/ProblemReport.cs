using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace OmniGraft.Core;

public enum WebBrowser { None, Edge, Chrome }

/// <summary>A program that is there or not. Its version is null when that can't be read as plain numbers.</summary>
public readonly record struct FoundProgram(bool IsThere, Version? Version);

/// <summary>One app, and how many accounts of it OmniGraft shows. Null when the list couldn't be read. Failed counts those whose last usage check brought nothing.</summary>
public sealed record AppState(Provider App, FoundProgram Desktop, FoundProgram Command, Version? Waiting, int? Accounts, int Failed);

/// <summary>What a person can share about a problem. It is made only of numbers, versions and choices from fixed lists. Nothing here may be a text, as a text could
/// carry a name, an email, a path or a sign-in. A test looks after that.</summary>
public sealed partial record ProblemReport(Version? OmniGraft, bool FromSetup, Version Windows, Architecture Processor, IReadOnlyList<AppState> Apps, bool AccountsAreFine, WebBrowser Browser, bool StartsWithWindows, bool StartIsBlocked)
{
    /// Windows and browsers take about 2,080 characters, and GitHub answers with an error to one that is too long for it.
    public const int LongestAddress = 2000;

    /// <param name="accounts">How many accounts of an app are shown, and for how many the last check failed. Null when that isn't known, which is not the same as none.</param>
    /// <param name="windows">Only its first three numbers are used, as Windows hands out 0 for the fourth, which is wrong.</param>
    public static ProblemReport Of(Checkup found, string? omniGraft, bool fromSetup, Version windows, Architecture processor, Func<Provider, (int? Accounts, int Failed)> accounts, bool startsWithWindows, bool startIsBlocked) =>
        new(Plain(omniGraft), fromSetup, new(windows.Major, windows.Minor, Math.Max(0, windows.Build)), processor, found.Apps.Select(a => new AppState(a.App, Found(a.Desktop, a.DesktopVersion), Found(a.Command, a.CommandVersion), a.Waiting, accounts(a.App).Accounts, accounts(a.App).Failed)).ToList(),
            found.AccountsProblem is null, found.Browser?.Key switch { "edge" => WebBrowser.Edge, "chrome" => WebBrowser.Chrome, _ => WebBrowser.None }, startsWithWindows, startIsBlocked);

    private static FoundProgram Found(string? exe, string? version) => new(exe is not null, Plain(version));

    /// Only its numbers. The maker of a program can write anything into its version.
    internal static Version? Plain(string? version) => version is not null && Numbers().Match(version) is { Success: true } its && Version.TryParse(its.Value, out var plain) ? plain : null;

    public string Text
    {
        get
        {
            var lines = new List<string>
            {
                $"OmniGraft {Say(OmniGraft)}, {(FromSetup ? "installed with the setup" : "not installed with the setup")}",
                $"Windows {(Windows.Build >= 22000 ? "11" : "10")}, {Windows}, {Processor.ToString().ToLowerInvariant()}",
            };
            foreach (var app in Apps)
            {
                lines.AddRange(["", Providers.Label(app.App), .. AppParts.HasDesktop(app.App) ? [$"  App: {Say(app.Desktop)}{(app.Waiting is { } waits ? $", {waits} downloaded" : "")}"] : Array.Empty<string>(), $"  Command: {Say(app.Command)}"]);
                lines.Add($"  Accounts: {(app.Accounts is { } all ? Say(all) : "not known")}{(app.Failed > 0 ? $", last usage check failed for {Say(app.Failed)}" : "")}");
            }
            lines.AddRange(["", $"List of accounts: {(AccountsAreFine ? "fine" : "can't be read")}",
                $"Browser for accounts on the web: {Browser switch { WebBrowser.Edge => "Microsoft Edge", WebBrowser.Chrome => "Google Chrome", _ => "not found" }}",
                $"Starts with Windows: {(!StartsWithWindows ? "no" : StartIsBlocked ? "yes, but Windows blocks it" : "yes")}"]);
            return string.Join("\n", lines);
        }
    }

    /// In English, as all that is shared.
    public string WithLog(IReadOnlyList<string> lines) => $"{Text}\n\nLast lines of the log:\n{string.Join("\n", lines)}";

    private static string Say(int number) => number.ToString(CultureInfo.InvariantCulture);
    private static string Say(Version? version) => version?.ToString() ?? "version not known";
    private static string Say(FoundProgram found) => !found.IsThere ? "not found" : Say(found.Version);

    /// The page for a new issue, with the fields of .github/ISSUE_TEMPLATE/bug.yml that are known filled in. The rest is asked there.
    /// <param name="project">The address of the project on GitHub.</param>
    public string IssueAddress(string project, int longest = LongestAddress) => IssueAddress(project, Text, longest).Address;

    /// With the text as the person saw it, which can have lines of the log at its end. IsWhole is false when that didn't fit.
    public (string Address, bool IsWhole) IssueAddress(string project, string text, int longest = LongestAddress)
    {
        string With(string report) => $"{project}/issues/new?template=bug.yml&version={Say(OmniGraft).Replace(" ", "%20")}&windows={Windows}&doctor={Uri.EscapeDataString(report)}";
        return With(text) is var whole && whole.Length <= longest ? (whole, true) : (With("Copy the report in OmniGraft and paste it here."), false);
    }

    [GeneratedRegex(@"^[0-9]{1,9}(\.[0-9]{1,9}){1,3}(?![0-9.])")] private static partial Regex Numbers();
}
