using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;
using Settings = OmniGraft.App.Settings;

namespace OmniGraft.AppTests;

/// What a failed save, a quit at the wrong moment, a wrong clock or a hostile file must not do.
public sealed partial class SyncTests
{
    private static JsonObject Entry(JsonNode? value, long at, string? by = null) => new() { ["value"] = value, ["at"] = at, ["by"] = by ?? Other, ["over"] = new JsonObject() };
    private static string With(params (string Property, JsonObject Entry)[] all) => new JsonObject
    {
        ["format"] = SyncFiles.Format, ["version"] = 1, ["mark"] = new string('c', 32), ["settings"] = new JsonObject(all.Select(a => KeyValuePair.Create(a.Property, (JsonNode?)a.Entry))),
    }.ToJsonString();

    [Fact]
    public async Task The_look_before_names_what_stays_here()
    {
        a.Settings.Limits = [new(Provider.Claude, "Weekly", "We\u200Fek")];
        a.Settings.Theme = Theme.Dark;
        var look = await a.Its.LookAtAsync(cloud, Usual);
        Assert.Equal(["Theme"], look.Sent);
        Assert.Contains("“Limits in the list” stays on this PC", look.Note);
    }

    // Whose change it is, and when

    /// The settings in use, saved into a folder as on a person's PC, with the note beside them.
    private (MainModel Model, FakeBackend Backend, SyncFiles Note) Opened(PC pc)
    {
        File.WriteAllText(Settings.PathIn(pc.Root), pc.Disk);
        var backend = new FakeBackend { SettingsIn = pc.Root, Sync = pc.Files };
        return (new MainModel(backend, () => pc.Now), backend, pc.Files);
    }

    [Fact]
    public async Task The_app_takes_all_of_it_or_nothing_and_notes_a_change_before_it_ends()
    {
        await Both();
        await a.Set(s => (s.Theme, s.Rings) = (Theme.Dark, true));
        var (model, backend, note) = Opened(b);
        backend.SettingsProblem = new IOException("held");
        await model.Sync.LookAsync();
        Assert.Equal((Theme.System, false), (model.Settings.Theme, model.Settings.Rings));
        Assert.Contains("couldn’t be saved", model.Sync.State);
        backend.SettingsProblem = null;
        await model.Sync.LookAsync();
        Assert.Equal((Theme.Dark, true, 2), (model.Settings.Theme, model.Settings.Rings, model.Sync.Back().Count));
        Assert.Equal(Theme.Dark, Settings.Load(b.Root).Theme);

        b.Now = b.Now.AddHours(1);
        model.Theme = Theme.Light;
        model.Quit();
        Assert.Equal((b.Now.ToUnixTimeMilliseconds(), note.Load().Id), (note.Load().Entries["Theme"].At, note.Load().Entries["Theme"].By));
        // What came is nobody's change here.
        Assert.NotEqual(note.Load().Id, note.Load().Entries["Rings"].By);
    }

    [Fact]
    public async Task What_could_not_be_saved_here_is_taken_back_and_reverts_no_other_PC()
    {
        await Both();
        await a.Set(s => s.Theme = Theme.Dark);
        b.SavesNothing = true;
        await b.Its.LookAsync();
        b.Now = b.Now.AddMinutes(1);
        await b.Its.LookAsync();
        Assert.Contains("couldn’t be saved", b.Its.State);
        b.SavesNothing = false;
        b.Restart();
        await Round();
        Assert.Equal((Theme.Dark, Theme.Dark), (a.Settings.Theme, b.Settings.Theme));
        Assert.Equal("Theme", Assert.Single(b.Its.Back()).Property);
        Assert.Empty(a.Told.Concat(b.Told));
    }

    [Fact]
    public async Task Settings_without_the_note_about_them_do_not_count_either()
    {
        await Both();
        await a.Set(s => s.Theme = Theme.Dark);
        b.Slips.SavesNoNote = true;
        await b.Its.LookAsync();
        Assert.Equal(Theme.System, b.Settings.Theme);
        b.Slips.SavesNoNote = false;
        b.Restart();
        await Round();
        Assert.Equal((Theme.Dark, Theme.Dark), (a.Settings.Theme, b.Settings.Theme));
        Assert.Equal("Theme", Assert.Single(b.Its.Back()).Property);
        Assert.Empty(a.Told.Concat(b.Told));
    }

