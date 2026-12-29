using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

/// <summary>Runs only when somebody names a speech model and a folder with speech: name.wav with 16,000 samples a second, and name.txt or name-voice.wav.</summary>
internal sealed class ByHandAttribute : FactAttribute
{
    public static string? Model => Environment.GetEnvironmentVariable("OMNIGRAFT_SPEECH_MODEL");
    public static string? Speech => Environment.GetEnvironmentVariable("OMNIGRAFT_SPEECH_FOLDER");
    public ByHandAttribute() { if (!File.Exists(Model) || !Directory.Exists(Speech)) Skip = "Needs OMNIGRAFT_SPEECH_MODEL and OMNIGRAFT_SPEECH_FOLDER."; }
}

public sealed partial class TokensWindowTests
{
    /// Says that it is a page, as browsers do, and whether it can be changed.
    private sealed class Page(bool isReadOnly) : Control
    {
        protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this, isReadOnly);
        private sealed class Peer(Page page, bool isReadOnly) : FrameworkElementAutomationPeer(page), IValueProvider
        {
            protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Document;
            public override object? GetPattern(PatternInterface pattern) => pattern == PatternInterface.Value ? this : null;
            public bool IsReadOnly => isReadOnly;
            public string Value => "https://example.com";
            public void SetValue(string value) { }
        }
    }

    /// An editor whose value can't be set from outside, though its text can be typed.
    private sealed class Editor : RichTextBox
    {
        protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);
        private sealed class Peer(Editor editor) : RichTextBoxAutomationPeer(editor), IValueProvider
        {
            public override object GetPattern(PatternInterface pattern) => pattern == PatternInterface.Value ? this : base.GetPattern(pattern);
            public bool IsReadOnly => true;
            public string Value => "";
            public void SetValue(string value) { }
        }
    }

    [Fact]
    public void Only_what_holds_no_text_is_refused() => OnWindowThread(async () =>
    {
        (string Id, FrameworkElement Part, bool Refused)[] parts =
        [
            ("text", new TextBox(), false), ("password", new PasswordBox(), false), ("editor", new RichTextBox(), false), ("closed", new Editor(), false), ("open", new Page(false), false),
            ("fixed", new TextBox { IsReadOnly = true, Text = "a" }, true), ("combo", new ComboBox { IsEditable = true }, false), ("reading", new Page(true), true), ("item", new ListBoxItem { Content = "a" }, true),
            ("branch", new TreeViewItem { Header = "b" }, true), ("button", new Button { Content = "c" }, true),
        ];
        var all = new StackPanel();
        foreach (var (id, part, _) in parts)
        {
            (part.Width, part.Height) = (100, 30);
            System.Windows.Automation.AutomationProperties.SetAutomationId(part, id);
            all.Children.Add(part is ListBoxItem ? new ListBox { Items = { part } } : part is TreeViewItem ? new TreeView { Items = { part } } : part);
        }
        var window = new Window { Content = all, Width = 300, Height = 700, Left = 0, Top = 0, ShowActivated = false };
        window.Show();
        await Idle(window);
        var handle = new WindowInteropHelper(window).Handle;
        var seen = new TaskCompletionSource<Dictionary<string, TypingBox>>();
        // Asked from another thread, as another program would be.
        new Thread(() =>
        {
            try
            {
                SetThreadDesktop(Hidden.Value);
                var root = System.Windows.Automation.AutomationElement.FromHandle(handle);
                seen.SetResult(parts.ToDictionary(p => p.Id, p => DictationDesk.LookAt(root.FindFirst(System.Windows.Automation.TreeScope.Descendants,
                    new System.Windows.Automation.PropertyCondition(System.Windows.Automation.AutomationElement.AutomationIdProperty, p.Id)))));
            }
            catch (Exception e) { seen.SetException(e); }
        }) { IsBackground = true }.Start();
        var boxes = await seen.Task.WaitAsync(TimeSpan.FromSeconds(50));
        Assert.Equal(parts.Select(p => (p.Id, p.Refused)), parts.Select(p => (p.Id, boxes[p.Id].TakesNoText)));
        Assert.Equal(["password"], boxes.Where(b => b.Value.IsPassword).Select(b => b.Key));
        window.Close();
    });

    [Fact]
    public void The_bar_of_dictation_follows_it_and_takes_no_keyboard() => OnWindowThread(async () =>
    {
        var dictation = new Dictation(new() { Language = "en" }, () => { }).Example("Send me the notes.");
        var bar = new DictationBar(dictation);
        bar.Show();
        await bar.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        Assert.False(bar.IsActive);
        Assert.NotEqual(0, GetWindowLongPtr(new WindowInteropHelper(bar).Handle, -20) & 0x08000000);
        Assert.Equal(3, SendMessage(new WindowInteropHelper(bar).Handle, 0x0021, 0, 0));
        Assert.All(Inside<Button>(bar), b => Assert.False(b.Focusable));
        Assert.Equal((Visibility.Visible, Visibility.Collapsed), (bar.WordsPart.Visibility, bar.CancelButton.Visibility));
        dictation.Close();
        Assert.Equal((DictationStage.Idle, false), (dictation.Stage, dictation.HasWords));
        bar.Close();
    });

    [Fact]
    public void The_bar_of_dictation_moves_with_the_screen_and_its_words_can_be_copied_without_a_mouse() => OnWindowThread(async () =>
    {
        var before = DictationBar.Area;
        try
        {
            DictationBar.Area = () => new(0, 0, 3840, 2100);
            var dictation = new Dictation(new() { Language = "en" }, () => { }).Example("Send me the notes.");
            var bar = new DictationBar(dictation);
            bar.Show();
            await bar.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            Assert.InRange(bar.Top, 1500, 2100);
            DictationBar.Area = () => new(0, 0, 400, 700);
            bar.Hide();
            bar.Update();
            bar.Show();
            await bar.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            Assert.InRange(bar.Top + bar.ActualHeight, 100, 700);
            Assert.InRange(bar.Left, 0, 400 - bar.ActualWidth);
            Assert.EndsWith("These are the words: Send me the notes. To copy them, open the menu of OmniGraft’s icon by the clock.", UIElementAutomationPeer.CreatePeerForElement(bar.StageText).GetName());
            bar.Close();
        }
        finally { DictationBar.Area = before; }

        var model = new MainModel(new DemoBackend());
        await model.LoadAsync();
        using var menu = new System.Windows.Forms.ContextMenuStrip();
        string[] Items()
        {
            Tray.Fill(menu.Items, model, () => { }, () => { });
            return [.. menu.Items.Cast<System.Windows.Forms.ToolStripItem>().Take(4).Select(i => i.Text ?? "")];
        }
        Assert.Equal(["Show OmniGraft", "Mini window", "Hide names and emails", ""], Items());
        var desk = new FakeDesk();
        var folder = Directory.CreateTempSubdirectory("og-speech-").FullName;
        model.Dictation.Start(desk, new FakeMicrophone(), new FakeRecogniser(), new(folder));
        await model.Dictation.Tidied;
        Directory.Delete(folder, true);
        model.Dictation.Example("Send me the notes.");
        Assert.Equal(["Show OmniGraft", "Mini window", "Hide names and emails", "Copy dictated words"], Items());
        menu.Items[3].PerformClick();
        Assert.Equal("Send me the notes.", desk.Clipboard);
        model.Dictation.ExampleLate();
        Assert.Contains("Cancel dictation", Items());
        model.Dictation.Example("Send me the notes.");
        Assert.DoesNotContain("Cancel dictation", Items());
        // The words can go while the menu is open.
        model.Dictation.Close();
        desk.Clipboard = "something else";
        menu.Items[3].PerformClick();
        Assert.Equal(("something else", DictationStage.Idle), (desk.Clipboard, model.Dictation.Stage));
    });

    /// Windows keeps the two apart: one is a key alone, the other needs two of Ctrl, Alt and Shift. With a key no keyboard has, as the PC may be in use.
    [Fact]
    public void The_key_for_dictation_and_the_shortcut_for_usage_cannot_be_the_same() => OnWindowThread(async () =>
    {
        foreach (var (name, key) in DictationSettings.Keys)
        {
            Assert.NotNull(new KeyCombination(false, false, false, key).Problem);
            Assert.Null(KeyCombination.Parse(name));
        }
        const int f24 = 0x87;
        using (var usage = new HotKey(() => { }))
        using (var dictationDesk = new DictationDesk())
        using (var another = new DictationDesk())
        {
            Assert.Null(usage.Take(new(true, true, true, f24)));
            Assert.True(dictationDesk.TakeKey(f24));
            Assert.False(another.TakeKey(f24));
        }

        var folder = Directory.CreateTempSubdirectory("og-speech-").FullName;
        var speech = SpeechModel.All[0];
        using (var file = File.Create(Path.Combine(folder, speech.File))) file.SetLength(speech.Bytes);
        var model = new MainModel(new DemoBackend());
        await model.LoadAsync();
        model.Dictation.IsSupported = () => true;
        var (desk, microphone) = (new FakeDesk(), new FakeMicrophone());
        model.Dictation.Start(desk, microphone, new FakeRecogniser(), new(folder));
        await model.Dictation.Tidied;
        model.Dictation.On = true;
        Assert.StartsWith("Ready. Hold F9", model.Dictation.State);
        model.UsageKey.Start(_ => null);
        model.UsageKey.Choose(new(true, false, true, 0x78));
        Assert.Equal("Ctrl+Shift+F9", model.UsageKey.Text);

        var box = new UsageKeyBox { DataContext = model.UsageKey };
        var window = new Window { Content = box, Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowActivated = false };
        window.Show();
        var text = (TextBox)box.FindName("KeyBox");
        void Moved(RoutedEvent what) => text.RaiseEvent(new System.Windows.Input.KeyboardFocusChangedEventArgs(System.Windows.Input.Keyboard.PrimaryDevice, 0, null, text) { RoutedEvent = what });
        var read = 0;
        void Heard(UIElement what) { if (what == box.FindName("StateText")) read++; }
        MainWindow.Announced += Heard;
        Moved(System.Windows.Input.Keyboard.GotKeyboardFocusEvent);
        await model.Dictation.HoldAsync();
        await Settle(window);
        Assert.Equal("F9 is your key for dictation. Hold two of Ctrl, Alt and Shift with a key. Ctrl+Shift+F9 still works.", ((TextBlock)box.FindName("StateText")).Text);
        Assert.Equal((1, DictationStage.Idle), (read, model.Dictation.Stage));
        Assert.Equal(0, microphone.Opened);

        Moved(System.Windows.Input.Keyboard.LostKeyboardFocusEvent);
        await model.Dictation.HoldAsync();
        Assert.Equal(1, microphone.Opened);
        MainWindow.Announced -= Heard;
        window.Close();
        model.Dictation.Dispose();
        Directory.Delete(folder, true);
    });

    [Fact]
    public void The_bar_of_dictation_tells_each_state_by_a_word_and_a_sign() => OnWindowThread(async () =>
    {
        var folder = Directory.CreateTempSubdirectory("og-speech-").FullName;
        var model = SpeechModel.All[0];
        using (var file = File.Create(Path.Combine(folder, model.File))) file.SetLength(model.Bytes);
        var desk = new FakeDesk();
        desk.Down.Add(0x78);
        var dictation = new Dictation(new() { On = true, Language = "en" }, () => { }) { IsSupported = () => true };
        dictation.Start(desk, new FakeMicrophone(), new FakeRecogniser { Says = _ => Task.FromResult("[Music]") }, new(folder));
        Assert.Equal(("Ready. Hold F9, speak, then let go.", "\uE73E"), (dictation.State, dictation.StateSign));
        var bar = new DictationBar(dictation);
        bar.Show();
        var seen = new List<(string Word, string Sign, bool Disc, bool Hint, bool Cancel)>();
        dictation.PropertyChanged += (_, _) =>
        {
            if (dictation.Stage == DictationStage.Idle) return;
            bar.Update();
            seen.Add((bar.StageText.Text, bar.Sign.Text, bar.Disc.Visibility == Visibility.Visible, bar.HintText.Visibility == Visibility.Visible, bar.CancelButton.Visibility == Visibility.Visible));
            if (dictation.Stage == DictationStage.Listening) { Assert.Equal("Let go of F9 when you have finished", bar.HintText.Text); desk.Down.Clear(); }
        };
        var hold = dictation.HoldAsync();
        while (dictation.Stage != DictationStage.Told) await Task.Delay(20);
        await hold;
        Assert.Equal([("Starting the microphone…", "\uE720", false, false, true), ("Listening", "\uE720", true, true, true),
            ("Writing…", "\uE70F", false, false, true), ("No words were recognised.", "\uE946", false, false, false)], seen);
        bar.Close();
        dictation.Dispose();
        await dictation.Tidied;
        Directory.Delete(folder, true);
    });

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern nint GetWindowLongPtr(nint window, int which);

    [Theory]
    [InlineData(1000, 1)]
    [InlineData(376, 1)]
    [InlineData(1000, 2.25)]
    public void The_choices_about_dictation_fit_the_settings(double width, double scale) => OnWindowThread(async () =>
    {
        var before = TextSize.Scale;
        TextSize.Scale = scale;
        try
        {
            var (window, page, model) = await Settings(width, SettingsPage.AtDictation);
            // The buttons of the real look are wider.
#pragma warning disable WPF0001
            window.ThemeMode = ThemeMode.Light;
#pragma warning restore WPF0001
            await Idle(window);
            Assert.Same(page.Dictating, page.Category);
            var part = page.DictationPart;
            Assert.Equal(["Dictation", "Speech model", "Key and language", "Your words", "Past dictations", "Clipboard and privacy"], Inside<SettingCard>(part).Select(c => c.Heading));
            Assert.False(part.OnBox.IsChecked);
            part.OnBox.IsChecked = true;
            Assert.True(model.Settings.Dictation.On);
            await Idle(window);
            Assert.Equal(("F9", 0), (part.KeyChoice.SelectedValue, part.ModelChoice.SelectedIndex));
            Assert.True(part.LanguageChoice.SelectedIndex >= 0);
            void Fits() => Assert.All(Inside<FrameworkElement>(part).Where(e => e is ComboBox or Button or TextBlock && e.IsVisible),
                e => Assert.InRange(e.TransformToAncestor(part).TransformBounds(new(0, 0, e.ActualWidth, 1)).Right, 0, part.ActualWidth + 0.5));
            Fits();
            // The widest button beside the widest model.
            var folder = Directory.CreateTempSubdirectory("og-speech-").FullName;
            var asking = new Dictation(new() { On = true, Model = "small-q5_1" }, () => { }) { IsSupported = () => true };
            asking.Start(new FakeDesk(), new FakeMicrophone(), new FakeRecogniser(), new(folder) { Metered = () => true });
            await asking.ChangeModelAsync();
            part.DataContext = asking;
            await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            Assert.Equal(("Download anyway", "Not ready yet. Download the speech model first."), (part.ModelButton.Content, part.StateText.Text));
            Assert.False(part.ModelBar.IsVisible);
            Fits();
            // Who sends it is on screen whatever the line beside the button says.
            Assert.Contains("huggingface.co, which may pass the download on to another server", Inside<SettingCard>(part).Single(c => c.Heading == "Speech model").Note);
            foreach (var (made, says) in new[]
            {
                (new Dictation(new() { On = true }, () => { }) { IsSupported = () => false }, Dictation.WrongProcessor),
                (new Dictation(new() { On = true }, () => { }) { IsSupported = () => true }, "F9 is already in use by another program. Choose another key."),
            })
            {
                using (var file = File.Create(Path.Combine(folder, SpeechModel.All[0].File))) file.SetLength(SpeechModel.All[0].Bytes);
                made.Start(new FakeDesk { Taken = true }, new FakeMicrophone(), new FakeRecogniser(), new(folder));
                await made.Tidied;
                part.DataContext = made;
                await Idle(window);
                Assert.Equal((says, true), (part.StateText.Text, part.StateText.IsVisible));
                // The reason is for reading, also beside a switch that is off for good.
                Assert.Equal(window.FindResource("TextFillColorPrimaryBrush").ToString(), part.StateText.Foreground.ToString());
                Fits();
            }
            Directory.Delete(folder, true);
            part.DataContext = model.Dictation;
            await model.Dictation.ChangeModelAsync();
            Assert.Equal("Nothing is downloaded in the demo.", part.ModelText.Text);
            window.Close();
        }
        finally { TextSize.Scale = before; }
    });

    /// Hands over a recording in place of the microphone.
    private sealed class Playback(float[] sound) : IMicrophone, IRecording
    {
        public IRecording Start(TimeSpan longest) => this;
        public float[] Stop() => [.. sound];
    }

    private static float[] Sound(string file)
    {
        var bytes = File.ReadAllBytes(file);
        var at = 12;
        while (System.Text.Encoding.ASCII.GetString(bytes, at, 4) != "data") at += 8 + BitConverter.ToInt32(bytes, at + 4);
        return MemoryMarshal.Cast<byte, short>(bytes.AsSpan(at + 8, BitConverter.ToInt32(bytes, at + 4) / 2 * 2)).ToArray().Select(s => s / 32768f).ToArray();
    }

    private static string[] WordsIn(string text) => Regex.Matches(text.ToLowerInvariant(), "[a-z']+").Select(m => m.Value).ToArray();

    private static string TextOf(string wav) => Path.Combine(Path.GetDirectoryName(wav)!, Path.GetFileName(wav).Split('-')[0] + ".txt");

    /// The fewest words changed, missing or added.
    private static int Errors(string[] expected, string[] read)
    {
        var last = Enumerable.Range(0, read.Length + 1).ToArray();
        for (var i = 1; i <= expected.Length; i++)
        {
            var line = new int[read.Length + 1];
            line[0] = i;
            for (var j = 1; j <= read.Length; j++) line[j] = Math.Min(Math.Min(last[j], line[j - 1]) + 1, last[j - 1] + (expected[i - 1] == read[j - 1] ? 0 : 1));
            last = line;
        }
        return last[^1];
    }

    /// Everything but the devices: recorded speech, the real recogniser, the real bar, and a text box that stands in for another program.
    [ByHand]
    public void Speech_becomes_words_in_a_text_box() => OnWindowThread(async () =>
    {
        var report = new List<string>();
        var recogniser = new Recogniser();
        var folder = Path.GetDirectoryName(ByHandAttribute.Model)!;
        var model = SpeechModel.All.Single(m => m.File == Path.GetFileName(ByHandAttribute.Model));
        var box = new TextBox { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap };
        var window = new Window { Content = box, Width = 500, Height = 300, Left = 0, Top = 0, ShowActivated = false };
        window.Show();
        async Task<(TimeSpan Time, Dictation Made)> Say(float[] sound, Action<Dictation>? meanwhile = null)
        {
            var desk = new FakeDesk();
            desk.Sent = piece => box.AppendText(piece);
            desk.Down.Add(0x78);
            var clock = new Stopwatch();
            var made = new Dictation(new() { On = true, Language = "en", Model = model.Id }, () => { }) { Patience = _ => TimeSpan.FromMinutes(20) };
            DictationBar.Follow(made);
            made.PropertyChanged += (_, _) =>
            {
                if (made.Stage == DictationStage.Listening) { desk.Down.Clear(); clock.Restart(); }
                if (made.Stage == DictationStage.Writing) meanwhile?.Invoke(made);
            };
            made.Start(desk, new Playback(sound), recogniser, new(folder));
            Assert.StartsWith("Ready.", made.State);
            await made.HoldAsync();
            // Written each time, so that it is there when the test fails.
            report.Add($"{sound.Length / 16000.0:F1} s: {clock.Elapsed.TotalSeconds:F2} s, “{made.Message}”, typed {box.Text.Length} signs");
            if (Environment.GetEnvironmentVariable("OMNIGRAFT_SPEECH_REPORT") is { } sofar) File.WriteAllLines(sofar, report);
            return (clock.Elapsed, made);
        }
        // How busy this PC is says nothing about the words, so nothing here has to be ready in the usual time.
        foreach (var text in Directory.GetFiles(ByHandAttribute.Speech!, "*.txt").Order())
        foreach (var wav in Directory.GetFiles(ByHandAttribute.Speech!, Path.GetFileNameWithoutExtension(text) + "-*.wav"))
        {
            box.Clear();
            var sound = Sound(wav);
            var (time, made) = await Say(sound);
            var expected = WordsIn(File.ReadAllText(text));
            var wrong = Errors(expected, WordsIn(box.Text));
            report.Add($"{Path.GetFileName(wav)}: {sound.Length / 16000.0:F1} s of speech, words after {time.TotalSeconds:F2} s, {wrong} of {expected.Length} words wrong");
            Assert.True(wrong <= expected.Length / 10, box.Text);
            Assert.EndsWith(" ", box.Text);
            Assert.DoesNotContain('\n', box.Text);
            Assert.Equal(DictationStage.Idle, made.Stage);
        }
        foreach (var wav in Directory.GetFiles(ByHandAttribute.Speech!, "*.wav").Where(f => Regex.IsMatch(Path.GetFileName(f), "^(silence|noise)")))
        {
            box.Clear();
            var (time, made) = await Say(Sound(wav));
            report.Add($"{Path.GetFileName(wav)}: {time.TotalSeconds:F2} s, “{made.Message}”, typed “{box.Text}”");
            Assert.Equal("", box.Text);
        }
        // Longer than Whisper reads at once, up to the most that can be said.
        string[] names = [.. Directory.GetFiles(ByHandAttribute.Speech!, "*-*.wav").Where(f => File.Exists(TextOf(f))).Order()];
        float[] whole = [];
        foreach (var (from, count) in new[] { (4, 3), (0, 4), (4, 7) })
        {
            var some = names.Skip(from).Take(count).ToList();
            whole = [.. some.SelectMany(Sound)];
            Assert.InRange(whole.Length, 30 * SpeechText.Rate, 122 * SpeechText.Rate);
            box.Clear();
            var (time, made) = await Say(whole);
            var (expected, read) = (WordsIn(string.Join(' ', some.Select(f => File.ReadAllText(TextOf(f))))), WordsIn(box.Text));
            var wrong = Errors(expected, read);
            report.Add($"{whole.Length / 16000.0:F0} s of speech: words after {time.TotalSeconds:F2} s, {wrong} of {expected.Length} words wrong, missing or added, “{made.Message}”");
            report.Add("   " + box.Text);
            Assert.True(wrong <= expected.Length / 10, box.Text);
        }
        // Cancelled soon after it began to read. The next one has to wait until the first has really stopped.
        box.Clear();
        var (cancelled, _) = await Say(whole, d => _ = Task.Delay(300).ContinueWith(_ => d.Cancel()));
        var next = Stopwatch.StartNew();
        await recogniser.UnloadAsync();
        report.Add($"cancelled after 0.3 s: back after {cancelled.TotalSeconds:F2} s, really stopped {next.Elapsed.TotalSeconds:F2} s later, typed “{box.Text}”");
        Assert.Equal("", box.Text);
        window.Close();
        if (Environment.GetEnvironmentVariable("OMNIGRAFT_SPEECH_REPORT") is { } file) File.WriteAllLines(file, report);
    }, minutes: 20);
}
