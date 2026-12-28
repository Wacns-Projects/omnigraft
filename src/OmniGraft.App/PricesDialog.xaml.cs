using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using OmniGraft.Core;

namespace OmniGraft.App;

internal enum PriceKind { List, Same, Own }

/// <summary>One of the five prices of a model, as typed.</summary>
internal sealed class PriceBox(string label, string spoken, Action left) : Observable
{
    private string text = "";

    public string Label => label;
    /// What a screen reader says of the box.
    public string Spoken => spoken;
    /// Set when the person leaves the box.
    public string Text { get => text; set { Set(ref text, value); left(); } }
    public double? Price => Wording.Number(text) is { } number && OwnPrice.Fits(number) ? number : null;
    public void Fill(double price) => Set(ref text, Numbers.ToType(price), nameof(Text));
}

/// <summary>What one model costs. A change that makes sense is saved at once.</summary>
internal sealed class PriceLine : Observable
{
    private readonly string key;
    private readonly TokensModel model;
    private readonly Action saved;
    private PriceKind kind;
    private string? same;
    /// What is saved, as far as this line knows. What the model read last can be less, after a read that failed.
    private (OwnPrice? Own, string? Same) kept;
    /// The boxes hold prices of the person, which come back after a look at another choice.
    private bool typed;
    private string problem = "";

    public PriceLine(string key, TokensModel model, Action saved)
    {
        (this.key, this.model, this.saved) = (key, model, saved);
        Name = TokensModel.ModelOf(key);
        Boxes = [.. new (string, string)[]
        {
            (Phrase.Of("Input", "tokens"), Phrase.Of($"Input price of {Name}, in US dollars for a million tokens")),
            (Phrase.Of("Output", "tokens"), Phrase.Of($"Output price of {Name}, in US dollars for a million tokens")),
            (Phrase.Of("Cache read", "tokens"), Phrase.Of($"Cache read price of {Name}, in US dollars for a million tokens")),
            (Phrase.Of("Cache write, 5 min"), Phrase.Of($"Cache write, 5 min price of {Name}, in US dollars for a million tokens")),
            (Phrase.Of("Cache write, 1 hour"), Phrase.Of($"Cache write, 1 hour price of {Name}, in US dollars for a million tokens")),
        }.Select(b => new PriceBox(b.Item1, b.Item2, () => { typed = true; SaveOwn(); }))];
        same = model.Choices.SameAs.GetValueOrDefault(key);
        kept = (model.Choices.Prices.GetValueOrDefault(key), same);
        kind = kept.Own is not null ? PriceKind.Own : same is not null ? PriceKind.Same : PriceKind.List;
        // One that was typed into the file by hand may not be in the list.
        Others = [.. Prices.Names.Append(same).OfType<string>().Where(n => n != key).Distinct().Order(StringComparer.Ordinal)];
        if (IsOwn) Fill();
        typed = IsOwn;
    }

    public string Name { get; }
    public IReadOnlyList<PriceBox> Boxes { get; }
    public IReadOnlyList<string> Others { get; }
    public string ListText => Phrase.Of(Prices.For(key) is null ? "No price" : "List price");
    public string KindSpoken => Phrase.Of($"Price of {Name}");
    public string SameSpoken => Phrase.Of($"The model that {Name} costs the same as");
    public bool IsSame => kind == PriceKind.Same;
    public bool IsOwn => kind == PriceKind.Own;
    /// The price in use, where the boxes don't show it.
    public string Detail => IsOwn || IsSame && same is null ? "" : model.PriceFor(key) is not { } price ? Phrase.Of("This model’s tokens are left out of the cost.")
        : price.CacheWriteLong == price.CacheWrite ? Phrase.Of($"Input {Dollars(price.Input)}, output {Dollars(price.Output)}, cache read {Dollars(price.CacheRead)}, cache write {Dollars(price.CacheWrite)}")
        : Phrase.Of($"Input {Dollars(price.Input)}, output {Dollars(price.Output)}, cache read {Dollars(price.CacheRead)}, cache write {Dollars(price.CacheWrite)} for 5 minutes or {Dollars(price.CacheWriteLong)} for an hour");
    public string Problem { get => problem; private set => Set(ref problem, value); }