    [Fact]
    public async Task A_change_counts_from_when_it_was_made_also_when_OmniGraft_ends_right_after()
    {
        await Both();
        a.Choose(s => s.Theme = Theme.Dark);
        a.Restart();
        b.Now = a.Now.AddHours(1);
        await b.Set(s => s.Theme = Theme.Light);
        a.Now = a.Now.AddHours(14);
        await Round();
        Assert.Equal((Theme.Light, Theme.Light), (a.Settings.Theme, b.Settings.Theme));
        Assert.Single(a.Told);
        Assert.Empty(b.Told);
    }

    [Fact]
    public async Task A_change_that_only_the_note_has_is_not_lost()
    {
        await Both();
        a.SavesNothing = true;
        a.Choose(s => s.Theme = Theme.Dark);
        a.SavesNothing = false;
        a.Restart();
        await Round();
        Assert.Equal((Theme.Dark, Theme.Dark), (a.Settings.Theme, b.Settings.Theme));
    }

    [Fact]
    public async Task What_the_command_changed_while_no_window_ran_counts_from_then()
    {
        await Both();
        var own = JsonNode.Parse(a.Disk)!.AsObject();
        (own["Theme"], own["MadeByCommand"]) = ("Dark", new JsonObject { ["Theme"] = At(2) });
        a.Disk = own.ToJsonString();
        b.Now = b.Now.AddHours(1);
        await b.Set(s => s.Theme = Theme.Light);
        a.Now = b.Now.AddHours(5);
        a.Restart();
        await Round();
        Assert.Equal((Theme.Dark, Theme.Dark), (a.Settings.Theme, b.Settings.Theme));
        Assert.Equal(At(2), a.Files.Load().Entries["Theme"].At);
        Assert.Empty(a.Settings.MadeByCommand);
    }

    [Fact]
    public async Task Another_value_that_nobody_chose_is_no_change_and_can_be_put_back()
    {
        await Both();
        await a.Set(s => s.Theme = Theme.Dark);
        await Round();
        // As when a file from last week was copied over it.
        b.Disk = new Settings { Theme = Theme.Light }.ToJson().ToJsonString();
        b.Restart();
        await Round();
        Assert.Equal((Theme.Dark, Theme.Dark), (a.Settings.Theme, b.Settings.Theme));
        Assert.Contains("Theme", Assert.Single(b.Told));
        await b.Its.PutBackAsync(["Theme"]);
        await Round();
        Assert.Equal((Theme.Light, Theme.Light), (a.Settings.Theme, b.Settings.Theme));
    }

    [Fact]
    public async Task An_app_that_OmniGraft_got_since_makes_no_order_a_change()
    {
        await Both();
        // This PC's note is from before the last app.
        void Older(string file)
        {
            var its = JsonNode.Parse(File.ReadAllText(file))!;
            var value = its["Entries"]!["AppOrder"]!["Value"]!.AsArray();
            value.Remove(value.Single(v => v!.GetValue<string>() == nameof(Provider.Grok)));
            File.WriteAllText(file, its.ToJsonString());
        }
        Older(Path.Combine(a.Root, SyncFiles.OwnName));
        await b.Set(s => s.AppOrder.Reverse());
        a.Now = b.Now.AddDays(1);
        a.Restart();
        await Round();
        var order = Enum.GetValues<Provider>().Reverse();
        Assert.Equal(order, b.Settings.AppOrder);
        Assert.Equal(order, a.Settings.AppOrder);
        Assert.Empty(a.Told.Concat(b.Told));

        // And one that was chosen stays the one of that day.
        await a.Set(s => s.AppOrder = [Provider.Kimi, Provider.Claude, Provider.ChatGpt, Provider.Antigravity, Provider.Grok]);
        var at = a.Files.Load().Entries["AppOrder"].At;
        Older(Path.Combine(a.Root, SyncFiles.OwnName));
        a.Restart();
        await Round();
        Assert.Equal(at, a.Files.Load().Entries["AppOrder"].At);
        Assert.Equal(Provider.Kimi, b.Settings.AppOrder[0]);
    }

