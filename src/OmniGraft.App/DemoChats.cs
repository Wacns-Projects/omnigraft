using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>Made-up conversations for --demo, one for each state a row can be in. They always look the same.</summary>
internal static class DemoChats
{
    private static readonly (string Title, string Project)[] Subjects =
    [
        ("Fix the checkout total", "web-shop"), ("Add a returns page", "web-shop"), ("Speed up the product search", "web-shop"), ("Why do the stock tests fail?", "web-shop"),
        ("Monthly sales report", "reports"), ("Send the report on the first of the month", "reports"), ("Charts for the yearly review", "reports"),
        ("New front page", "website"), ("Check the site for broken links", "website"), ("Translate the help pages", "website"),
        ("Dark theme", "app"), ("Crash when the phone is offline", "app"), ("Ask before deleting a photo", "app"),
    ];

    public static ChatList List(Account account)
    {
        var (count, first) = (account.Provider, account.IsDefault, account.Name) switch
        {
            (Provider.Claude, true, _) => (16, 0), (Provider.Claude, _, "work") => (7, 3),
            (Provider.ChatGpt, true, _) => (9, 5), (Provider.ChatGpt, _, "work") => (4, 8),
            (Provider.Antigravity, true, _) => (4, 10), (Provider.Kimi, true, _) => (3, 6), (Provider.Grok, true, _) => (3, 1), _ => (0, 0),
        };
        var chats = new List<Chat>();
        for (var i = 0; i < count; i++)
        {
            var (title, project) = Subjects[(first + i) % Subjects.Length];
            var last = DateTimeOffset.Now.AddMinutes(-14 - first * 61).AddHours(-i * i * 5.5);
            chats.Add(new(account, (account.Provider == Provider.Kimi ? "session_" : "") + new Guid(first, (short)i, (short)account.Provider, new byte[8]), $@"C:\Users\you\{account.Provider}-{account.Name}-{i}.jsonl", title, $@"C:\Users\you\Projects\{project}", last)
            {
                Started = last.AddMinutes(-52), Branch = i % 3 == 0 ? "main" : "", Size = 40_000 + i * 90_000, Archived = account.Provider == Provider.ChatGpt && i % 4 == 3,
            });
        }
        // One of each kind that is easy to get wrong.
        if (account is { Provider: Provider.Claude, IsDefault: true })
        {
            chats[4] = chats[4] with { Title = "Compare the sales of every shop with last year, leave out the ones that opened since, and write down which numbers you were not sure about so that I can check them by hand" };
            chats[5] = chats[5] with { Title = "إصلاح صفحة الدفع", Folder = @"C:\Users\you\Projects\web-shop" };
            chats[6] = chats[6] with { Title = "", Folder = "" };
            chats[7] = chats[7] with { ListedBy = new() { Provider = Provider.Claude, Name = "work", DataDir = @"C:\Users\you\work", HomeDir = @"C:\Users\you\work-home" } };
            chats[3] = chats[3] with { EndsOn = DateTimeOffset.Now.AddDays(3.5), File = Path.Combine(chats[3].Home.HomeDir ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude"), "demo.jsonl") };
            chats[2] = chats[2] with { HasCopy = true };
            chats[8] = chats[8] with { OnlyRead = Phrase.Of("The Claude app’s own agents can’t be continued in a terminal.") };
        }
        return new(chats, Unreadable: account.Provider == Provider.ChatGpt && account.IsDefault ? 1 : 0, Copies: account.Provider == Provider.ChatGpt && account.IsDefault ? 12 : 0);
    }

    /// One conversation shares a part with others, and has a prompt that was sent twice.
    public static bool WasSplit(Chat chat) => chat is { Helper: null, Home: { Provider: Provider.Claude, IsDefault: true } } && chat.Title == Subjects[1].Title;

    /// Only one conversation has any: two started by themselves and a workflow of three.
    public static IReadOnlyList<Chat> Helpers(Chat chat)
    {
        if (chat.Helper is not null || chat.Home is not { Provider: Provider.Claude, IsDefault: true } || chat.Title != Subjects[0].Title) return [];
        return new[]
        {
            ("Find every place that takes off a discount", new Helper("h1", "Explore")), ("Check the prices in the shop’s own tests", new Helper("h2", "general-purpose")),
            ("Review the totals", new Helper("wf_demo", "", "review-changes")), ("Review the rounding", new Helper("wf_demo", "", "review-changes")), ("Check what was found", new Helper("wf_demo", "", "review-changes")),
        }.Select((h, i) => chat with { Id = $"{chat.Id}/agent-{i}", File = $"{chat.File}.{i}", Title = h.Item1, Last = chat.Last.AddMinutes(-40 + i * 6), Helper = h.Item2, OnlyRead = Phrase.Of("A helper agent did this work, so it can’t be continued by itself. Continue the conversation that started it.") }).ToList();
    }

    /// One in each state.
    public static IReadOnlyList<Agent> Agents(IReadOnlyList<Account> accounts)
    {
        Chat? Of(Provider app, bool usual, int at) => accounts.FirstOrDefault(a => a.Provider == app && a.IsDefault == usual && List(a).Chats.Count > at) is { } home ? List(home).Chats[at] : null;
        var now = DateTimeOffset.Now;
        return new (Chat? Chat, AgentState State, int Minutes, string For, string[] Steps)[]
        {
            (Of(Provider.Claude, true, 1), AgentState.Waiting, 4, "permission prompt", ["The form is ready. Now I delete the old page.", "Bash: git rm pages/returns-old.html"]),
            (Of(Provider.Kimi, true, 0), AgentState.Waiting, 9, "a permission", ["Two prices are rounded twice. I change the second place.", "Bash: npm test -- prices"]),
            (Of(Provider.Claude, false, 0), AgentState.Working, 12, "", ["Look at why the stock tests fail", "Read: tests/stock.test.js", "Bash: npm test -- stock", "Two tests expect the old date. I change those first.", "Edit: tests/stock.test.js"]),
            (Of(Provider.ChatGpt, true, 0), AgentState.Working, 1, "", ["Send the report on the first of the month", "shell: dotnet test"]),
            // This one and the one of Kimi only when the demo has these apps.
            (Of(Provider.Grok, true, 0), AgentState.Working, 3, "", ["Look for texts that are too long", "read_file: pages/start.html"]),
            (Of(Provider.Claude, true, 0), AgentState.Idle, 23, "", ["The total is right again, and all 43 tests pass."]),
        }.Where(a => a.Chat is not null).Select((a, i) => new Agent(a.Chat!.Home, a.Chat.Id, a.State, now.AddMinutes(-a.Minutes)) { WaitingFor = a.For, Folder = a.Chat.Folder, Chat = a.Chat, Steps = a.Steps, Cache = a.State == AgentState.Working || a.Chat.Home.Provider != Provider.Claude ? null : new(now.AddMinutes(-a.Minutes), TimeSpan.FromHours(1)), Process = a.Chat.Home.Provider is Provider.ChatGpt or Provider.Grok ? 0 : i + 1, Started = now.AddHours(-1), Use = new((640L - i * 70) << 20, a.State == AgentState.Working ? 9 - i : 0.3, 5 - i / 2), IsOnScreen = a.Chat.Home.Provider == Provider.ChatGpt }).ToList();
    }

    public static ChatText Read(Chat chat) => new(Steps(chat).Select(s => s.Text.Length > 4000 ? s with { Text = s.Text[..4000], IsCut = true } : s).ToList(), StartsMidway: false)
    {
        Made = DemoFiles.Of(chat),
        Memory = chat.Home.Provider switch
        {
            Provider.Claude => new(214_000, 1_000_000, true, 61_000, 48_000, 105_000, 1, chat.Last.AddMinutes(-9), 367_000),
            Provider.ChatGpt => new(96_000, 258_400, true, 22_000, 18_000, 56_000, 0, null, null),
            _ => new(47_000, null, true, 13_000, 9_000, 25_000, 0, null, null),
        },
    };
    public static void EachWhole(Chat chat, Func<ChatStep, byte[]?, bool> use) => _ = Steps(chat).All(s => use(s, s.Kind == StepKind.Picture ? Picture() : null));
    public static string? Step(Chat chat, StepPlace place) => Steps(chat).FirstOrDefault(s => s.Place == place)?.Text;

    public static int Search(IReadOnlyList<Chat> chats, string words, Action<ChatMatch> found, IProgress<double> progress, CancellationToken cancel)
    {
        for (var i = 0; i < chats.Count; i++)
        {
            cancel.ThrowIfCancellationRequested();
            Thread.Sleep(15); // so that the progress can be seen
            var hits = Hits(chats[i], words).ToList();
            if (hits.Count > 0) found(new(chats[i], hits.Take(3).ToList(), Math.Max(0, hits.Count - 3)));
            progress.Report((i + 1.0) / chats.Count);
        }
        return 0;
    }

    /// By the real rules, as a few of the conversations have made-up keys in them.
    public static SecretGaps FindSecrets(IReadOnlyList<Chat> chats, SecretMarks marks, Action<IReadOnlyList<SecretHit>> found, IProgress<double> progress, CancellationToken cancel, string view)
    {
        for (var i = 0; i < chats.Count; i++)
        {
            cancel.ThrowIfCancellationRequested();
            Thread.Sleep(15);
            if (view != "secrets-none" && SecretSearch.In(chats[i], Steps(chats[i]), marks) is { Count: > 0 } hits) found(hits);
            progress.Report((i + 1.0) / chats.Count);
            if (i < chats.Count * 0.6) continue;
            // It stays there until somebody stops it.
            if (view == "secrets-looking") cancel.WaitHandle.WaitOne();
            if (view == "secrets-failed") throw new System.IO.IOException();
        }
        return view == "secrets-none" ? new(2, 1) : default;
    }

    /// Put together here, so that nothing in the source looks like a key.
    private static string MadeUpKey(string start, int seed, int length) => start + new string(new Random(seed).GetItems<char>("ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz23456789", length));

    public static IReadOnlyList<StepPlace> Find(Chat chat, string words) => Hits(chat, words).Select(h => h.Place).ToList();

    private static IEnumerable<ChatHit> Hits(Chat chat, string words)
    {
        var wanted = ChatSearch.Words(words);
        foreach (var step in wanted.Count > 0 ? Steps(chat) : [])
            if (wanted.All(w => step.Text.Contains(w, StringComparison.OrdinalIgnoreCase)))
            {
                var at = step.Text.IndexOf(wanted[0], StringComparison.OrdinalIgnoreCase);
                var from = Math.Max(0, at - 30);
                yield return new(step.Kind, step.Name, step.Text[from..Math.Min(step.Text.Length, at + wanted[0].Length + 60)].ReplaceLineEndings(" "), step.Place);
            }
    }

    internal static List<ChatStep> Steps(Chat chat)
    {
        var steps = new List<ChatStep>();
        var at = chat.Started ?? chat.Last;
        void Add(StepKind kind, string text, string name = "", string call = "", bool failed = false) =>
            steps.Add(new(kind, at = at.AddSeconds(35), name, text, new(chat.File, steps.Count, 0)) { Call = call, Failed = failed });

        Add(StepKind.Prompt, $"{(chat.Title.Length > 0 ? chat.Title : "Have a look at this folder")}. The total is wrong after a discount, see the picture.");
        Add(StepKind.Picture, "", "cart.png");
        Add(StepKind.Thinking, "The total is probably taken from the wrong place. I should read the cart first, then run the tests.");
        Add(StepKind.Reply, "I’ll look at how the total is added up and run the tests first.");
        Add(StepKind.Command, "npm test -- cart", "Bash", "1");
        Add(StepKind.Result, "2 failed, 41 passed\n\n  cart › takes a discount off once\n    expected 90, got 80", "", "1", failed: true);
        Add(StepKind.Reply, "The discount is taken off twice: once for each product and once more at the end. I’ll remove the second one.");
        if (Helpers(chat).Count > 0)
        {
            Add(StepKind.Command, "description: Find every place that takes off a discount", "Agent", "h1");
            Add(StepKind.Result, "Two places: src/cart.ts and src/invoice.ts.", "", "h1");
            Add(StepKind.Command, "name: review-changes", "Workflow", "w1");
            Add(StepKind.Result, "Started wf_demo in the background.", "", "w1");
        }
        Add(StepKind.Change, "- const total = sum - discount - discount;\n+ const total = sum - discount;", @"src\cart.ts", "2");
        Add(StepKind.Result, "The file was changed.", "", "2");
        Add(StepKind.Command, "npm test", "Bash", "3");
        Add(StepKind.Result, string.Join("\n", Enumerable.Range(1, 160).Select(n => $"ok {n} - the cart adds up {n} products and one discount")), "", "3");
        Add(StepKind.Reply, "All 160 tests pass now. The total of the example in your picture is 90.00.");
        if (chat.Title == Subjects[8].Title) Add(StepKind.Command, $"curl -H \"Authorization: Bearer {MadeUpKey("gh" + "p_", 8, 36)}\" https://api.github.com/repos/you/website", "Bash", "k");
        if (chat.Title == Subjects[4].Title) Add(StepKind.Result, $"DB_HOST=db.shop.net\nDB_PASSWORD={MadeUpKey("", 4, 14)}", "", "k");
        for (var i = 0; i < 6; i++)
        {
            Add(StepKind.Prompt, i % 2 == 0 ? "Please add a test for two discounts at once." : "Can you also round the total to whole cents?");
            if (i is 1 or 3 && WasSplit(chat)) steps[^1] = steps[^1] with { After = "2" };
            Add(StepKind.Command, i % 2 == 0 ? @"src\cart.test.ts" : "git diff --stat", i % 2 == 0 ? "Read" : "Bash", $"r{i}");
            Add(StepKind.Result, i % 2 == 0 ? "test('takes a discount off once', () => { … })" : " src/cart.ts | 2 +-\n 1 file changed", "", $"r{i}");
            if (i == 5)
            {
                Add(StepKind.Command, "npm test", "Bash", "t5");
                Add(StepKind.Result, "161 passed", "", "t5");
                Add(StepKind.Reply, "All 161 tests pass, and the changes are committed.");
            }
            Add(StepKind.Reply, i % 2 == 0 ? "Done. The new test uses 10% and a voucher of 5.00 together." : "Done. Amounts are rounded at the very end, so that small differences don’t add up.");
            if (i == 2) Add(StepKind.Note, "The cart took the discount off twice. That is fixed, with a test. Still open: rounding.", "Shortened here");
        }
        return steps;
    }

    /// A drawing of a receipt, so that no picture file is needed.
    public static byte[] Picture()
    {
        var visual = new DrawingVisual();
        using (var draw = visual.RenderOpen())
        {
            draw.DrawRectangle(Brushes.White, null, new Rect(0, 0, 320, 180));
            for (var i = 0; i < 4; i++)
            {
                draw.DrawRectangle(Brushes.Silver, null, new Rect(24, 28 + i * 32, 150 - i * 18, 10));
                draw.DrawRectangle(i == 3 ? Brushes.IndianRed : Brushes.Gray, null, new Rect(236, 28 + i * 32, 60, 10));
            }
        }
        var bitmap = new RenderTargetBitmap(320, 180, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var png = new PngBitmapEncoder { Frames = { BitmapFrame.Create(bitmap) } };
        using var stream = new MemoryStream();
        png.Save(stream);
        return stream.ToArray();
    }
}
