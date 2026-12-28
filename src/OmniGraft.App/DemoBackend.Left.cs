using OmniGraft.Core;

namespace OmniGraft.App;

internal partial class DemoBackend
{
    /// For a picture.
    public bool HasNothingLeft { get; set; }
    private readonly HashSet<int> ended = [];

    public IReadOnlyList<LeftProgram> LeftPrograms(IReadOnlyList<Account> accounts)
    {
        if (HasNoApps || HasNothingLeft) return [];
        var now = DateTimeOffset.Now;
        LeftProgram Of(int number, Provider app, int minutes, long megabytes, int[] ports, string folder, string title, params (string Name, string Script)[] parts) => new(new(number, now.Date.AddMinutes(-minutes)), app)
        {
            Parts = [.. parts.Select((p, i) => new LeftPart(new(number + i, now.Date.AddMinutes(-minutes)), p.Name, p.Script))], Folder = folder, Title = title, Memory = megabytes << 20, Ports = ports,
            Session = $"demo-{number}", Home = accounts.FirstOrDefault(a => a.Provider == app && a.IsDefault),
        };
        lock (gate) return new[]
        {
            Of(4100, Provider.Claude, 95, 412, [5173], @"C:\Users\you\Projects\shop", "Try the new checkout page", ("node", "vite.js"), ("esbuild", "")) with { MayBeUsedBy = ["ChatGPT"] },
            Of(4200, Provider.ChatGpt, 1320, 88, [8000], @"C:\Users\you\Projects\monthly-report", "", ("python", "server.py")),
            Of(4300, Provider.Claude, 200, 64, [], @"C:\Users\you\Projects\shop", "", ("node", "watch.js")) with { WhyNot = Phrase.Of("What started it had ended before OmniGraft saw it, so it isn’t certain that it comes from an agent.") },
        }.Where(p => !ended.Contains(p.Id.Number)).ToList();
    }

    public LeftResult StopLeft(LeftProgram chosen, IReadOnlyList<Account> accounts) { lock (gate) return new(ended.Add(chosen.Id.Number) ? LeftEnd.Stopped : LeftEnd.Gone); }
}