    [Fact]
    public async Task A_button_that_puts_several_choices_back_is_a_change_and_no_reset()
    {
        await Both();
        await a.Set(s => (s.Scheme, s.OwnPage, s.OwnAccent) = (Enum.GetValues<Scheme>().Last(), "#102030", "#405060"));
        await Round();
        await a.Set(s => (s.Scheme, s.OwnPage, s.OwnAccent) = (Scheme.Original, "", ""));
        await Round();
        Assert.All(new[] { a, b }, pc => Assert.Equal((true, Scheme.Original, ""), (pc.Its.IsOn, pc.Settings.Scheme, pc.Settings.OwnPage)));
    }

    [Fact]
    public async Task A_double_change_is_told_once()
    {
        await Both();
        await a.Set(s => s.AlertBelow = 20);
        b.Choose(s => s.AlertBelow = 5);
        b.Now = a.Now.AddMinutes(10);
        await b.Set(s => s.AlertBelow = 0);
        await Round();
        Assert.Single(a.Told);
        await b.Set(s => s.Rings = !s.Rings);
        await b.Set(s => s.AlertBelow = 5);
        await Round();
        await b.Set(s => s.AlertBelow = 10);
        await Round();
        Assert.Equal((10, 1), (a.Settings.AlertBelow, a.Told.Count));
    }

    [Fact]
    public async Task A_change_that_a_third_PC_did_not_know_of_is_told()
    {
        await Both();
        // Three changes, and only the last two knew of each other.
        await a.Set(s => s.AlertBelow = 20);
        Put(Other, With(("AlertBelow", new() { ["value"] = 5, ["at"] = At(9), ["by"] = Other, ["over"] = new JsonObject { [new string('d', 32)] = At(8) } })));
        await a.Its.LookAsync();
        Assert.Equal(5, a.Settings.AlertBelow);
        Assert.Single(a.Told);
    }

    [Fact]
    public async Task A_change_is_told_as_lost_also_when_the_clock_was_set_in_between()
    {
        await Both();
        await a.Set(s => s.AlertBelow = 20);
        await Round();
        await b.Set(s => s.AlertBelow = 5);
        var right = a.Now;
        a.Now = a.Now.AddDays(-9);
        a.Choose(s => s.AlertBelow = 0);
        await a.Its.LookAsync();
        Assert.Empty(a.Told);
        a.Now = right.AddHours(1);
        await a.Its.LookAsync();
        Assert.Equal((5, 1), (a.Settings.AlertBelow, a.Told.Count));
    }

    [Fact]
    public async Task What_came_from_another_PC_is_no_own_change_after_a_wrong_clock_either()
    {
        await Both();
        await a.Set(s => s.AlertBelow = 20);
        await Round();
        var right = b.Now;
        b.Now = right.AddDays(-9);
        await b.Its.LookAsync();
        b.Now = right;
        await a.Set(s => s.AlertBelow = 5);
        await Round();
        Assert.Equal((5, 5), (a.Settings.AlertBelow, b.Settings.AlertBelow));
        Assert.Empty(a.Told.Concat(b.Told));
        Assert.False(Assert.Single(b.Its.Back()).Both);
    }

    [Fact]
    public async Task A_first_change_that_could_not_be_noted_gives_way_with_a_word()
    {
        await Both();
        b.Slips.SavesNoNote = true;
        b.Choose(s => s.Theme = Theme.Light);
        b.Slips.SavesNoNote = false;
        await a.Set(s => s.Theme = Theme.Dark);
        b.Restart();
        await Round();
        Assert.Equal((Theme.Dark, Theme.Dark), (a.Settings.Theme, b.Settings.Theme));
        Assert.Contains("Theme", Assert.Single(b.Told));
        Assert.Equal("Theme", Assert.Single(b.Its.Back()).Property);
    }

