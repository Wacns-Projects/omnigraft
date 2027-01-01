using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows.Controls;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

/// How numbers are written and read, whatever Windows has.
public sealed partial class LookTests
{
    [Theory]
    [InlineData(nameof(NumberForm.Windows), "1.234.567", "1.234,56 EUR", "12,3 M", "1,4 GB")]
    [InlineData(nameof(NumberForm.CommaPoint), "1,234,567", "1,234.56 EUR", "12.3 M", "1.4 GB")]
    [InlineData(nameof(NumberForm.PointComma), "1.234.567", "1.234,56 EUR", "12,3 M", "1,4 GB")]
    [InlineData(nameof(NumberForm.SpaceComma), "1 234 567", "1 234,56 EUR", "12,3 M", "1,4 GB")]
    [InlineData(nameof(NumberForm.ApostrophePoint), "1’234’567", "1’234.56 EUR", "12.3 M", "1.4 GB")]
    public void Every_number_follows_the_chosen_form(string form, string count, string money, string tokens, string size)
    {
        var before = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new("de-DE");
            Numbers.Choice = Enum.Parse<NumberForm>(form);
            Assert.Equal((count, money, tokens, size), (Plain(Numbers.Count(1_234_567)), Plain(Wording.Money(new(1234.56m, "EUR"))), Wording.Tokens(12_300_000), StorageModel.Size(1_503_238_554)));
            Assert.Equal((count, "-$" + count), (Plain(MessageNumbers.Count(1_234_567)), Plain(Wording.Dollars(-1_234_567))));
            // Dates have their own.
            Assert.Equal("21.07.2026", new DateTime(2026, 7, 21).ToString("d", Wording.Dates));
        }
        finally { CultureInfo.CurrentCulture = before; }
    }

    private const string Unclear = "?";

    [Theory]
    [InlineData(nameof(NumberForm.CommaPoint), "1,234.56", "1234.56")]
    [InlineData(nameof(NumberForm.CommaPoint), "1,234,567", "1234567")]
    [InlineData(nameof(NumberForm.CommaPoint), "1,234", Unclear)]
    [InlineData(nameof(NumberForm.CommaPoint), "1.234", "1.234")]
    [InlineData(nameof(NumberForm.CommaPoint), "12,34", null)]
    [InlineData(nameof(NumberForm.CommaPoint), "0,123", null)]
    [InlineData(nameof(NumberForm.CommaPoint), "1.234,56", null)]
    [InlineData(nameof(NumberForm.PointComma), "1.234,56", "1234.56")]
    [InlineData(nameof(NumberForm.PointComma), "1.234", Unclear)]
    [InlineData(nameof(NumberForm.PointComma), "20.00", null)]
    [InlineData(nameof(NumberForm.PointComma), "3,75", "3.75")]
    [InlineData(nameof(NumberForm.PointComma), "1,234.56", null)]
    [InlineData(nameof(NumberForm.SpaceComma), "1 234,56", "1234.56")]
    [InlineData(nameof(NumberForm.SpaceComma), "1\u202f234", "1234")]
    [InlineData(nameof(NumberForm.SpaceComma), "1 23", null)]
    [InlineData(nameof(NumberForm.SpaceComma), "3.75", "3.75")]
    [InlineData(nameof(NumberForm.SpaceComma), "0.123", "0.123")]
    [InlineData(nameof(NumberForm.SpaceComma), "1.234", Unclear)]
    [InlineData(nameof(NumberForm.ApostrophePoint), "1'234.5", "1234.5")]
    [InlineData(nameof(NumberForm.ApostrophePoint), "1’234", "1234")]
    [InlineData(nameof(NumberForm.ApostrophePoint), "1,234", null)]
    [InlineData(nameof(NumberForm.CommaPoint), " .5 ", "0.5")]
    [InlineData(nameof(NumberForm.CommaPoint), ".", null)]
    [InlineData(nameof(NumberForm.CommaPoint), "", null)]
    [InlineData(nameof(NumberForm.CommaPoint), "-1", null)]
    [InlineData(nameof(NumberForm.CommaPoint), "1e5", null)]
    public void A_typed_number_is_read_as_numbers_are_shown_and_asked_about_when_it_could_be_two(string form, string text, string? wanted)
    {
        Numbers.Choice = Enum.Parse<NumberForm>(form);
        var read = Numbers.Read(text);
        Assert.Equal(wanted == Unclear ? null : wanted, read.Exact?.ToString("0.######", CultureInfo.InvariantCulture));
        Assert.Equal(read.Exact is { } exact ? (double)exact : null, read.Value);
        Assert.Equal(wanted == Unclear, read.Unclear.Length > 0);
        Assert.Equal(read.Value, Wording.Number(text));
        Assert.Equal(read.Exact is { } price and <= 1_000_000, SubscriptionText.TryPrice(text, out _));
    }

    [Fact]
    public void An_unclear_number_names_both_ways_and_each_is_then_read_as_it_says()
    {
        foreach (var (form, typed) in new[] { (NumberForm.CommaPoint, "12,345"), (NumberForm.PointComma, "12.345"), (NumberForm.SpaceComma, "12.345") })
        {
            Numbers.Choice = form;
            var said = Regex.Match(Numbers.Read(typed).Unclear, "^“(.+)” can be read in two ways. Type (.+) or (.+)\\.$").Groups;
            Assert.Equal((typed, 12345m, 12.345m), (said[1].Value, Numbers.Read(said[2].Value).Exact!.Value, Numbers.Read(said[3].Value).Exact!.Value));
        }
    }

    [Fact]
    public void What_is_shown_in_any_language_is_read_as_the_same_number()
    {
        var amounts = new[] { 0m, 0.5m, 7m, 80.5m, 999.99m, 1234.56m, 98_765.43m, 1_234_567m, 12_345_678.9m };
        foreach (var culture in CultureInfo.GetCultures(CultureTypes.SpecificCultures))
            foreach (var form in Enum.GetValues<NumberForm>())
            {
                Numbers.Choice = form;
                foreach (var amount in amounts)
                    foreach (var pattern in new[] { "N2", "N0", "0.######" })
                    {
                        var shown = amount.ToString(pattern, Numbers.Of(culture));
                        var wanted = pattern == "N0" ? Math.Round(amount, MidpointRounding.AwayFromZero) : amount;
                        var read = Numbers.Read(shown, culture);
                        // One language of Windows has the same mark for both, and nothing with two of them can be read.
                        var isSame = Numbers.Of(culture) is var its && its.NumberGroupSeparator == its.NumberDecimalSeparator;
                        Assert.True(read.Exact == wanted || read.Unclear.Length > 0 || isSame && read.Exact is null, $"{culture.Name} {form}: {shown} was read as {read.Exact}");
                    }
            }
    }

    [Fact]
    public void The_same_mark_for_both_is_asked_about_too()
    {
        var form = new NumberFormatInfo { NumberGroupSeparator = ",", NumberDecimalSeparator = "," };
        Assert.Equal("“1,234” can be read in two ways. Type 1234 or 1,2340.", Numbers.Read("1,234", form).Unclear);
        Assert.Equal((1234m, 1.234m, 2.5m, null), (Numbers.Read("1234", form).Exact, Numbers.Read("1,2340", form).Exact, Numbers.Read("2,5", form).Exact, Numbers.Read("1,234,56", form).Exact));
    }

    [Fact]
    public void Nothing_is_ever_read_a_thousand_times_too_large()
    {
        // Written in one form, and typed where another one is shown.
        foreach (var written in Enum.GetValues<NumberForm>())
            foreach (var shown in Enum.GetValues<NumberForm>())
                foreach (var amount in new[] { 0.125m, 1.085m, 3.673m, 20m, 19.99m, 250.5m, 999.999m })
                {
                    Numbers.Choice = written;
                    var text = amount.ToString("0.00#", Numbers.Of());
                    Numbers.Choice = shown;
                    Assert.True(Numbers.Read(text).Exact is not { } read || read == amount, $"{written} to {shown}: {text}");
                }
    }

    /// Written on purpose the wrong way, for the test below. Nothing calls them.
    private static class Wrong
    {
        public static string Bare(double a) => $"{a}";
        public static string Hole(int a) => $"{a:N0} chats";
        public static string Pattern(decimal? a) => $"{a:0.00}";
        public static string Text(double a) => a.ToString("0.#");
        public static string Windows(double a) => a.ToString("N2", CultureInfo.CurrentCulture);
        public static string Either(double a) => a.ToString(a < 5 ? "0.#" : "0", CultureInfo.CurrentCulture);
        public static Func<string> Later(float a) => () => a.ToString();
        public static async Task<string> Wait(double a) { await Task.Yield(); return $"{a:0.0}"; }
    }
    private static class Right
    {
        public static string Percent(double a) => $"{Math.Floor(a):0}%";
        public static string Whole(int a) => $"{a} days";
        public static string Chosen(double a) => a.ToString("0.0", Numbers.Of()) + Numbers.Count(3);
        public static string File(double a) => a.ToString("0.0", CultureInfo.InvariantCulture);
        public static string Id(Guid a) => $"{a:N}";
    }

    [Fact]
    public void No_number_is_written_past_the_one_place_that_knows_the_form()
    {
        string[] Seen(Type type) => [.. type.GetNestedTypes(System.Reflection.BindingFlags.NonPublic).Prepend(type).SelectMany(NumberCalls.Of).Select(n => n.Split('.')[^1] is var last && last == "MoveNext" ? n.Split('.')[^2] : last).Distinct()];
        Assert.Equal(["Bare", "Either", "Hole", "Later", "Pattern", "Text", "Wait", "Windows"], Seen(typeof(Wrong)).Order(StringComparer.Ordinal));
        Assert.Empty(Seen(typeof(Right)));
        // A saved conversation is a file, and stays as Windows writes it. The name of a screen is only saved, and never shown.
        Assert.Equal(["ChatExport.WriteSection", "ScreenNow.get_Name"], NumberCalls.Of(typeof(MainModel).Assembly, typeof(Numbers)).Order(StringComparer.Ordinal));
        // Numbers of steps and times inside keys, the length of a limit: whole ones, that came as a double. And the file for monitoring systems, which has a form of its own.
        Assert.Equal(["AgentWatch.OfClaude", "AntigravityChats.SizeOf", "AntigravityChats.StepsOf.MoveNext", "ClaudeLive.Streamed", "CodexLive.Told", "Metrics.Text", "TokenRecords.ReadAntigravity", "Usage.DurationName"], NumberCalls.Of(typeof(MessageNumbers).Assembly, typeof(MessageNumbers)).Order(StringComparer.Ordinal));
        Assert.DoesNotContain(Directory.GetFiles(Source(), "*.xaml"), f => Regex.IsMatch(File.ReadAllText(f), @"StringFormat=[^""]*\{0:[NCFPncfp0#]"));
    }

    [Fact]
    public void Files_for_other_programs_stay_the_same()
    {
        var before = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new("de-DE");
            var account = new FakeBackend().Accounts().First();
            var use = new TokenUse(AppTests.Now, "claude-opus-5-6", @"C:\work", "a", 1_234_567, 0, 0, 0, 0);
            var read = new LimitReading(AppTests.Now, "Weekly", 12.5, AppTests.Now.AddDays(1));
            string All() => TokenExport.Csv([(account, use)]) + LimitHistory.Csv(account, [read]) + System.Text.Json.JsonSerializer.Serialize(new App.Settings { WarnOfCost = 1000 });
            var usual = All();
            Assert.Contains("1234567,", usual);
            Assert.Contains(",12.5,", usual);
            foreach (var form in Enum.GetValues<NumberForm>()) { Numbers.Choice = form; Assert.Equal(usual, All()); }
        }
        finally { CultureInfo.CurrentCulture = before; }
    }

    /// Numbers with a mark, and no dates or versions.
    [GeneratedRegex(@"(?<![\d.,])(\d{1,3}(\.\d{3})+(,\d+)?|\d+,\d+)(?![\d.,]\d)")]
    private static partial Regex GermanNumber();
    private static string English(string text) => text.Replace('.', '#').Replace(',', '.').Replace('#', ',');

    [Fact]
    public void Another_form_of_numbers_shows_at_once_on_every_page_that_is_open() => TokensWindowTests.OnWindowThread(async () =>
    {
        var (model, window) = await TokensWindowTests.OpenFrame();
        List<string> Texts() => [.. TokensWindowTests.Inside<TextBlock>(window).Where(t => t.IsVisible).Select(t => t.Text)];
        foreach (var place in new[] { Place.Usage, Place.Subscriptions, Place.Settings })
        {
            model.NumberForm = NumberForm.Windows;
            window.GoTo(place);
            List<string> before = [];
            for (var i = 0; i < 150 && (i < 10 || before.Count == 0); i++)
            {
                await Task.Delay(100);
                await Idle(window);
                before = [.. Texts().SelectMany(t => GermanNumber().Matches(t).Select(m => m.Value))];
            }
            Assert.True(before.Count > 0, $"{place} shows no number");
            model.NumberForm = NumberForm.CommaPoint;
            List<string> after = [];
            for (var i = 0; i < 30; i++) { await Task.Delay(50); await Idle(window); after = Texts(); }
            foreach (var number in before) Assert.True(after.Any(t => t.Contains(English(number))), $"{place}: {number} became none of {string.Join(" | ", after.Where(t => t.Any(char.IsDigit)))}");
        }
        window.Close();
    }, "de-DE", minutes: 2);

    [Fact]
    public void The_choice_of_the_form_has_an_example_beside_it() => TokensWindowTests.OnWindowThread(async () =>
    {
        var (model, window, page) = await Settings();
        Assert.StartsWith("A price then looks like “$1.234,56”, and tokens like “12,3 M”.", model.NumberExample);
        Assert.Equal(["Same as Windows", "1,234.56", "1.234,56", "1 234,56", "1’234.56"], MainModel.NumberForms.Select(f => Plain(f.Value)));
        page.SizeAndTime.NumberChoice.SelectedValue = NumberForm.CommaPoint;
        await Idle(window);
        Assert.Contains(TokensWindowTests.Inside<TextBlock>(page.SizeAndTime), t => t.Text.StartsWith("A price then looks like “$1,234.56”"));
        Assert.Equal((NumberForm.CommaPoint, NumberForm.CommaPoint), (model.Settings.NumberForm, Numbers.Choice));
        window.Close();
    }, "de-DE");

    [Fact]
    public async Task A_budget_that_is_typed_keeps_its_value_when_the_form_changes()
    {
        Numbers.Choice = NumberForm.CommaPoint;
        var backend = new FakeBackend { Choices = new() { Budget = new(1234.5m, "USD") } };
        var model = new TokensModel(backend, backend.Accounts, () => AppTests.Now, default);
        await model.LookAtChoicesAsync();
        Assert.Equal("1234.5", model.MonthBudget.Text);
        Numbers.Choice = NumberForm.PointComma;
        await model.TimesChanged();
        Assert.Equal("1234,5", model.MonthBudget.Text);
        // Not saved yet. Left as it was, 2,345 would be a thousand times as much, or as little.
        model.MonthBudget.Text = "2,345";
        Numbers.Choice = NumberForm.CommaPoint;
        await model.TimesChanged();
        Assert.Equal("2.345", model.MonthBudget.Text);
        model.MonthBudget.Text = "2,345";
        model.MonthBudget.Save();
        Assert.Equal(("“2,345” can be read in two ways. Type 2345 or 2.345. Nothing has changed yet.", 1234.5m), (model.MonthBudget.Answer, backend.Choices.Budget!.Amount));
    }

    [Theory]
    [InlineData(nameof(NumberForm.CommaPoint), "1,234", nameof(NumberForm.PointComma))]
    [InlineData(nameof(NumberForm.PointComma), "1.234", nameof(NumberForm.CommaPoint))]
    [InlineData(nameof(NumberForm.ApostrophePoint), "1,234", nameof(NumberForm.PointComma))]
    public async Task A_budget_that_was_refused_gets_no_new_meaning_from_another_form(string typedIn, string text, string shownIn)
    {
        foreach (var triedBefore in new[] { true, false })
        {
            Numbers.Choice = Enum.Parse<NumberForm>(typedIn);
            var backend = new FakeBackend { Choices = new() { Budget = new(50, "USD") } };
            var model = new TokensModel(backend, backend.Accounts, () => AppTests.Now, default);
            await model.LookAtChoicesAsync();
            model.MonthBudget.Text = text;
            if (triedBefore) model.MonthBudget.Save();
            Numbers.Choice = Enum.Parse<NumberForm>(shownIn);
            await model.TimesChanged();
            // Beside the button, with an example in the form that is shown now.
            var said = $"“{text}” was typed before the form of numbers changed, so it could mean another number now. Type it again, like {Numbers.Example(80.5)}. Nothing has changed yet.";
            Assert.Equal((text, said), (model.MonthBudget.Text, model.MonthBudget.Answer));
            model.MonthBudget.Save();
            await model.TimesChanged();
            model.MonthBudget.Save();
            Assert.Equal((said, 50m), (model.MonthBudget.Answer, backend.Choices.Budget!.Amount));
            // Typed anew it counts, also the same.
            model.MonthBudget.Text = "";
            Assert.Equal("", model.MonthBudget.Answer);
            model.MonthBudget.Text = text;
            model.MonthBudget.Save();
            Assert.Equal(("Saved.", 1.23m), (model.MonthBudget.Answer, backend.Choices.Budget!.Amount));
        }
    }

    [Fact]
    public async Task What_is_said_beside_the_budget_follows_the_form_of_numbers()
    {
        Numbers.Choice = NumberForm.CommaPoint;
        var backend = new FakeBackend { Choices = new() { Budget = new(50, "USD") } };
        var model = new TokensModel(backend, backend.Accounts, () => AppTests.Now, default);
        await model.LookAtChoicesAsync();
        model.MonthBudget.Text = "0.0";
        model.MonthBudget.Save();
        Assert.Equal("“0.0” isn’t an amount. Type a number above 0, like 80.50. Nothing has changed yet.", model.MonthBudget.Answer);
        Numbers.Choice = NumberForm.PointComma;
        await model.TimesChanged();
        Assert.Equal("“0” isn’t an amount. Type a number above 0, like 80,50. Nothing has changed yet.", model.MonthBudget.Answer);
        model.MonthBudget.Text = "60,5";
        model.MonthBudget.Save();
        Numbers.Choice = NumberForm.CommaPoint;
        await model.TimesChanged();
        Assert.Equal(("60.5", "Saved."), (model.MonthBudget.Text, model.MonthBudget.Answer));
    }

    [Fact]
    public async Task What_is_filled_in_is_never_refused_where_one_mark_stands_for_both()
    {
        var before = CultureInfo.CurrentCulture;
        try
        {
            var same = (CultureInfo)CultureInfo.InvariantCulture.Clone();
            (same.NumberFormat.NumberGroupSeparator, same.NumberFormat.NumberDecimalSeparator) = (",", ",");
            CultureInfo.CurrentCulture = same;
            var backend = new FakeBackend { Choices = new() { Prices = new Dictionary<string, OwnPrice> { ["model-1"] = new(1.125, 0.125, 2.5, 3.673, 12) }, Currency = "SAR", Rate = 3.673, RateSet = new(2030, 5, 14) } };
            var model = new TokensModel(backend, backend.Accounts, () => AppTests.Now, default);
            await model.LookAtChoicesAsync();
            var currency = new CurrencyLine(model);
            currency.Save();
            Assert.Equal(("", "3,6730", 3.673, new DateOnly(2030, 5, 14)), (currency.Problem, currency.Rate, Wording.Number(currency.Rate), backend.Choices.RateSet));
            var line = new PriceLine("model-1", model, () => { });
            line.Boxes[1].Text = "20";
            Assert.Equal(("", 1.125, 20.0), (line.Problem, backend.Choices.Prices["model-1"].Input, backend.Choices.Prices["model-1"].Output));
        }
        finally { CultureInfo.CurrentCulture = before; }
    }

    [Fact]
    public void A_form_of_a_later_version_costs_only_itself()
    {
        var root = Directory.CreateTempSubdirectory().FullName;
        try
        {
            App.Settings Read(string json) { File.WriteAllText(Path.Combine(root, "settings.json"), json); return App.Settings.Load(root); }
            Assert.Equal((NumberForm.Windows, true), (Read("""{"Rings":true}""").NumberForm, App.Settings.Load(root).Rings));
            Assert.Equal((NumberForm.Windows, true), (Read("""{"NumberForm":"no","Rings":true}""").NumberForm, App.Settings.Load(root).Rings));
            Assert.Equal(NumberForm.Windows, Later(root));
            static NumberForm Later(string root)
            {
                File.WriteAllText(Path.Combine(root, "settings.json"), """{"NumberForm":77}""");
                return new MainModel(new FakeBackend { SettingsIn = root }).NumberForm;
            }
            new App.Settings { NumberForm = NumberForm.SpaceComma }.Save(root);
            Assert.Equal(NumberForm.SpaceComma, App.Settings.Load(root).NumberForm);
        }
        finally { Directory.Delete(root, true); }
    }
}
