using System.Windows;
using System.Windows.Media;

namespace OmniGraft.App;

/// <summary>One line of the menu by the clock. While it is hidden, its note says where else it is.</summary>
internal sealed class TrayLine(MainModel model, TrayItem item) : OrderLine
{
    public TrayItem Item => item;
    public override object Key => item;
    public override string Label => TrayMenu.Label(item);
    protected override string Spoken => $"“{Label}”";
    public override bool Stays => TrayMenu.Stays(item);
    public override string StaysText => item == TrayItem.Dictation ? "When needed" : base.StaysText;
    public override bool Shown { get => TrayMenu.Has(model.Settings, item); set => model.ShowTrayItem(item, value); }
    public override string Note => (item, Shown) switch
    {
        (TrayItem.Dictation, _) => "To cancel it, or to copy its words",
        (TrayItem.Mini, true) => model.GoToRings is null ? "" : "With “Go to the rings”",
        (TrayItem.Mini, false) => "Still in Settings, Look" + (model.TrayHasRings ? ". “Go to the rings” stays, as nothing else leads there with the keyboard" : ""),
        (TrayItem.Names, false) => "Still in Settings, Look",
        (TrayItem.Accounts, false) => "Still in the window. If the list can’t be read, the menu says so",
        (TrayItem.Refresh, false) => "Still in the window, above the accounts",
        (TrayItem.StartWithWindows, false) => "Still in Settings, Windows and updates",
        (TrayItem.Updates, false) => "The button at the bottom of the window stays. “Restart to update” still comes here when an update is ready",
        _ => "",
    };
    public override bool Move(bool up) => model.MoveTrayItem(item, up);
}

/// <summary>What the menu of the icon by the clock has, in its order.</summary>
internal sealed class TrayMenuBox : OrderBox
{
    protected override IEnumerable<object> Order(MainModel its) => TrayMenu.Order(its.Settings).Cast<object>();
    protected override OrderLine Make(MainModel its, object key) => new TrayLine(its, (TrayItem)key);
    protected override bool IsOriginal(MainModel its) => OwnOrder<TrayItem>.IsOriginal(its.Settings.TrayMenuOrder);
    protected override void PutBack(MainModel its) => its.PutBackTrayMenu();
}

/// <summary>Chooses what the menu of the icon by the clock has. Every change is saved as it is made. It has no names of accounts.</summary>
internal partial class TrayMenuDialog : Window, IWritesNames
{
    public TrayMenuDialog(MainModel model)
    {
        InitializeComponent();
        Root.LayoutTransform = new ScaleTransform(TextSize.Scale, TextSize.Scale);
        OpenDialogs.Fit(this, 480);
        MaxHeight = SystemParameters.WorkArea.Height;
        DataContext = model;
    }
}