    [Theory]
    [InlineData("held")]
    [InlineData("damaged")]
    [InlineData("missing")]
    public async Task A_change_while_the_settings_could_not_be_read_is_added_to_the_own_ones(string what)
    {
        await Both();
        await a.Set(s => { s.HiddenPages = ["Usage", "Chats"]; s.Limits = [new(Provider.Claude, "Weekly", "Week")]; });
        await Round();
        a.RestartWithout(what);
        a.Choose(s => { s.HiddenPages.Add("Agents"); s.Limits.Add(new(Provider.Claude, "5-hour", "Hours")); });
        a.Restart();
        await Round();
        foreach (var pc in new[] { a, b })
        {
            Assert.Equal(["Usage", "Chats", "Agents"], pc.Settings.HiddenPages);
            Assert.Equal(["Week", "Hours"], pc.Settings.Limits.Select(l => l.Label));
        }
        Assert.Empty(b.Told);
        // Only a file that was lost differs without a change.
        if (what == "held") Assert.Empty(a.Told);
    }

    [Fact]
    public async Task A_change_of_a_list_that_waits_to_join_is_noted_with_the_own_ones_at_the_next_start()
    {
        await Both(["limits"]);
        await a.Set(s => s.HiddenPages = ["Usage"]);
        Put(new('d', 32), "{");
        await a.Its.TurnOnAsync(cloud, ["limits", "lists"]);
        a.RestartWithout("held");
        a.Choose(s => s.HiddenPages.Add("Agents"));
        Assert.False(a.Files.Load().Entries.ContainsKey("HiddenPages"));
        a.Restart();
        File.Delete(Path.Combine(Files, $"pc-{new string('d', 32)}.json"));
        await b.Its.TurnOnAsync(cloud, ["limits", "lists"]);
        await Round();
        Assert.Equal(["Usage", "Agents"], a.Settings.HiddenPages);
        Assert.Equal(["Usage", "Agents"], b.Settings.HiddenPages);
    }

