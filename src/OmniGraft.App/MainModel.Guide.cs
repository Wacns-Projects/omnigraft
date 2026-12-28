using OmniGraft.Core;

namespace OmniGraft.App;

internal enum GuideState { Done, Missing, Looking, Unknown }

/// <summary>One step of the setup guide, with what is known about it now. It names apps and never an account.</summary>
internal sealed record GuideStep(string Key, string Name, string Note, GuideState State, string Action = "")
{
    /// The app that the step is about.
    public Provider? App { get; init; }
    /// A second way, such as accounts of another tool.
    public string Other { get; init; } = "";
    /// What its button found, beside it.
    public string Answer { get; init; } = "";
    /// Good to know, but nobody has to do it.
    public bool IsOptional { get; init; }
    /// The first one that is missing. Its button stands out.
    public bool IsNext { get; init; }
    public string Sign => State switch { GuideState.Done => "\uE73E", GuideState.Missing when IsOptional => "\uE710", GuideState.Missing => "\uEA3A", GuideState.Looking => "\uE823", _ => "\uE9CE" };
    public string SignSpoken => State switch { GuideState.Done => Phrase.Of("Done", "a step"), GuideState.Missing when IsOptional => Phrase.Of("Optional", "a step"), GuideState.Missing => Phrase.Of("To do", "a step"),
        GuideState.Looking => Phrase.Of("Looking", "a step"), _ => Phrase.Of("Not known", "a step") };
    public bool IsDone => State == GuideState.Done;
}

/// <summary>The setup guide: which apps are there and signed in, and what is still missing. And the demo, which is opened from beside it.</summary>
internal sealed partial class MainModel
{
    public const string LookAgainKey = "apps", AddKey = "add";
    public static string Ready => Phrase.Of("You are ready.");
    /// Set by the window, for what leads to another page.
    public Action<Place>? GoToPage { get; set; }
    public Action? GoToGuide { get; set; }
    public Action? GoToHelp { get; set; }

    public bool ShowsGuide => Settings.ShowsGuide && ShowsList;
    /// The guide says the same in its last step.
    public bool ShowsWelcomeText => ShowsWelcome && !ShowsGuide;
    /// Not while a step of the guide offers the same.
    public string ImportCard => ShowsGuide && GuideSteps().Any(s => s.Other.Length > 0) ? "" : ImportOffer;

    public void SwitchGuide(bool on)
    {
        if (Settings.ShowsGuide == on) return;
        Settings.ShowsGuide = on;
        SaveSettings();
        Changed("");
    }

