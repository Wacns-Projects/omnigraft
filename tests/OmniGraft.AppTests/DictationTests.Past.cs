using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

public sealed partial class DictationTests
{
    /// In memory, and it can fail.
    private sealed class FakePast : IPastDictations
    {
        public readonly List<PastDictation> All = [];
        public Exception? Problem;
        public int Trims;
        public (IReadOnlyList<PastDictation> Dictations, bool Whole) Load(DateTimeOffset now, int days) => Problem is null ? ([.. All.Where(d => !PastDictations.IsOld(d, now, days))], true) : throw Problem;
        public void Add(PastDictation dictation, DateTimeOffset now, int days) { if (Problem is not null) throw Problem; All.Add(dictation); }
        public void Trim(DateTimeOffset now, int days) { Trims++; if (Problem is not null) throw Problem; All.RemoveAll(d => PastDictations.IsOld(d, now, days)); }
        public void Remove(IReadOnlySet<Guid> ids) => All.RemoveAll(d => ids.Contains(d.Id));
    }

    private static readonly DateTimeOffset Today = new(2026, 12, 29, 12, 0, 0, TimeSpan.Zero);
    private readonly FakePast past = new();
    private bool mayKeep = true, mayTrim = true;
    private string[] Kept => [.. past.All.Select(d => d.Text)];

    [Fact]
    public async Task Words_are_made_the_persons_own_before_they_are_typed()
    {
        (settings.Tidy, settings.Names, settings.Shortcuts) = (true, "OmniGraft", "my address = 12 example street");
        recogniser.Says = _ => Task.FromResult(" Um, omni graft is at my address.");
        var made = await Hold();
        Assert.Equal("OmniGraft is at 12 example street. ", desk.Typed);
        // Nothing but a sound is nothing to type.
        recogniser.Says = _ => Task.FromResult(" Um.");
        desk.Typed = "";
        await Hold(made);
        Assert.Equal(("", "No words were recognised."), (desk.Typed, made.Message));
        // A change counts for the next one.
        made.Shortcuts = "hello = Good morning";
        made.Tidies = false;
        recogniser.Says = _ => Task.FromResult(" Um, hello.");
        await Hold(made);
        Assert.Equal("Um, Good morning. ", desk.Typed);
        made.Shortcuts = "hello";
        Assert.Equal("Line 1 isn’t used. It needs words on both sides of the = sign.", made.ShortcutsProblem);
        made.Tried = "omni graft";
        Assert.Equal("Typed as: OmniGraft", made.TriedAs);
    }

    [Fact]
    public async Task Nothing_is_kept_until_the_person_wants_it()
    {
        var made = await Hold();
        Assert.Equal(("Send me the notes. ", false), (desk.Typed, made.KeepsPast));
        Assert.Empty(past.All);
        made.KeepsPast = true;
        await Hold(made);
        Assert.Equal(("Send me the notes.", Today, 1.0), Assert.Single(past.All) is var one ? (one.Text, one.At, one.Seconds) : default);
        mayKeep = false;
        await Hold(made);
        Assert.Single(past.All);
        (mayKeep, made.KeepsPast) = (true, false);
        await Hold(made);
        Assert.Single(past.All);
    }

    [Theory]
    // The box is one for a password, or its program doesn't say.
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task What_may_be_a_password_is_never_kept(bool isPassword, bool isSilent)
    {
        settings.KeepPast = true;
        (desk.Password, desk.Silent) = (isPassword, isSilent);
        await Hold();
        Assert.Empty(past.All);
        // One that says it later than at the start.
        (desk.Password, desk.Silent) = (false, false);
        var asked = 0;
        desk.Asked = () => { if (++asked == 2) (desk.Password, desk.Silent) = (isPassword, isSilent); };
        await Hold();
        Assert.Empty(past.All);
        // And in the middle of the words.
        (desk.Password, desk.Silent, asked) = (false, false, 0);
        desk.Asked = null;
        recogniser.Says = _ => Task.FromResult(new string('a', 100));
        desk.Sent = _ => (desk.Password, desk.Silent) = (isPassword, isSilent);
        await Hold();
        Assert.Empty(past.All);
        // Or only at the start, as when somebody went from there to another box.
        (desk.Sent, desk.Password, desk.Silent) = (null, isPassword, isSilent);
        desk.Asked = () => { if (++asked == 2) (desk.Password, desk.Silent) = (false, false); };
        await Hold();
        Assert.Empty(past.All);
    }

