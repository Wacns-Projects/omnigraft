using OmniGraft.Core;

/// <summary>What agents left running, for the terminal. Of what a program was started with, only the name of its script is ever said.</summary>
internal static class LeftCommands
{
    public const string Usage = "omnigraft programs [--json], or omnigraft programs stop <number>";

    /// Signs of the window's sentences that not every terminal shows.
    private static string Plain(string text) => text.Replace('’', '\'').Replace('“', '"').Replace('”', '"');

    public static IEnumerable<object> Listed(IReadOnlyList<LeftProgram> left) => left.Select(p => new
    {
        number = p.Id.Number, app = Providers.Key(p.App), name = p.Home?.Name, session = p.Session, folder = p.Folder, since = p.Id.Started,
        programs = p.Parts.Select(i => new { number = i.Id.Number, name = i.Name, script = i.Script }), memoryBytes = p.Memory, ports = p.Ports, canStop = p.WhyNot.Length == 0, whyNot = Plain(p.WhyNot), mayBeUsedBy = p.MayBeUsedBy,
    });

    public static IEnumerable<string> List(IReadOnlyList<LeftProgram> left)
    {
        if (left.Count == 0) return ["OmniGraft knows of no program that an agent left running. It can only know those that it saw while the session was open, so keep its window open."];
        return [.. Table.Lines(["NUMBER", "PROGRAM", "APP", "FOLDER", "SINCE", "MB", "PORTS", "CAN BE STOPPED"], left.Select(p => new[]
        {
            $"{p.Id.Number}", p.Called, Providers.Label(p.App), p.Folder.Length > 0 ? p.Folder : "-", p.Id.Started.ToLocalTime().ToString("g"), $"{p.Memory >> 20}", p.Ports.Count > 0 ? string.Join(", ", p.Ports) : "-", p.WhyNot.Length == 0 ? p.MayBeUsedBy.Count > 0 ? $"yes, but may be used by {string.Join(", ", p.MayBeUsedBy)}" : "yes" : $"no: {Plain(p.WhyNot)}",
        })), "To stop one: omnigraft programs stop <number>"];
    }

    /// Names every program that ends.
    private static string QuestionOf(LeftProgram its) =>
        $"{(its.Doubt.Length > 0 ? $"{Plain(its.Doubt)} " : "")}Stop {its.Parts[0].Called}{(its.Folder.Length > 0 ? $", started for {its.Folder}" : "")}, running since {its.Id.Started.ToLocalTime():g}? {(its.Parts.Count > 1 ? $"These {its.Parts.Count} programs end: {string.Join(", ", its.Each(p => p.Called))}." : "It ends.")} OmniGraft looked for its session, agents in the same folder and connections and found none, but it can't see every use. What isn't saved in {(its.Parts.Count > 1 ? "these programs" : "it")} is lost.";

    /// <param name="agrees">Asks the person, or null when nobody is there. Then nothing is stopped.</param>
    public static string Stop(IReadOnlyList<LeftProgram> left, string number, Func<string, bool>? agrees, Func<LeftProgram, LeftResult> stop)
    {
        // Only a number of the list, whatever else runs on the PC.
        if (left.FirstOrDefault(p => $"{p.Id.Number}" == number) is not { } its) throw new GraftException($"{number} isn't in the list of programs that agents left running. To see it: omnigraft programs");
        if (its.WhyNot.Length > 0) throw new GraftException($"{its.Called} can't be stopped here. {Plain(its.WhyNot)}");
        if (agrees is null) throw new GraftException("Stopping a program needs your yes, so run this in a terminal yourself. Nothing was stopped.");
        if (!agrees(QuestionOf(its))) return "Nothing was stopped.";
        var said = stop(its);
        // Another program has come in, or an app was opened, and nothing ends that no question named.
        while (said is { End: LeftEnd.Changed, Now: { } now })
        {
            var news = now.News(its);
            its = now;
            if (!agrees($"{news} {QuestionOf(its)}")) return "Nothing was stopped.";
            said = stop(its);
        }
        return said.End switch
        {
            LeftEnd.Stopped => $"Stopped {its.Called}.", LeftEnd.Gone => $"{its.Called} had ended already.", LeftEnd.Refused => throw new GraftException($"{its.Called} wasn't stopped. {Plain(said.Why)}"),
            _ => throw new GraftException($"Still running: {(said.Still is { Count: > 0 } still ? string.Join(", ", still.Select(p => p.Called).Distinct()) : its.Called)}. End it in Windows' Task Manager."),
        };
    }
}
