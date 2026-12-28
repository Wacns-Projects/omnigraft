using System.IO;
using System.Windows.Media;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>Colour schemes, colours of the person's own, theme files, and what is behind the pages.</summary>
internal sealed partial class MainModel
{
    public static IReadOnlyList<Choice<Scheme>> Schemes => [.. Enum.GetValues<Scheme>().Select(s => new Choice<Scheme>(s, NameOf(s)))];
    private static string NameOf(Scheme its) => its switch
    {
        Scheme.Original => Phrase.Of("The original"), Scheme.Sea => Phrase.Of("Sea"), Scheme.Forest => Phrase.Of("Forest"), Scheme.Dusk => Phrase.Of("Dusk"),
        Scheme.Sand => Phrase.Of("Sand"), Scheme.Slate => Phrase.Of("Slate"), _ => Phrase.Of("Your own colours"),
    };
    public static string NameOf(Accent its) => its switch
    {
        Accent.Blue => Phrase.Of("Blue"), Accent.Teal => Phrase.Of("Teal"), Accent.Violet => Phrase.Of("Violet"), Accent.Grey => Phrase.Of("Grey"), _ => Phrase.Of("Same as Windows"),
    };
    public static IReadOnlyList<Choice<WindowBack>> WindowBacks =>
        [new(WindowBack.Windows, Phrase.Of("Same as Windows")), new(WindowBack.SeeThrough, Phrase.Of("See-through")), new(WindowBack.Solid, Phrase.Of("One colour")), new(WindowBack.Picture, Phrase.Of("Your own picture"))];

    private void Dye(Action change)
    {
        Choose(change);
        ThemeChanged?.Invoke();
    }

    public Scheme Scheme
    {
        get => Settings.Scheme;
        set
        {
            if (value == Scheme) return;
            Forget();
            Dye(() =>
            {
                // Nothing jumps: somebody who has no colours yet begins with those that are there.
                if (value == Scheme.Own && Settings is { OwnPage: "", OwnAccent: "" })
                {
                    (Settings.OwnPage, Settings.OwnAccent) = App.Schemes.Begin(Settings.Scheme, Settings.Accent);
                    // That of Windows has shades of its own, which no single colour gives.
                    if (Settings is { Scheme: Scheme.Original, Accent: Accent.Windows }) Settings.OwnAccent = "";
                }
                Settings.Scheme = value;
            });
        }
    }
    public bool HasOwnColours => Scheme == Scheme.Own;
    public bool CanChooseAccent => Scheme == Scheme.Original;
    public string AccentNote => Scheme switch { Scheme.Original => "", Scheme.Own => OwnAccent.Length > 0 ? Phrase.Of("Your own accent colour above is used.") : Phrase.Of("That of Windows is used, until you choose one of your own above."), _ => Phrase.Of($"“{NameOf(Scheme)}” has its own. Choose “The original” above to have this one.") };

    /// What is typed. A colour that can't be read as one stays out, and the line says how to write it.
    public string OwnPage { get => Settings.OwnPage; set => ChooseOwn(value, isPage: true); }
    public string OwnAccent { get => Settings.OwnAccent; set => ChooseOwn(value, isPage: false); }
    private (string Page, string Accent) wrong = ("", "");
    private void ChooseOwn(string typed, bool isPage)
    {
        typed = typed.Trim();
        var colour = Shade.Clean(typed.StartsWith('#') ? typed : "#" + typed);
        var problem = colour.Length > 0 ? "" : Phrase.Of($"“{typed}” is no colour. Write # and six digits or letters from A to F, such as #1E6FC4. The one before stays.");
        wrong = isPage ? (problem, wrong.Accent) : (wrong.Page, problem);
        themeState = () => "";
        if (colour.Length > 0) beforeTheme = null;
        if (colour.Length == 0 || colour == (isPage ? OwnPage : OwnAccent)) { Changed(""); return; }
        Dye(() => { if (isPage) Settings.OwnPage = colour; else Settings.OwnAccent = colour; });
    }

