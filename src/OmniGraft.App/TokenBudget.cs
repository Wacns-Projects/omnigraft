using System.Globalization;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>The box for the budget of a month: what is typed in it, and what came of saving it. Used from the UI thread only.</summary>
internal sealed class TokenBudget(Func<TokenChoices> choices, Func<Func<TokenChoices, TokenChoices>, string> save) : Observable
{
    public string Label => Phrase.Of($"Bu_dget for a month, in {choices().Currency}");
    public string Name => Phrase.Of($"Budget for a month, in {choices().Currency}");
    private string typed = "", filledIn = "", answer = "";
    /// Not saved yet.
    public bool HasTyped => typed.Trim() != filledIn;
    /// What is in the box, saved or not.
    public string Text { get => typed; set { if (value == typed) return; isFromBefore = false; Set(ref typed, value); Say(""); } }
    /// Beside the button.
    public string Answer => answer;
    private void Say(string text, bool refuses = false) { (answer, isRefused) = (text, refuses); Changed(nameof(Answer)); }
    /// The amount in the box was refused, and it is still there.
    private bool isRefused;
    /// It couldn't be read before the form of numbers changed. Read in the new one it could be another number than was meant, so it waits until the person types it again.
    private bool isFromBefore;
    private void Refuse(string text) => Say((isFromBefore ? Phrase.Of($"“{text}” was typed before the form of numbers changed, so it could mean another number now. Type it again, like {Numbers.Example(80.5)}.")
        : Numbers.Read(text).Unclear is { Length: > 0 } unclear ? unclear : Phrase.Of($"“{text}” isn’t an amount. Type a number above 0, like {Numbers.Example(80.5)}.")) + " " + Phrase.Of("Nothing has changed yet."), refuses: true);

    public bool Tells
    {
        get => choices().TellBudget;
        set
        {
            if (value != choices().TellBudget) Say(save(now => now with { TellBudget = value }));
            Changed();
        }
    }

    /// What was typed and not saved yet stays.
    public void Fill()
    {
        var saved = choices().Budget is { } budget && budget.Currency == choices().Currency ? Numbers.ToType(budget.Amount) : "";
        if (typed == filledIn) typed = saved;
        filledIn = saved;
        // By chance it is what is saved.
        if (typed == filledIn && isFromBefore) { isFromBefore = false; Say(""); }
    }

    /// An empty box takes the budget away.
    public void Save()
    {
        var (text, currency) = (typed.Trim(), choices().Currency);
        // First, or a number too large for the other kind would fail.
        var amount = !isFromBefore && Wording.Number(text) is { } number && number < (double)TokenChoices.BudgetLimit ? Math.Round((decimal)number, 2, MidpointRounding.AwayFromZero) : 0;
        if (text.Length == 0 && choices().Budget is null) { Say(Phrase.Of("Type an amount first.")); return; }
        if (text.Length > 0 && !TokenChoices.FitsBudget(amount)) { Refuse(text); return; }
        var problem = save(now => now with { Budget = text.Length == 0 ? null : new(amount, currency) });
        if (problem.Length == 0) { typed = filledIn; Changed(nameof(Text)); }
        Say(problem.Length > 0 ? problem : Phrase.Of(text.Length == 0 ? "The budget is removed." : "Saved."));
    }

    /// Another form of numbers was chosen. What was typed and isn't saved yet is written in the new one too, or it would be read as another number.
    public void FormChanged()
    {
        if (form != Numbers.Of() && typed != filledIn && typed.Trim().Length > 0)
        {
            if (!isFromBefore && Numbers.Read(typed, form).Exact is { } its) typed = Numbers.ToType(its);
            else isFromBefore = true;
        }
        form = Numbers.Of();
        Fill();
        if (isFromBefore || isRefused) Refuse(typed.Trim());
    }
    /// The form that the box is written in.
    private NumberFormatInfo form = Numbers.Of();

    /// The model that owns it shows everything anew.
    public void Again() => Changed("");
}