    public PriceKind Kind
    {
        get => kind;
        set
        {
            if (value == kind) return;
            kind = value;
            if (IsOwn && !typed) Fill();
            Changed("");
            if (IsOwn) SaveOwn();
            else if (IsSame && same is null) Problem = Phrase.Of("Choose the model. Nothing has changed yet.");
            else Save(null, IsSame ? same : null);
        }
    }

    public string? Same { get => same; set { if (value is null || value == same) return; Set(ref same, value); Save(null, value); } }

    /// Another line can be the model this one follows.
    public void Look() => Changed(nameof(Detail));

    private static string Dollars(double price) => "$" + price.ToString("0.00####", Numbers.Of());

    private void Fill()
    {
        if (model.PriceFor(key) is not { } now) return;
        foreach (var (box, price) in Boxes.Zip([now.Input, now.Output, now.CacheRead, now.CacheWrite, now.CacheWriteLong])) box.Fill(price);
    }

    private void SaveOwn()
    {
        if (Boxes.FirstOrDefault(b => b.Price is null && b.Text.Trim().Length > 0) is { } wrong)
            Problem = Numbers.Read(wrong.Text).Unclear is { Length: > 0 } unclear ? $"{unclear} {Phrase.Of("Nothing has changed yet.")}"
                : Phrase.Of($"“{wrong.Text}” isn’t a price. Type a number from 0 to {Numbers.Count(OwnPrice.Limit - 1)}, like {Numbers.Example(2.5)}. Nothing has changed yet.");
        else if (Boxes.Any(b => b.Price is null)) Problem = Phrase.Of("Type a price in every box. Nothing has changed yet.");
        else Save(new(Boxes[0].Price!.Value, Boxes[2].Price!.Value, Boxes[3].Price!.Value, Boxes[4].Price!.Value, Boxes[1].Price!.Value), null);
    }

    private void Save(OwnPrice? own, string? other)
    {
        if (kept == (own, other)) { Problem = ""; return; }
        Problem = model.Save(now => now with { Prices = With(now.Prices, own), SameAs = With(now.SameAs, other) });
        if (Problem.Length == 0) kept = (own, other);
        saved();
    }

    private Dictionary<string, T> With<T>(IReadOnlyDictionary<string, T> all, T? value) where T : class
    {
        var changed = all.ToDictionary();
        if (value is null) changed.Remove(key);
        else changed[key] = value;
        return changed;
    }
}

/// <summary>The currency that costs are shown in, with a rate the person types.</summary>
internal sealed class CurrencyLine : Observable
{
    private readonly TokensModel model;
    private string code, rate, problem = "";
    /// What is saved, as far as this line knows. What the model read last can be less, after a read that failed.
    private TokenChoices kept;

    public CurrencyLine(TokensModel model)
    {
        this.model = model;
        kept = model.Choices;
        code = kept.Currency;
        rate = Saved;
    }

    public string Code
    {
        get => code;
        set
        {
            if (value == code) return;
            code = value;
            // The rate of another currency would be wrong for this one.
            rate = code == kept.Currency ? Saved : "";
            Problem = "";
            Changed("");
            if (TokenChoices.IsCurrency(code)) Save();
        }
    }
    /// Set when the person leaves the box.
    public string Rate { get => rate; set { Set(ref rate, value); Save(); } }
    public bool NeedsRate => TokenChoices.IsCurrency(code) && code != TokenChoices.Dollar;
    public string RateLabel => Phrase.Of($"1 US dollar in {code}");
    public string Note => !NeedsRate ? Phrase.Of("Three letters, like EUR. With a currency other than USD you type the rate.")
        : (code == kept.Currency && kept.RateSet is { } day ? Phrase.Of($"You typed this rate on {TokensModel.Date(day)}.") + " " : "")
            + Phrase.Of("OmniGraft doesn’t look up rates. Exported files stay in US dollars.");
    public string Problem { get => problem; private set => Set(ref problem, value); }

    private string Saved => kept.IsInDollars ? "" : Numbers.ToType(kept.Rate);

