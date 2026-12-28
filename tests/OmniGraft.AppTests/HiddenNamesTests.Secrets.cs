using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;
using static OmniGraft.AppTests.TokensWindowTests;

namespace OmniGraft.AppTests;

public sealed partial class HiddenNamesTests
{
    /// From the button on the page to the place in the conversation, with a real rule, and nothing on the way that has more than its beginning.
    [Fact]
    public void Secrets_are_masked_everywhere_and_names_can_be_hidden_meanwhile() => OnWindowThread(async () =>
    {
        var backend = Planted();
        var (start, token) = ("gh" + "p_", "gh" + "p_" + string.Concat(Enumerable.Range(0, 36).Select(i => (char)((i * 7 % 26) + (i % 3 == 0 ? 'A' : 'a')))));
        backend.FindingSecrets = (chats, marks, found, _, _) =>
        {
            var chat = chats.First(c => c.Title.Contains(Name)) with { Title = $"Plan for {Name} with {token}" };
            found(SecretSearch.In(chat, [new(StepKind.Prompt, AppTests.Now, "", $"Use {token} please", new(chat.File, 7, 0))], marks));
            return 0;
        };
        var model = new MainModel(backend, () => AppTests.Now);
        HiddenNames.Follow(model);
        await model.LoadAsync();
        var main = Placed(new MainWindow(model));
        var page = (ChatsPage)main.GoTo(Place.Conversations);
        await Until(main, () => page.SecretsButton.IsVisible);
        page.SecretsButton.RaiseEvent(new(ButtonBase.ClickEvent));
        var window = Assert.Single(main.OwnedWindows.OfType<SecretsWindow>());
        await Until(window, () => window.IsLoaded);
        // Nothing before it was asked for.
        Assert.False(window.List.IsVisible);
        window.LookButton.RaiseEvent(new(ButtonBase.ClickEvent));
        await Until(window, () => window.List.Items.Count == 1 && window.OpenButton.IsVisible);
        var words = Words(window).ToList();
        Assert.Contains(words, w => w.Contains(start) && w.Contains("••••••"));
        Assert.Contains(words, w => w.Contains(Name));
        Assert.DoesNotContain(words, w => w.Contains(token[..8]));

        model.HideNames = true;
        await Settle(window);
        Assert.True(window.IsVisible);
        AssertHidden(window, "Secrets");
        model.HideNames = false;

        // With hardly any height the button comes with the filters, and leaves its line to the list.
        (main.Width, main.Height) = (450, 440);
        await Settle(main);
        Assert.True(page.ActualHeight < 420 && page.IsNarrow);
        Assert.False(page.SecretsButton.IsVisible);
        page.FilterButton.IsChecked = true;
        await Settle(main);
        Assert.True(page.SecretsButton.IsVisible);

        // Enter on the row leads to its place.
        (Chat Chat, StepPlace Place)? opened = null;
        var alone = Placed(new SecretsWindow(new SecretsModel(backend, () => Task.FromResult(SecretsModelTests.All(backend.Conversations["default"].Chats)), () => AppTests.Now, default)) { OpenChat = (chat, place) => opened = (chat, place) });
        await alone.LookAsync();
        await Settle(alone);
        alone.List.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(alone.List), 0, Key.Enter) { RoutedEvent = Keyboard.KeyDownEvent });
        Assert.Equal(7, opened?.Place.Offset);
        alone.Close();
        main.Close();
        Assert.False(window.IsVisible);
    });

    /// With the real search, over real files with made-up secrets in their titles and texts.
    [Fact]
    public void By_chance_the_window_never_shows_a_piece_of_a_secret() => OnWindowThread(async () =>
    {
        const string small = "abcdefghijklmnopqrstuvwxyz", digits = "0123456789", all = small + "ABCDEFGHIJKLMNOPQRSTUVWXYZ" + digits;
        const int piece = 6;
        var root = Path.Combine(Path.GetTempPath(), "og-secrets-window-" + Guid.NewGuid().ToString("N"));
        var random = new Random(7);
        string Any(int length, string of) => new(random.GetItems<char>(of, length));
        string[] around = ["Fix the shop", "please", "it fails", "on the server", "again"], names = ["password: ", "DB_PASSWORD=", "pw ", "api_key = ", "postgres://shop:"];
        try
        {
            var home = new Account { Provider = Provider.Claude, Name = "work", DataDir = root, HomeDir = root };
            var folder = Directory.CreateDirectory(Path.Combine(root, "projects", "shop")).FullName;
            var (chats, secrets) = (new List<Chat>(), new List<string>());
            for (var i = 0; i < 60; i++)
            {
                var name = names[i % names.Length];
                var secret = name == "pw " ? Any(12, small) : name.StartsWith("api") ? Any(32, all) : Any(9, all + "!&,;)+") + Any(2, digits) + "xQ7";
                var written = name + secret + (name.Contains("://") ? "@db.shop-hosting.net/shop" : "");
                var token = "gh" + "p_" + Any(36, all);
                secrets.AddRange([secret, token[4..]]);
                var file = Path.Combine(folder, $"c{i}.jsonl");
                File.WriteAllText(file, System.Text.Json.JsonSerializer.Serialize(new { type = "user", uuid = "u1", timestamp = AppTests.Now, message = new { role = "user", content = $"{written} and {token}" } }) + "\n");
                chats.Add(new(home, $"c{i}", file, $"{around[random.Next(5)]} {written} {around[random.Next(5)]} {(i % 3 == 0 ? token : "")}", @"C:\code\shop", AppTests.Now));
            }
            var backend = new FakeBackend { FindingSecrets = (its, marks, found, progress, cancel) => SecretSearch.Find([], its, marks, found, progress, cancel).Unread };
            var model = new SecretsModel(backend, () => Task.FromResult(SecretsModelTests.All(chats)), () => AppTests.Now, default);
            var window = Placed(new SecretsWindow(model));
            await window.LookAsync();
            await Settle(window);
            Assert.True(model.Rows.Count >= 60);
            var told = string.Join("\n", Words(window).Concat(model.Rows.SelectMany(r => new[] { r.Title, r.Detail, r.Heading, r.Spoken, r.Group.Advice })).Append(model.Status).Append(model.Advice));
            var leaks = secrets.Where(s => Enumerable.Range(0, s.Length - piece + 1).Any(i => told.Contains(s.Substring(i, piece)))).ToList();
            Assert.True(leaks.Count == 0, string.Join("\n", leaks.Take(10).Select(l => $"{l}: {chats.First(c => c.Title.Contains(l)).Title}")));
            window.Close();
        }
        finally { Directory.Delete(root, true); }
    });
}