    /// Only whether somebody is signed in, and never who.
    public IReadOnlyList<GuideStep> GuideSteps()
    {
        var there = Groups.Where(g => g.Installed).ToList();
        var (names, away) = (SeveralWork.And([.. there.Select(g => g.Label)]), SeveralWork.And([.. Groups.Where(g => !g.Installed && AppParts.HasDesktop(g.Provider)).Select(g => g.Label)]));
        var steps = new List<GuideStep>
        {
            there.Count == 0
                ? new(LookAgainKey, Phrase.Of("Install an app"), Phrase.Of("OmniGraft found none. Install Claude, ChatGPT or Antigravity, or the command of Kimi or Grok, as usual, then choose Look again.")
                    + (Groups.Any(g => g.Provider == Provider.Kimi && g.HasOther) ? " " + Phrase.Of("The Kimi app for Windows was found, but OmniGraft can’t open it as an account yet.") : ""), GuideState.Missing, Phrase.Of("Look again")) { Answer = foundNone }
                : new(LookAgainKey, Phrase.Of("Find your apps"), Phrase.Count(there.Count, $"{names} is on this PC.", $"{names} are on this PC.") + (away.Length > 0 ? " " + Phrase.Of($"You can use OmniGraft without {away}.") : ""), GuideState.Done),
        };
        foreach (var group in there.Where(g => !g.IsHidden))
        {
            if (group.Rows.FirstOrDefault(r => r.Account.IsDefault) is not { } row) continue;
            GuideStep Its(string note, GuideState state, string action = "") => new($"in:{group.Provider}", Phrase.Of($"Sign in to {group.Label}"), note, state, action) { App = group.Provider };
            steps.Add(row.SignIn switch
            {
                null => Its(Phrase.Of("Looking…"), GuideState.Looking),
                // For Claude Code in a terminal, the app isn't needed, but this step is about the app.
                { OutOfApp: true } => Its(Phrase.Of($"Claude Code is signed in, but the {group.Label} app isn’t yet. Open {group.Label} and sign in there. This then changes by itself."), GuideState.Missing, Phrase.Of($"Open {group.Label}", "an app")),
                { SignedIn: true } => Its(Phrase.Of("You are signed in."), GuideState.Done),
                { SignedIn: false } when row.IsInTerminal => Its(group.Provider == Provider.Kimi ? Phrase.Of($"Open {group.Label} in a terminal and sign in there with /login. This then changes by itself.")
                    : Phrase.Of($"Open {group.Label} in a terminal and sign in there. This then changes by itself."), GuideState.Missing, Phrase.Of($"Open {group.Label}", "an app")),
                { SignedIn: false } => Its(Phrase.Of($"Open {group.Label}, sign in there and come back. This then changes by itself."), GuideState.Missing, Phrase.Of($"Open {group.Label}", "an app")),
                _ => Its(Phrase.Of($"OmniGraft can’t tell whether you are signed in. Open {group.Label} to see it."), GuideState.Unknown, Phrase.Of($"Open {group.Label}", "an app")),
            });
        }
        var added = AllRows.Where(r => !r.Account.IsDefault).ToList();
        var (count, out_) = (added.Count, added.Count(r => r.SignIn is { SignedIn: false }));
        steps.Add(count > 0
            ? new(AddKey, Phrase.Of("Add another account"), Phrase.Count(count, $"You added 1 account.", $"You added {Numbers.Count(count):count} accounts.") + (out_ > 0 ? " " + Phrase.Of("Sign in to each one in the list below. It stays signed in.") : ""), GuideState.Done)
            : new(AddKey, Phrase.Of("Add another account (optional)"), Phrase.Of("Only if you have more than one. It opens beside the one you already use, and each stays signed in.") + (ImportOffer.Length > 0 ? "\n" + ImportOffer : ""), GuideState.Missing, Phrase.Of("Add account…"))
                { IsOptional = true, Other = ImportOffer.Length > 0 ? Phrase.Of("Import…") : "" });
        // Without an app there is nothing to add an account to.
        if (there.Count == 0) steps.RemoveAt(1);
        var next = steps.FindIndex(s => s.State == GuideState.Missing && !s.IsOptional);
        if (next >= 0) steps[next] = steps[next] with { IsNext = true };
        return steps;
    }


    /// What can't be told and what nobody has to do isn't counted, or the guide could never end.
    public static string GuideProgress(IReadOnlyList<GuideStep> steps) => steps.Where(s => s.State != GuideState.Unknown && !s.IsOptional).ToList() is var known && known.All(s => s.IsDone)
        ? Ready : known.Count == 1 ? Phrase.Of("1 step to do") : Phrase.Count(known.Count, $"{Numbers.Count(known.Count(s => s.IsDone))} of 1 step done", $"{Numbers.Count(known.Count(s => s.IsDone))} of {Numbers.Count(known.Count):count} steps done");

    private string foundNone = "";

    /// The step's button. Those that open a window belong to the page. Hands back what to say when nothing changed.
    public async Task<string> DoStepAsync(GuideStep step)
    {
        if (step.Key == LookAgainKey)
        {
            await RefreshAsync(asked: true);
            foundNone = Groups.Any(g => g.Installed) ? "" : Phrase.Of($"Still none found at {ClockTime.Text(now())}.");
            Changed(nameof(ShowsGuide));
            return foundNone;
        }
        if (step.App is { } app && AllRows.FirstOrDefault(r => r.Account.IsDefault && r.Account.Provider == app) is { } row)
        {
            await OpenAsync(row);
            if (row.IsInTerminal) return row.Opened;
        }
        return "";
    }

    /// The made-up situation that this program shows, or null for the real one.
    public DemoScene? Scene => backend.Scene;

    /// Hands back how it went, in words.
    public async Task<string> OpenDemoAsync(DemoScene scene)
    {
        var options = DemoScenes.Options(scene, Theme, TextSize.Scale);
        try { await Task.Run(() => backend.OpenDemo(options)); return Phrase.Of("The demo is open in a window of its own."); }
        catch (Exception e) when (e is not OutOfMemoryException) { return Problem.Describe(e, Phrase.Of("The demo couldn’t be opened.")); }
    }
    public void CloseDemo() => backend.CloseDemo();
}