    public Brush? OwnPageFill => Shade.Read(OwnPage) is { } its ? AppColours.Fixed(its) : null;
    public Brush? OwnAccentFill => AppColours.Fixed(Shade.Read(OwnAccent) ?? System.Windows.SystemColors.AccentColor);
    /// Which shades came of a colour, as text has to be read on it.
    public string OwnPageNote => wrong.Page.Length > 0 ? wrong.Page : Shade.Read(OwnPage) is not { } page ? Phrase.Of("The original one is used.")
        : ShadesOfPage(page, Shade.Page(page, false), Shade.Page(page, true));
    /// Unless they say why what was typed wasn't taken.
    public bool PageSaysAgain => wrong.Page.Length == 0;
    public bool AccentSaysAgain => wrong.Accent.Length == 0;
    public string OwnAccentNote
    {
        get
        {
            if (wrong.Accent.Length > 0) return wrong.Accent;
            if (Shade.Read(OwnAccent) is not { } own || App.Schemes.Of(Settings).Accent is not { } its) return Phrase.Of("That of Windows is used.");
            // Which looks have a shade like a warning, and whether everybody takes it for one or only people who see colours differently.
            var (light, dark) = (Shade.IsLikeWarning(its.Light, false), Shade.IsLikeWarning(its.Dark, true));
            var forMost = light && Shade.LooksLikeWarning(its.Light, false) || dark && Shade.LooksLikeWarning(its.Dark, true);
            // Many people have neither Kimi nor Grok, and then no chart has their colours.
            var apps = Enum.GetValues<Provider>().Where(p => p is not (Provider.Kimi or Provider.Grok) || Counted.Any(a => a.Provider == p)).ToList();
            return ShadesOfAccent(own, its.Light, its.Dark) + (ClearColours || !light && !dark ? "" : " " + LikeWarning(light, dark, forMost))
                + ((Shade.LikeApp(its.Light, false, apps) ?? Shade.LikeApp(its.Dark, true, apps)) is { } app ? " " + Phrase.Of($"It is close to the colour of {Providers.Label(app)}, so go by the names in charts.") : "");
        }
    }
    private static string LikeWarning(bool light, bool dark, bool forMost) => (light, dark, forMost) switch
    {
        (true, true, true) => Phrase.Of("It is close to the amber or red of a low limit, so bars of limits are blue in the light and the dark look."),
        (true, _, true) => Phrase.Of("It is close to the amber or red of a low limit, so bars of limits are blue in the light look."),
        (_, _, true) => Phrase.Of("It is close to the amber or red of a low limit, so bars of limits are blue in the dark look."),
        (true, true, _) => Phrase.Of("People who see little red, green or blue could take it for the amber or red of a low limit, so bars of limits are blue in the light and the dark look."),
        (true, _, _) => Phrase.Of("People who see little red, green or blue could take it for the amber or red of a low limit, so bars of limits are blue in the light look."),
        _ => Phrase.Of("People who see little red, green or blue could take it for the amber or red of a low limit, so bars of limits are blue in the dark look."),
    };
    private static string ShadesOfPage(Color own, Color light, Color dark) =>
        light == own ? Phrase.Of($"Used as it is in the light look, and as {Shade.Write(dark)} in the dark one, so that every text can be read on it.")
        : dark == own ? Phrase.Of($"Used as it is in the dark look, and as {Shade.Write(light)} in the light one, so that every text can be read on it.")
        : Phrase.Of($"Used as {Shade.Write(light)} in the light look and {Shade.Write(dark)} in the dark one, so that every text can be read on it.");
    private static string ShadesOfAccent(Color own, Color light, Color dark) =>
        light == own ? Phrase.Of($"Used as it is in the light look, and as {Shade.Write(dark)} in the dark one, so that buttons and links can be read.")
        : dark == own ? Phrase.Of($"Used as it is in the dark look, and as {Shade.Write(light)} in the light one, so that buttons and links can be read.")
        : Phrase.Of($"Used as {Shade.Write(light)} in the light look and {Shade.Write(dark)} in the dark one, so that buttons and links can be read.");

    private Func<string> themeState = () => "";
    public string ThemeState => themeState();
    private void SayTheme(Func<string> its) { themeState = its; Changed(nameof(ThemeState)); }
    /// What was said about the colours before.
    private void Forget() => (wrong, themeState, beforeTheme) = (("", ""), () => "", null);
    /// What a theme file replaced, until something else is chosen or OmniGraft closes.
    private (Scheme Scheme, string Page, string Accent)? beforeTheme;
    public bool CanPutThemeBack => beforeTheme is not null;
    public void PutThemeBack()
    {
        if (beforeTheme is not { } its) return;
        Forget();
        Dye(() => (Settings.Scheme, Settings.OwnPage, Settings.OwnAccent) = its);
        SayTheme(() => Phrase.Of("The colours of before are back."));
    }
    public bool CanSaveTheme => Scheme != Scheme.Original;
    public string ThemeNote => (CanSaveTheme ? "" : Phrase.Of("To save one, choose a colour scheme first.") + " ") + Phrase.Of("It holds two colours and nothing else. Opening one replaces your own colours.");

    public async Task SaveThemeAsync(string file)
    {
        var (page, accent) = HasOwnColours ? (OwnPage, OwnAccent) : App.Schemes.Begin(Scheme, Accent);
        // One of the two can be missing after a restore.
        var (usualPage, usualAccent) = App.Schemes.Begin(Scheme.Original, Accent.Windows);
        try { await Task.Run(() => ThemeFile.Save(file, page.Length > 0 ? page : usualPage, accent.Length > 0 ? accent : usualAccent)); }
        catch (Exception e) when (e is not OutOfMemoryException) { var why = Problem.Describe(e, Phrase.Of("The theme couldn’t be saved.")); SayTheme(() => why); return; }
        SayTheme(() => Phrase.Of($"Saved as {HiddenNames.Folder(Path.GetFileName(file))}."));
    }

