using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>Adds a subscription to the person's own list, or changes one.</summary>
internal partial class SubscriptionDialog : Window
{
    private readonly MainModel model;
    private readonly Subscription? before;
    /// The name filled in for the chosen account, which the next choice may replace.
    private string filledIn = "";

    /// The name it was saved under, or null.
    public string? Saved { get; private set; }

    public SubscriptionDialog(Window? owner, MainModel model, Subscription? before)
    {
        (this.model, this.before) = (model, before);
        InitializeComponent();
        Languages.Dress(this);
        Owner = owner;
        Title = before is null ? Phrase.Of("Add subscription") : Phrase.Of($"Edit {before.Name}");
        Root.LayoutTransform = new ScaleTransform(TextSize.Scale, TextSize.Scale);
        Width = Math.Min(420 * TextSize.Scale, SystemParameters.WorkArea.Width);
        MaxHeight = SystemParameters.WorkArea.Height;
        List<KeyValuePair<AccountLink?, string>> accounts = [new(null, Phrase.Of("None of those listed")), .. model.Payable.Select(a => new KeyValuePair<AccountLink?, string>(a.Link, a.Name))];
        // Its app may not be installed just now, and saving must not lose the link.
        if (before?.Account is { } link && accounts.All(a => a.Key != link)) accounts.Add(new(link, Phrase.Of("An account that isn’t listed")));
        AccountBox.ItemsSource = accounts;
        AccountBox.SelectedIndex = accounts.FindIndex(a => a.Key == before?.Account);
        NameBox.Text = before?.Name ?? filledIn;
        PriceBox.Text = before?.Price?.Amount.ToString("0.00", Numbers.Of()) ?? "";
        CurrencyBox.Text = before?.Price?.Currency ?? SubscriptionText.UsualCurrency();
        EveryBox.SelectedValue = before?.Every ?? Every.Month;
        RenewsBox.IsChecked = before?.Renews ?? true;
        RenewsChanged(this, new());
        DateBox.Text = before is null ? "" : Written(before.NextFrom(model.Today));
        DateHelp.Text = Phrase.Of($"For example {Written(model.Today.AddMonths(1))}");
        NoteBox.Text = before?.Note ?? "";
        var begun = Boxes;
        // What was typed stays under a cover.
        Closing += (_, e) => e.Cancel |= Covered.IsHiding(this) && (!Accept.IsEnabled || !Equals(Boxes, begun));
        Loaded += (_, _) => AccountBox.Focus();
    }

    private object Boxes => (AccountBox.SelectedIndex, NameBox.Text, PriceBox.Text, CurrencyBox.Text, EveryBox.SelectedValue, RenewsBox.IsChecked, DateBox.Text, NoteBox.Text);

    private static string Written(DateOnly day) => day.ToDateTime(default).ToString("d", Wording.Dates);

    private void AccountChosen(object sender, SelectionChangedEventArgs e)
    {
        if (NameBox.Text.Trim() != filledIn) return;
        var row = model.AllRows.FirstOrDefault(r => MainModel.LinkTo(r) == AccountBox.SelectedValue as AccountLink);
        NameBox.Text = filledIn = row is null ? "" : row.Plan.Length > 0 ? $"{Providers.Label(row.Account.Provider)} {row.Plan}" : HiddenNames.Hides && row.IsExtra ? Providers.Label(row.Account.Provider) : row.FullName;
    }

    private void RenewsChanged(object sender, RoutedEventArgs e)
    {
        var (label, name) = RenewsBox.IsChecked == true ? (Phrase.Of("Next renewal _date"), Phrase.Of("Next renewal date")) : (Phrase.Of("_Date it ends"), Phrase.Of("Date it ends"));
        DateLabel.Content = label;
        AutomationProperties.SetName(DateBox, name);
    }

    private async void AcceptClick(object sender, RoutedEventArgs e)
    {
        if (Read() is not { } changed) return;
        Accept.IsEnabled = false;
        var problem = await model.Subscriptions.SaveAsync(changed);
        Accept.IsEnabled = true;
        if (problem is null) { Saved = changed.Name; Close(); }
        else Refuse(problem, Accept);
    }

    /// What was typed, or null after saying what is wrong with it.
    private Subscription? Read()
    {
        var name = NameBox.Text.Trim();
        if (name.Length == 0) return Refuse(Phrase.Of("Give the subscription a name."), NameBox);
        Money? price = null;
        if (PriceBox.Text.Trim().Length > 0)
        {
            if (!SubscriptionText.TryPrice(PriceBox.Text, out var amount))
                return Refuse(Numbers.Read(PriceBox.Text).Unclear is { Length: > 0 } unclear ? unclear : Phrase.Of($"“{PriceBox.Text.Trim()}” isn’t a price. Type only the number, like {Numbers.Example(19.99)}."), PriceBox);
            var currency = CurrencyBox.Text.Trim().ToUpperInvariant();
            if (currency.Length != 3 || !currency.All(char.IsAsciiLetter)) return Refuse(Phrase.Of("Type the currency as three letters, like USD or EUR."), CurrencyBox);
            price = new(Math.Round(amount, 2, MidpointRounding.AwayFromZero), currency);
        }
        var (every, renews) = ((Every)EveryBox.SelectedValue, RenewsBox.IsChecked == true);
        if (!SubscriptionText.TryDay(DateBox.Text, out var day))
            return Refuse(DateBox.Text.Trim().Length == 0 ? Phrase.Of($"Type a date, like {Written(model.Today.AddMonths(1))}.") : Phrase.Of($"“{DateBox.Text.Trim()}” isn’t a date. Type one like {Written(model.Today.AddMonths(1))}."), DateBox);
        if (day.Year < 2000 || day > model.Today.AddYears(10)) return Refuse(Phrase.Of("That date is too far away. Check the year."), DateBox);
        // The day shown can be a short month's stand-in for the 31st, which must not be lost by saving.
        if (before is { Renews: true } && renews && every == before.Every && day == before.NextFrom(model.Today)) day = before.Next;
        return new(before?.Id ?? Guid.NewGuid(), name, price, every, day, renews)
        {
            Account = AccountBox.SelectedValue as AccountLink, Note = NoteBox.Text.Trim() is { Length: > 0 } note ? note : null,
        };
    }

    private Subscription? Refuse(string text, Control place)
    {
        Problem.Text = text;
        Problem.Visibility = Visibility.Visible;
        place.Focus();
        (place as TextBox)?.SelectAll();
        MainWindow.Announce(Problem);
        return null;
    }
}
