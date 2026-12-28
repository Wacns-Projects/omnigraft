using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>One page of the menu.</summary>
internal sealed class PageLine(MainModel model, Place page) : OrderLine
{
    public Place Page => page;
    public override object Key => page;
    public override string Label => MenuPages.Label(page);
    public override bool Stays => MenuPages.Stays(page);
    private bool IsOff => !MenuPages.IsThere(model.Settings, page);
    /// One that is turned off with its feature isn't in the menu, whatever is chosen here.
    public override bool Shown { get => !IsOff && !MenuPages.IsHidden(model.Settings, page); set => model.ShowPage(page, value); }
    public override bool CanHide => !Stays && !IsOff;
    public override string Note => IsOff ? Phrase.Of("Turned off by Show conversations, in the category Conversations")
        : page == Place.Agents && !Shown ? Phrase.Of("While it is hidden, the menu doesn’t say how many sessions wait for you") : "";
    public override bool Move(bool up) => model.MovePage(page, up, MenuPages.Order(model.Settings));
}

/// <summary>The pages of the menu, in its order.</summary>
internal sealed class PagesBox : OrderBox
{
    protected override IEnumerable<object> Order(MainModel its) => MenuPages.Order(its.Settings).Cast<object>();
    protected override OrderLine Make(MainModel its, object key) => new PageLine(its, (Place)key);
    protected override bool IsOriginal(MainModel its) => OwnOrder<Place>.IsOriginal(its.Settings.PageOrder);
    protected override void PutBack(MainModel its) => its.PutBackPages();

    internal FoundSetting SettingOf(SettingCategory category, Place page) => new(category, "", new() { Text = MenuPages.Label(page) }, List.Items.Cast<PageLine>().First(l => l.Page == page));
}