    [Fact]
    public async Task A_change_by_the_command_counts_once()
    {
        await Both();
        a.Command("Theme", "Dark");
        await Round();
        Assert.Equal(Theme.Dark, b.Settings.Theme);
        a.SavesNothing = true;
        a.Choose(s => s.Theme = Theme.Light);
        a.SavesNothing = false;
        a.Restart();
        await Round();
        Assert.Equal((Theme.Light, Theme.Light), (a.Settings.Theme, b.Settings.Theme));
        a.Now = a.Now.AddHours(1);
        a.Command("Theme", "Dark");
        await Round();
        Assert.Equal((Theme.Dark, Theme.Dark), (a.Settings.Theme, b.Settings.Theme));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_choice_that_stays_here_for_a_while_goes_on_knowing_what_came_before(bool isPicture)
    {
        await Both();
        await b.Set(s => (s.WindowBack, s.LimitSound) = (WindowBack.Solid, "tada.wav"));
        await Round();
        Assert.Equal((WindowBack.Solid, "tada.wav"), (a.Settings.WindowBack, a.Settings.LimitSound));
        await a.Set(s => { if (isPicture) s.WindowBack = WindowBack.Picture; else (s.LimitSound, s.LimitSoundFile) = (WindowsSounds.Own, @"C:\Sounds\a.wav"); });
        await Round();
        await a.Set(s => { if (isPicture) s.WindowBack = WindowBack.Windows; else s.LimitSound = "chord.wav"; });
        await Round();
        Assert.Equal(isPicture ? (WindowBack.Windows, "tada.wav") : (WindowBack.Solid, "chord.wav"), (b.Settings.WindowBack, b.Settings.LimitSound));
        Assert.Empty(a.Told.Concat(b.Told));
        Assert.DoesNotContain(b.Its.Back(), k => k.Both);
    }

    [Fact]
    public async Task A_choice_after_an_own_file_that_could_not_be_saved_stands_again_with_a_word()
    {
        await Both();
        await a.Set(s => (s.LimitSound, s.LimitSoundFile, s.WindowBack) = (WindowsSounds.Own, @"C:\Sounds\a.wav", WindowBack.Picture));
        a.SavesNothing = true;
        a.Choose(s => (s.LimitSound, s.WindowBack) = ("tada.wav", WindowBack.Solid));
        a.SavesNothing = false;
        a.Restart();
        await Round();
        foreach (var pc in new[] { a, b }) Assert.Equal(("tada.wav", WindowBack.Solid), (pc.Settings.LimitSound, pc.Settings.WindowBack));
        Assert.Contains("differed here", Assert.Single(a.Told));
        Assert.Empty(b.Told);
    }

    // The way back

    [Theory]
    [InlineData("off", false)]
    [InlineData("off", true)]
    [InlineData("group", false)]
    [InlineData("folder", true)]
    public async Task What_was_here_just_before_joining_again_can_be_put_back(string how, bool isAsAtFirst)
    {
        await Both();
        await b.Set(s => s.Theme = Theme.Light);
        await Round();
        await a.Set(s => s.Theme = Theme.Dark);
        await Round();
        Assert.Equal(Theme.Dark, b.Settings.Theme);
        if (how == "off") b.Its.TurnOff();
        else await b.Its.TurnOnAsync(how == "group" ? cloud : Directory.CreateDirectory(Path.Combine(root, "cloud2")).FullName, ["limits"]);
        b.Choose(s => s.Theme = Theme.System);
        // Also when what comes now is what stood here before the first time.
        if (isAsAtFirst) await a.Set(s => s.Theme = Theme.Light);
        await b.Its.TurnOnAsync(cloud, Usual);
        Assert.Equal(isAsAtFirst ? Theme.Light : Theme.Dark, b.Settings.Theme);
        await b.Its.PutBackAsync(["Theme"]);
        Assert.Equal(Theme.System, b.Settings.Theme);
    }

    [Fact]
    public async Task The_way_back_stays_whatever_is_turned_off_left_out_or_chosen_anew()
    {
        await Both();
        await a.Set(s => (s.Theme, s.Rings) = (Theme.Dark, true));
        await Round();
        await b.Its.TurnOnAsync(cloud, ["limits"]);
        Assert.Equal(2, b.Its.Back().Count);
        await b.Its.TurnOnAsync(Directory.CreateDirectory(Path.Combine(root, "cloud2")).FullName, ["limits"]);
        Assert.Equal(2, b.Its.Back().Count);
        b.Its.TurnOff();
        Assert.Equal(2, b.Its.Back().Count);
        await b.Its.RemoveAsync();
        b.Restart();
        Assert.Equal(2, b.Its.Back().Count);
        await b.Its.PutBackAsync(["Theme"]);
        Assert.Equal((Theme.System, true, false), (b.Settings.Theme, b.Settings.Rings, b.Its.IsOn));
        Assert.Equal("Rings", Assert.Single(b.Its.Back()).Property);
        await Round();
        Assert.Equal(Theme.Dark, a.Settings.Theme);
        // Not for ever either.
        for (var day = 0; day < 31; day++) { b.Now = b.Now.AddDays(1); await b.Its.LookAsync(); }
        Assert.False(b.Its.HasBack);
    }

    [Fact]
    public async Task A_way_back_that_cannot_be_saved_puts_nothing_back()
    {
        await Both();
        await a.Set(s => s.Theme = Theme.Dark);
        await Round();
        b.SavesNothing = true;
        await b.Its.PutBackAsync(["Theme"]);
        Assert.Contains("nothing was put back", b.Its.State);
        Assert.Equal(Theme.Dark, b.Settings.Theme);
        b.SavesNothing = false;
        b.Slips.SavesNoNote = true;
        await b.Its.PutBackAsync(["Theme"]);
        Assert.Equal(Theme.Dark, b.Settings.Theme);
        b.Slips.SavesNoNote = false;
        b.Restart();
        await Round();
        Assert.Equal((Theme.Dark, Theme.Dark, true), (a.Settings.Theme, b.Settings.Theme, b.Its.HasBack));
    }

    [Fact]
    public async Task A_clock_that_is_set_right_leaves_the_way_back()
    {
        await Both();
        await a.Set(s => s.Theme = Theme.Dark);
        await Round();
        Assert.True(b.Its.HasBack);
        b.Now = b.Now.AddDays(400);
        await b.Its.LookAsync();
        Assert.True(b.Its.HasBack);
        b.Now = b.Now.AddDays(-400);
        await b.Its.LookAsync();
        Assert.True(b.Its.HasBack);
    }

    // Files of others

    [Theory]
    [InlineData("{", "damaged")]
    [InlineData("", "newer")]
    public async Task A_PC_joins_only_when_every_file_can_be_read_or_the_person_goes_on_without(string text, string says)
    {
        a.Settings.Theme = Theme.Light;
        text = text.Length > 0 ? text : Written("Theme", "Dark", version: 2);
        Put(Other, text);
        var look = await a.Its.LookAtAsync(cloud, Usual);
        Assert.Contains(says, look.Problem);
        Assert.Equal([Other], look.Blocked);
        // It got like this after the look.
        await a.Its.TurnOnAsync(cloud, Usual);
        Assert.Single(All);
        Assert.Contains("go on without", a.Its.State);
        Put(Other, Written("Theme", "Dark"));
        await a.Its.LookAsync();
        Assert.Equal((Theme.Dark, 2), (a.Settings.Theme, All.Length));

        // Another one goes on without.
        Put(Other, text);
        File.Delete(a.File);
        b.Settings.Rings = true;
        var agreed = await b.Its.LookAtAsync(cloud, Usual, [Other]);
        Assert.Equal(("", 0), (agreed.Problem, agreed.Blocked.Count));
        await b.Its.TurnOnAsync(cloud, Usual, [Other]);
        Assert.Contains("Rings", File.ReadAllText(b.File));
        // A group that is added later asks again once the file was whole meanwhile.
        Put(Other, Written("Theme", "Dark"));
        await b.Its.LookAsync();
        Put(Other, text);
        Assert.Equal([Other], (await b.Its.LookAtAsync(cloud, [.. Usual, "pc"])).Blocked);
        Assert.Equal("", (await b.Its.LookAtAsync(cloud, Usual)).Problem);
    }

    [Fact]
    public async Task One_wrong_value_costs_only_itself()
    {
        await a.Its.TurnOnAsync(cloud, Usual);
        var text = With(("Theme", Entry("HALF", At(-1))), ("AmberBelow", Entry(7654321, At(-1))), ("Layout", Entry(null, At(-1))), ("Rings", Entry(true, At(-1))), ("Sort", new JsonObject { ["value"] = 1 }));
        Put(Other, text.Replace("HALF", @"\ud800").Replace("7654321", "1e99999999999"));
        await a.Set(s => s.RedBelow = 5);
        Assert.Equal((Theme.System, true, 30), (a.Settings.Theme, a.Settings.Rings, a.Settings.AmberBelow));
        Assert.Contains("RedBelow", File.ReadAllText(a.File));
        Assert.Contains("1 other PC", a.Its.State);
    }

    [Theory]
    [InlineData(32_503_680_000_000)]
    [InlineData(long.MaxValue - 1)]
    [InlineData(1_830_000_000_000)]
    public async Task No_time_pins_a_setting(long at)
    {
        await Both();
        Put(Other, With(("AlertBelow", Entry(0, at)), ("Rings", Entry(true, At(-1)))));
        await Round();
        Assert.Equal((10, true), (a.Settings.AlertBelow, a.Settings.Rings));
        Assert.Contains("still to come", a.Its.State);
        await a.Set(s => s.AlertBelow = 20);
        await Round();
        Assert.Equal((20, 20), (a.Settings.AlertBelow, b.Settings.AlertBelow));
        Assert.DoesNotContain($"{at}", File.ReadAllText(a.File) + File.ReadAllText(b.File));
    }

    [Fact]
    public async Task Changes_of_a_PC_whose_clock_was_far_ahead_count_once_it_is_right()
    {
        await Both();
        b.Now = start.AddDays(400);
        await b.Set(s => s.Theme = Theme.Light);
        await a.Its.LookAsync();
        Assert.Equal(Theme.System, a.Settings.Theme);
        Assert.Contains("clock", a.Its.State);
        b.Now = start.AddHours(1);
        await Round();
        Assert.Equal((Theme.Light, Theme.Light), (a.Settings.Theme, b.Settings.Theme));
        await a.Set(s => s.Theme = Theme.Dark);
        await Round();
        Assert.Equal((Theme.Dark, Theme.Dark), (a.Settings.Theme, b.Settings.Theme));
        Assert.DoesNotContain("clock", a.Its.State);
    }

    [Fact]
    public async Task With_a_clock_from_before_OmniGraft_could_do_this_nothing_is_exchanged()
    {
        await Both();
        await a.Set(s => s.Theme = Theme.Dark);
        b.Now = new(2020, 1, 1, 0, 0, 0, TimeSpan.Zero);
        await b.Set(s => s.Rings = true);
        Assert.Equal(Theme.System, b.Settings.Theme);
        Assert.Contains("clock of this PC is wrong", b.Its.State);
        b.Now = a.Now;
        await Round();
        Assert.All(new[] { a, b }, pc => Assert.Equal((Theme.Dark, true), (pc.Settings.Theme, pc.Settings.Rings)));
    }

    [Fact]
    public async Task A_long_list_goes_along_and_one_that_is_too_long_is_named_and_stays()
    {
        await Both();
        List<LimitChoice> Many(int count) => [.. Enumerable.Range(0, count).Select(i => new LimitChoice(Provider.Claude, $"Sonnet weekly limit number {i}", $"Größe für später {i}"))];
        await a.Set(s => s.Limits = Many(60));
        await Round();
        Assert.Equal(60, b.Settings.Limits.Count);
        await a.Set(s => (s.Limits, s.Rings) = (Many(301), !s.Rings));
        await Round();
        Assert.Equal((60, 301), (b.Settings.Limits.Count, a.Settings.Limits.Count));
        Assert.Equal(a.Settings.Rings, b.Settings.Rings);
        Assert.Contains("“Limits in the list” stays on this PC", a.Its.State);
        var before = File.ReadAllText(a.File);
        await Round();
        Assert.Equal(before, File.ReadAllText(a.File));
    }

    [Theory]
    [InlineData("5-hour. Your sign-in has expired")]
    [InlineData("a\nb")]
    [InlineData("a\u202Eb")]
    [InlineData("a\u2066b")]
    public async Task A_name_that_nobody_could_type_does_not_come(string label)
    {
        await a.Its.TurnOnAsync(cloud, Usual);
        JsonArray Limit(string name, string shown) => new(new JsonObject { ["App"] = "Claude", ["Name"] = name, ["Label"] = shown, ["Hidden"] = false, ["Pinned"] = false });
        foreach (var limit in new[] { Limit("5h", label), Limit(new('x', 101), "a") })
        {
            Put(Other, With(("Limits", Entry(limit, At(-1)))));
            await a.Its.LookAsync();
            Assert.Empty(a.Settings.Limits);
        }
        Put(Other, With(("Limits", Entry(Limit("5h", "Short 🙂"), At(-1)))));
        await a.Its.LookAsync();
        Assert.Equal("Short 🙂", Assert.Single(a.Settings.Limits).Label);
    }

    // Told less

    [Fact]
    public async Task Muted_apps_and_quiet_hours_come_only_when_asked_for_and_then_it_says_so()
    {
        foreach (var name in new[] { "MutedApps", "QuietAtNight", "QuietFrom", "QuietTo", "MuteSounds" }) Assert.DoesNotContain(name, SyncGroups.Of(Usual));
        await a.Its.TurnOnAsync(cloud, Usual);
        var quiet = With(("MutedApps", Entry(new JsonArray("Claude"), At(-1))), ("QuietAtNight", Entry(true, At(-1))), ("AlertWhenUsedUp", Entry(false, At(-1))));
        var look = await b.Its.LookAtAsync(cloud, [.. Usual, "quiet"]);
        Assert.Empty(look.Fewer);
        Put(Other, quiet);
        look = await b.Its.LookAtAsync(cloud, [.. Usual, "quiet"]);
        Assert.Equal(["Tell me when a limit is used up", "Apps without notifications", "Hold notifications back in quiet hours"], look.Fewer);
        await a.Its.LookAsync();
        Assert.Equal((0, false), (a.Settings.MutedApps.Count, a.Settings.QuietAtNight));
        Assert.Empty(a.Told);
        Assert.False(a.Settings.AlertWhenUsedUp);

        // Later ones too.
        File.Delete(Path.Combine(Files, $"pc-{Other}.json"));
        await b.Its.TurnOnAsync(cloud, ["quiet"]);
        Put(Other, With(("MuteSounds", Entry(true, At(1)))));
        await b.Its.LookAsync();
        Assert.True(b.Settings.MuteSounds);
        Assert.Contains("told less", Assert.Single(b.Told));
    }

    [Fact]
    public async Task Hidden_apps_and_rarer_reading_also_tell_less()
    {
        Put(Other, With(("HiddenApps", Entry(new JsonArray("ChatGpt"), At(-1))), ("RefreshEvery", Entry(0, At(-1))), ("OpenOnesMoreOften", Entry(false, At(-1)))));
        string[] all = ["Apps left out of the list", "Refresh usage", "Refresh open accounts every 3 minutes"];
        Assert.Equal(all, (await a.Its.LookAtAsync(cloud, ["pc"])).Fewer);
        // Each from what it is here to what comes.
        foreach (var (here, there, isLess) in new[] { (10, 15, true), (10, 5, false), (60, Settings.WhenShown, true), (60, 0, true), (Settings.WhenShown, 0, true), (0, Settings.WhenShown, false), (0, 60, false), (Settings.WhenShown, 60, false) })
            Assert.True(isLess == SyncGroups.Fewer(new() { RefreshEvery = here }, new() { RefreshEvery = there }).Contains("Refresh usage"), $"{here} to {there}");
        Assert.Empty(SyncGroups.Fewer(new() { HiddenApps = [Provider.Kimi, Provider.Grok], OpenOnesMoreOften = false }, new() { HiddenApps = [Provider.Kimi] }));
    }

    [Fact]
    public async Task An_app_hidden_later_says_so_also_after_a_restart_until_that_is_dismissed()
    {
        Put(Other, With(("HiddenApps", Entry(new JsonArray("ChatGpt"), At(-1))), ("RefreshEvery", Entry(0, At(-1)))));
        await b.Its.TurnOnAsync(cloud, ["pc"]);
        Assert.Empty(b.Told);
        Put(Other, With(("RefreshEvery", Entry(5, At(1))), ("HiddenApps", Entry(new JsonArray("ChatGpt", "Claude"), At(1)))));
        await b.Its.LookAsync();
        Assert.Equal((5, 2), (b.Settings.RefreshEvery, b.Settings.HiddenApps.Count));
        var told = Assert.Single(b.Told);
        Assert.Contains("told less on this PC now, as another PC changed “Apps left out of the list”.", told);
        // In sync.json, as an update can restart OmniGraft before anybody has seen it.
        b.Restart();
        Assert.Contains("told less on this PC now", JsonSerializer.Serialize(b.Files.Load()));
        Assert.True(b.Its.IsOn);
        Assert.Equal(told, b.Its.Said);
        b.Its.Heard();
        b.Restart();
        Assert.Equal(("", true), (b.Its.Said, b.Its.IsOn));
        // It is nobody else's.
        Assert.DoesNotContain("told less", File.ReadAllText(b.File));
    }

    [Fact]
    public async Task A_file_that_was_written_but_not_noted_stays_this_PCs()
    {
        await Both();
        a.Slips.Written = () => a.Slips.SavesNoNote = true;
        await a.Set(s => s.Theme = Theme.Dark);
        (a.Slips.Written, a.Slips.SavesNoNote) = (null, false);
        a.Restart();
        a.Slips.WritesNothing = true;
        await a.Set(s => s.Rings = !s.Rings);
        a.Slips.WritesNothing = false;
        await Round();
        Assert.Equal(2, All.Length);
        Assert.Contains("1 other PC", b.Its.State);
    }
}
