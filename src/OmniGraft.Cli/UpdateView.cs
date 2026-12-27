using OmniGraft.Core;

/// <summary>Looks for a new version, and has the open app install it: this command runs from the folder that is replaced.</summary>
internal static class UpdateView
{
    public const string Usage = "omnigraft update [install] [--yes|--json]";
    private const string Closed = "OmniGraft isn't open, and only the open app can install an update. Open it from the Start menu and run this again.";

    /// <param name="newest">Null without an answer.</param>
    /// <param name="ask">Null when nobody answered.</param>
    public static async Task<IReadOnlyList<string>> RunAsync(bool install, string version, Func<Task<string?>> newest, Func<string, bool> confirm, Func<AppAsk, AppAnswer?> ask)
    {
        var found = await FindAsync(newest);
        if (!Releases.IsNewer(found, version)) return [$"This is OmniGraft {version}, the newest version."];
        if (!install) return [$"OmniGraft {found} is out. This is {version}.", $"What is new: {Releases.Project}/releases/tag/v{found}", "To install it: omnigraft update install"];
        if (!confirm($"OmniGraft {found} is out. This is {version}. To install it, OmniGraft closes and comes back by itself. Your accounts and terminals stay open.")) return ["Nothing was changed."];
        var answer = ask(new(AppAsk.Update, Value: found) { Callers = RunningApp.Callers() })
            ?? throw new GraftException("The open OmniGraft didn't answer, so nothing was installed. Install the update in its window.");
        return answer.Done ? [answer.Say] : throw new GraftException(answer.Say);
    }

    public static async Task<string> FindAsync(Func<Task<string?>> newest)
    {
        Internet.Require();
        return await newest() ?? throw new GraftException("GitHub gave no answer, so it isn't known whether there is a new version. Try again later.");
    }

    public static AppAnswer? AskApp(string root, AppAsk ask) => RunningApp.AskOrDo(root, ask, () => new(false, Closed), SettingsView.Patience, TimeSpan.FromSeconds(100));
}