    public async Task OpenThemeAsync(string file)
    {
        (string Page, string Accent) its;
        try { its = await Task.Run(() => ThemeFile.Read(file)); }
        catch (Exception e) when (e is not OutOfMemoryException) { var why = Problem.Describe(e, Phrase.Of("The file couldn’t be opened.")); SayTheme(() => Phrase.Of($"The theme wasn’t taken. {why}")); return; }
        Forget();
        beforeTheme = (Settings.Scheme, Settings.OwnPage, Settings.OwnAccent);
        Dye(() => (Settings.Scheme, Settings.OwnPage, Settings.OwnAccent) = (Scheme.Own, its.Page, its.Accent));
        SayTheme(() => Phrase.Of($"These are the colours of {HiddenNames.Folder(Path.GetFileName(file))} now."));
    }

    public WindowBack WindowBack
    {
        get => Settings.WindowBack;
        set
        {
            if (value == WindowBack) return;
            // One that is still being copied would take the place of this newer choice.
            if (value != WindowBack.Picture) (pictureTurn, pictureState) = (pictureTurn + 1, "");
            Dye(() => Settings.WindowBack = value);
        }
    }
    public bool ShowsPicture => WindowBack == WindowBack.Picture;
    /// Why Windows lets nothing shine through now, or "".
    public string TransparencyOff { get; private set; } = "";
    public string BackNote => System.Windows.SystemParameters.HighContrast ? Phrase.Of("High contrast is on in Windows, so windows have its one colour.") : WindowBack switch
    {
        WindowBack.SeeThrough => TransparencyOff.Length > 0 ? TransparencyOff : Phrase.Of("A little of what is behind the window shines through, softly enough for every text to be read."),
        WindowBack.Solid => Phrase.Of("The panel by the clock and the mini window always have one."),
        WindowBack.Picture => HasPicture ? Phrase.Of("Shown pale in the light look and dim in the dark one, so that text can be read on it.") : Phrase.Of("Choose a picture below. Until then windows have one colour."),
        _ => TransparencyOff.Length > 0 ? TransparencyOff : Phrase.Of("Windows lets a little of your desktop’s colours through."),
    };
    /// Said by what dresses the app, which asked Windows.
    internal void TellColours(string whyNot)
    {
        TransparencyOff = whyNot;
        Changed(nameof(BackNote));
    }

    private byte[]? picture;
    private bool hasLooked;
    private (bool IsDark, Brush? Its)? painted;
    private byte[]? KeptPicture
    {
        get
        {
            if (!hasLooked) (hasLooked, picture) = (true, backend.Wallpaper());
            return picture;
        }
        set => (hasLooked, picture, painted) = (true, value, null);
    }
    public bool HasPicture => KeptPicture is not null;
    /// Null unless a picture is chosen and there.
    internal Brush? PictureBrush(bool isDark)
    {
        if (!ShowsPicture || KeptPicture is not { } its) return null;
        if (painted is not { } ready || ready.IsDark != isDark) painted = ready = (isDark, Wallpaper.Paint(its, isDark));
        // A damaged one is as good as none.
        if (ready.Its is null) KeptPicture = null;
        return ready.Its;
    }

    private string pictureState = "";
    public string PictureState => pictureState;
    private void SayPicture(string its) { pictureState = its; Changed(""); }
    /// Counts the choices, as only the newest one is taken. A file on a slow drive can take long.
    private int pictureTurn;

    /// False when something else was chosen meanwhile.
    public async Task<bool> ChoosePictureAsync(string file)
    {
        var turn = ++pictureTurn;
        SayPicture(Phrase.Of("Making a copy of the picture… You can choose another one meanwhile."));
        try
        {
            var made = await Task.Run(() => CopyPicture(file));
            if (turn != pictureTurn) return false;
            backend.KeepWallpaper(made);
            TakePicture(made);
            Dye(() => Settings.WindowBack = WindowBack.Picture);
            pictureState = Phrase.Of("OmniGraft made a small copy. Your file stays as it is, and can be moved or deleted.");
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            if (turn != pictureTurn) return false;
            pictureState = Phrase.Of($"The picture wasn’t taken. {Problem.Describe(e, Phrase.Of("It couldn’t be saved."))}");
        }
        Changed("");
        return true;
    }
    /// Replaced by tests, which have no slow drive.
    internal Func<string, byte[]> CopyPicture { get; set; } = Wallpaper.Copy;

    internal void TakePicture(byte[] copy) => KeptPicture = copy;

    public void RemovePicture()
    {
        pictureTurn++;
        try { backend.DropWallpaper(); }
        catch (Exception e) when (e is not OutOfMemoryException) { SayPicture(Problem.Describe(e, Phrase.Of("The copy couldn’t be deleted."))); return; }
        KeptPicture = null;
        Dye(() => { if (ShowsPicture) Settings.WindowBack = WindowBack.Windows; });
        SayPicture(Phrase.Of("OmniGraft’s copy is deleted. Your own file was not touched."));
    }
}