    public void Save()
    {
        if (!TokenChoices.IsCurrency(code)) Problem = Phrase.Of("Type the three letters of a currency, like EUR. Nothing has changed yet.");
        else if (!NeedsRate) Keep(TokenChoices.Dollar, 1, null);
        else if (rate.Trim().Length == 0) Problem = Phrase.Of($"Type what 1 US dollar is in {code}. Nothing has changed yet.");
        else if (Wording.Number(rate) is not { } number || !TokenChoices.FitsRate(number))
            Problem = Numbers.Read(rate).Unclear is { Length: > 0 } unclear ? $"{unclear} {Phrase.Of("Nothing has changed yet.")}"
                : Phrase.Of($"“{rate}” isn’t a rate. Type a number above 0 and below {Numbers.Count(TokenChoices.RateLimit)}, like {Numbers.Example(3.75)}. Nothing has changed yet.");
        else Keep(code, number, model.Today);
        Changed(nameof(Note));
    }

    private void Keep(string currency, double rate, DateOnly? day)
    {
        if (kept.Currency == currency && (kept.IsInDollars || kept.Rate == rate)) { Problem = ""; return; }
        Problem = model.Save(now => now with { Currency = currency, Rate = rate, RateSet = day });
        if (Problem.Length == 0) kept = model.Choices;
    }
}

/// <summary>Corrects what a model costs, says which model a name stands for, and shows costs in another currency.</summary>
internal partial class PricesDialog : Window
{
    private readonly List<PriceLine> lines = [];
    private readonly CurrencyLine? currency;
    /// What the person was told about when they tried to close it.
    private string warned = "";

    public PricesDialog(TokensModel model)
    {
        InitializeComponent();
        Languages.Dress(this);
        Root.LayoutTransform = new ScaleTransform(TextSize.Scale, TextSize.Scale);
        Width = Math.Min(540 * TextSize.Scale, SystemParameters.WorkArea.Width);
        MaxHeight = SystemParameters.WorkArea.Height;
        _ = model.LookAtChoicesAsync();
        if (model.ChoicesProblem.Length == 0) CurrencyPanel.DataContext = currency = new(model);
        else CurrencyPanel.Visibility = ModelsHeading.Visibility = Visibility.Collapsed;
        if (currency is not null) lines.AddRange(model.PricedModels().Select(m => new PriceLine(m, model, () => lines.ForEach(l => l.Look()))));
        List.ItemsSource = lines;
        Nothing.Text = model.ChoicesProblem.Length > 0 ? model.ChoicesProblem : Phrase.Of("No models have been counted yet.");
        (Nothing.Visibility, Intro.Visibility) = lines.Count == 0 ? (Visibility.Visible, Visibility.Collapsed) : (Visibility.Collapsed, Visibility.Visible);
    }

    /// A closed box would choose, and so save, something else at each notch.
    private void PassWheelOn(object sender, MouseWheelEventArgs e)
    {
        if (((ComboBox)sender).IsDropDownOpen) return;
        e.Handled = true;
        Scroller.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = MouseWheelEvent });
    }

    private void LeaveCurrency(object sender, RoutedEventArgs e) => currency!.Save();

    private void ProblemChanged(object? sender, DataTransferEventArgs e)
    {
        // It has to be on screen before it can be read out.
        if (sender is TextBlock { Text.Length: > 0 } text) Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => { text.BringIntoView(); MainWindow.Announce(text); });
    }

    /// Enter and Escape close the window without leaving the box, which would lose the number in it.
    protected override void OnClosing(CancelEventArgs e)
    {
        (FocusManager.GetFocusedElement(this) as TextBox)?.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
        currency?.Save();
        // The currency has no name here.
        var unsaved = lines.Select(l => (l.Name, l.Problem)).Prepend(("", currency?.Problem ?? "")).Where(l => l.Item2.Length > 0).ToList();
        var problems = string.Join('\n', unsaved);
        // Covered with what isn't saved, and told about when the person closes it.
        if (Covered.IsHiding(this)) e.Cancel = unsaved.Count > 0;
        else if (problems != warned && unsaved.Count > 0)
        {
            (warned, e.Cancel) = (problems, true);
            UnsavedText.Text = unsaved[0].Item1 is not { Length: > 0 } name ? Phrase.Of("The currency isn’t saved. Close again to leave it as it was.") : Phrase.Of($"{name} isn’t saved. Close again to leave it as it was.");
            MainWindow.Announce(UnsavedText);
        }
        base.OnClosing(e);
    }
}