    [Fact]
    public async Task Words_that_werent_typed_are_kept_only_when_the_box_was_known()
    {
        settings.KeepPast = true;
        look = n => { if (n == 10) { desk.Down.Clear(); desk.Place = new(5, 6); } };
        await Hold();
        Assert.Equal(["Send me the notes."], Kept);
        desk.Place = new(1, 2);
        desk.WholeWindow = true;
        await Hold();
        Assert.Single(past.All);
        // Cancelled.
        look = n => { if (n == 5) desk.PressEscape(); };
        desk.WholeWindow = false;
        await Hold();
        Assert.Single(past.All);
    }

    [Fact]
    public async Task Words_are_typed_also_when_they_cant_be_kept()
    {
        (settings.KeepPast, past.Problem) = (true, new IOException("secret"));
        var made = await Hold();
        Assert.Equal(("Send me the notes. ", DictationStage.Idle), (desk.Typed, made.Stage));
        Assert.StartsWith("The last dictation couldn’t be kept.", made.PastProblem);
        past.Problem = null;
        await Hold(made);
        Assert.Equal("", made.PastProblem);
    }

    [Fact]
    public async Task Old_ones_go_also_when_no_more_are_kept_and_a_shorter_time_asks_first()
    {
        PastDictation Old(int days) => new(Guid.NewGuid(), Today.AddDays(-days), $"{days}", 1);
        past.All.AddRange([Old(40), Old(10), Old(1)]);
        var made = Make();
        mayTrim = false;
        await made.TrimPastAsync();
        Assert.Equal(0, past.Trims);
        mayTrim = true;
        await made.TrimPastAsync();
        Assert.Equal(["10", "1"], Kept);
        var asked = new List<string>();
        await made.ChooseDaysAsync(7, q => { asked.Add(q); return false; });
        Assert.Equal((30, 2), (made.PastDays, past.All.Count));
        Assert.Equal("Keep dictations for 7 days?\n\n1 of them is older and is deleted now. This can’t be undone.", Assert.Single(asked));
        await made.ChooseDaysAsync(7, _ => true);
        Assert.Equal((7, 1), (made.PastDays, past.All.Count));
        // Longer, or with nothing to delete, there is no question.
        await made.ChooseDaysAsync(90, _ => throw new InvalidOperationException());
        await made.ChooseDaysAsync(7, _ => throw new InvalidOperationException());
        Assert.Equal(7, made.PastDays);
        past.Problem = new IOException("secret");
        await made.ChooseDaysAsync(30, _ => true);
        await made.ChooseDaysAsync(7, _ => true);
        Assert.Equal(30, made.PastDays);
        Assert.StartsWith("The past dictations couldn’t be read.", made.PastProblem);
    }

    [Fact]
    public async Task One_is_copied_again()
    {
        var made = Make();
        var one = new PastDictation(Guid.NewGuid(), Today, "Again.", 1);
        Assert.Equal(("Copied.", "Again."), (made.CopyPast(one), desk.Clipboard));
        desk.ClipboardBusy = true;
        Assert.Equal("Another program is using the clipboard. Try again.", made.CopyPast(one));
        await Task.CompletedTask;
    }

    [Fact]
    public void Damaged_choices_are_put_right()
    {
        var its = DictationSettings.Checked(new() { Names = null!, Shortcuts = new string('a', 20_000), PastDays = -1 });
        Assert.Equal(("", OwnWords.Longest, 30, false, false), (its.Names, its.Shortcuts.Length, its.PastDays, its.KeepPast, its.Tidy));
    }
}
