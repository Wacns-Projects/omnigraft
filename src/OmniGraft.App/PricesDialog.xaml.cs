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
internal sealed class PriceBox(string label, string model, Action left) : Observable
{
    private string text = "";

    public string Label => label;
    public string Spoken => $"{label} price of {model}, in US dollars for a million tokens";
    /// Set when the person leaves the box.
    public string Text { get => text; set { Set(ref text, value); left(); } }
    public double? Price => Wording.Number(text) is { } number && OwnPrice.Fits(number) ? number : null;
    public void Fill(double price) => Set(ref text, price.ToString("0.######", CultureInfo.CurrentCulture), nameof(Text));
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
        Boxes = [.. new[] { "Input", "Output", "Cache read", "Cache write, 5 min", "Cache write, 1 hour" }.Select(l => new PriceBox(l, Name, () => { typed = true; SaveOwn(); }))];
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
    public string ListText => Prices.For(key) is null ? "No price" : "List price";
    public string KindSpoken => $"Price of {Name}";
    public string SameSpoken => $"The model that {Name} costs the same as";
    public bool IsSame => kind == PriceKind.Same;
    public bool IsOwn => kind == PriceKind.Own;
    /// The price in use, where the boxes don't show it.
    public string Detail => IsOwn || IsSame && same is null ? "" : model.PriceFor(key) is not { } price ? "This model’s tokens are left out of the cost."
        : $"Input {Dollars(price.Input)}, output {Dollars(price.Output)}, cache read {Dollars(price.CacheRead)}, cache write {Dollars(price.CacheWrite)}"
            + (price.CacheWriteLong != price.CacheWrite ? $" for 5 minutes or {Dollars(price.CacheWriteLong)} for an hour" : "");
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
            else if (IsSame && same is null) Problem = "Choose the model. Nothing has changed yet.";
            else Save(null, IsSame ? same : null);
        }
    }

    public string? Same { get => same; set { if (value is null || value == same) return; Set(ref same, value); Save(null, value); } }

    /// Another line can be the model this one follows.
    public void Look() => Changed(nameof(Detail));

    private static string Dollars(double price) => "$" + price.ToString("0.00####", CultureInfo.CurrentCulture);

    private void Fill()
    {
        if (model.PriceFor(key) is not { } now) return;
        foreach (var (box, price) in Boxes.Zip([now.Input, now.Output, now.CacheRead, now.CacheWrite, now.CacheWriteLong])) box.Fill(price);
    }

    private void SaveOwn()
    {
        if (Boxes.FirstOrDefault(b => b.Price is null && b.Text.Trim().Length > 0) is { } wrong)
            Problem = $"“{wrong.Text}” isn’t a price. Type a number from 0 to {OwnPrice.Limit - 1:N0}, like {2.5:0.00}. Nothing has changed yet.";
        else if (Boxes.Any(b => b.Price is null)) Problem = "Type a price in every box. Nothing has changed yet.";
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

/// <summary>Corrects what a model costs, or says which model a name stands for.</summary>
internal partial class PricesDialog : Window
{
    private readonly List<PriceLine> lines = [];
    /// What the person was told about when they tried to close it.
    private string warned = "";

    public PricesDialog(TokensModel model)
    {
        InitializeComponent();
        Root.LayoutTransform = new ScaleTransform(TextSize.Scale, TextSize.Scale);
        Width = Math.Min(540 * TextSize.Scale, SystemParameters.WorkArea.Width);
        MaxHeight = SystemParameters.WorkArea.Height;
        _ = model.LookAtChoicesAsync();
        if (model.ChoicesProblem.Length == 0) lines.AddRange(model.PricedModels().Select(m => new PriceLine(m, model, () => lines.ForEach(l => l.Look()))));
        List.ItemsSource = lines;
        Nothing.Text = model.ChoicesProblem.Length > 0 ? model.ChoicesProblem : "No models have been counted yet.";
        (Nothing.Visibility, Intro.Visibility) = lines.Count == 0 ? (Visibility.Visible, Visibility.Collapsed) : (Visibility.Collapsed, Visibility.Visible);
    }

    /// A closed box would choose, and so save, something else at each notch.
    private void PassWheelOn(object sender, MouseWheelEventArgs e)
    {
        if (((ComboBox)sender).IsDropDownOpen) return;
        e.Handled = true;
        Scroller.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = MouseWheelEvent });
    }

    private void ProblemChanged(object? sender, DataTransferEventArgs e)
    {
        // It has to be on screen before it can be read out.
        if (sender is TextBlock { Text.Length: > 0 } text) Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => { text.BringIntoView(); MainWindow.Announce(text); });
    }

    /// Enter and Escape close the window without leaving the box, which would lose the number in it.
    protected override void OnClosing(CancelEventArgs e)
    {
        (FocusManager.GetFocusedElement(this) as TextBox)?.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
        var problems = string.Join('\n', lines.Where(l => l.Problem.Length > 0).Select(l => l.Name + l.Problem));
        if (problems != warned && problems.Length > 0)
        {
            (warned, e.Cancel) = (problems, true);
            UnsavedText.Text = $"{lines.First(l => l.Problem.Length > 0).Name} isn’t saved. Close again to leave it as it was.";
            MainWindow.Announce(UnsavedText);
        }
        base.OnClosing(e);
    }
}
