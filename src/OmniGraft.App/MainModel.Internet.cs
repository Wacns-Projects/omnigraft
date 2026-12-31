using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>Whether and how OmniGraft connects to the internet by itself.</summary>
internal sealed partial class MainModel
{
    /// Also with an own proxy that can't be used, as nothing goes past that.
    public bool IsOffline => Settings.Internet.Refusal is not null;
    /// Why nothing is read, and where to change it. "" while there is a way.
    public string WhyOffline => HealthModel.Curly(InternetChoice.Said(Settings.Internet.Refusal ?? ""));
    /// Below each choice that does nothing meanwhile.
    public string OfflineNote => IsOffline ? $"{Phrase.Of("Paused now.")} {WhyOffline}" : "";
    /// The same on the page where that can be changed.
    public string OfflineNoteHere
    {
        get
        {
            var its = Settings.Internet;
            return its.Refusal is not { } why ? ""
                : its.IsUnknown ? Phrase.Of("Paused now, because your settings couldn’t be read. Turn off Stay offline, under Internet, to go on.")
                : its.Offline ? Phrase.Of("Paused now, because Stay offline is on, under Internet.")
                : why == ProxyPassword.Unreadable ? Phrase.Of("Paused now, because the password of your proxy can’t be read. Type it again, under Internet.")
                : Phrase.Of("Paused now, because your own proxy can’t be used as it is set. Correct it under Internet.");
        }
    }
    private static string RowIsOffline => Phrase.Of("Usage isn’t read while OmniGraft is offline.");

    /// From the list of the connections themselves, so that a new one is named here too.
    public static string OfflineStops => Phrase.Of($"Stops all that OmniGraft itself asks the internet for: {string.Join(Phrase.Comma, Internet.Places.SkipLast(1).Select(p => p.What))}, and {Internet.Places[^1].What}. Accounts that you open or sign in to still connect.");

    public bool StaysOffline
    {
        get => Settings.Offline;
        set
        {
            // First, as its next request would otherwise fail before it is stopped.
            if (value)
            {
                PauseDownload();
                Dictation.StopDownload();
            }
            Settings.Offline = value;
            InternetChanged();
        }
    }

    public static IReadOnlyList<Choice<ProxyUse>> ProxyUses => [new(Core.ProxyUse.Windows, Phrase.Of("Same as Windows")), new(Core.ProxyUse.None, Phrase.Of("No proxy")), new(Core.ProxyUse.Own, Phrase.Of("My own", "a proxy"))];
    /// A list without the saved choice hands back null.
    public ProxyUse? ProxyUse { get => Settings.ProxyUse; set { if (value is not { } its || its == Settings.ProxyUse) return; Settings.ProxyUse = its; InternetChanged(); } }
    public bool HasOwnProxy => Settings.ProxyUse == Core.ProxyUse.Own;
    private bool HasProxyAddress => OwnProxy.Read(Settings.ProxyAddress).Problem is null;
    public string ProxyButton => Phrase.Of(HasProxyAddress ? "Change…" : "Set up…");
    /// Never the name or the password.
    public string ProxyNote => !HasProxyAddress ? Phrase.Of("It has no address yet, so nothing is read from the internet.")
        : Settings.Internet is { IsUnknown: false } its && (its with { Offline = false }).Refusal is { } why
            // The button beside it corrects both.
            ? Phrase.Of(why == ProxyPassword.Unreadable ? "The password can’t be read on this PC. Choose Change to type it again." : "The exceptions can’t be used as they are set. Choose Change to correct them.")
        : ProxyText;
    private string ProxyText
    {
        get
        {
            var (address, sites) = (Settings.ProxyAddress, OwnProxy.Exceptions(Settings.ProxyExcept).Count);
            var its = Settings.ProxyUser.Length == 0 ? Phrase.Apart(address) : Settings.ProxyPassword.Length == 0 ? Phrase.Of($"{address}, with a name") : Phrase.Of($"{address}, with a name and a password");
            return sites == 0 ? its : Phrase.Count(sites, $"{its}, except for 1 site", $"{its}, except for {Numbers.Count(sites):count} sites");
        }
    }

    /// Without a new password the one that is there stays, which is only for the same address and name.
    public void SaveProxy(Uri address, string except, string user, string? password)
    {
        var text = OwnProxy.Text(address);
        if (password is not null) Settings.ProxyPassword = ProxyPassword.Hide(password, text, user);
        (Settings.ProxyAddress, Settings.ProxyExcept, Settings.ProxyUser) = (text, string.Join(", ", OwnProxy.Exceptions(except)), user);
        InternetChanged();
    }

    private void InternetChanged()
    {
        ShowInternet();
        SaveSettings();
        ReadIfOnline();
    }

    /// The window's own thread. There is none before the first reading.
    private SynchronizationContext? ui;
    private volatile bool hasLearned;

    /// The settings could be read only after the start, so nobody chose anything now and there is nothing to save.
    private void TakeLearned()
    {
        if (!hasLearned) return;
        hasLearned = false;
        ShowInternet();
        ReadIfOnline();
    }

    /// Faults are asked for only while the list is on screen, which looks for them by itself.
    private void ReadIfOnline()
    {
        if (IsOffline) return;
        GoOnDownloading();
        if (ShowsList) _ = WindowShownAsync();
    }

    private void ShowInternet()
    {
        var running = test;
        test = null;
        running?.Cancel();
        // What was found before says nothing about this.
        (ConnectionState, ConnectionSign) = ("", "");
        SayRefresh(Nothing);
        // Rows without figures say why there are none.
        var choose = Phrase.Of("Choose Refresh to see this account’s usage.");
        foreach (var row in AllRows.Where(r => !AppParts.LimitsAreHere(r.Provider) && r.UsageNote == (IsOffline ? choose : RowIsOffline))) row.UsageNote = IsOffline ? RowIsOffline : choose;
        if (updateMessage.StartsWith(NotChecked, StringComparison.Ordinal)) SayUpdate("");
        Changed("");
        Faults.Show();
        Dictation.LookAgain();
        Health.InternetChanged();
    }

    private static string NotChecked => Phrase.Of("Updates weren’t looked for.");

    public string ConnectionState { get; private set; } = "";
    /// A sign too, so that it isn't only the words that differ.
    public string ConnectionSign { get; private set; } = "";
    /// The test that runs now. After a change of the proxy it is another one.
    private CancellationTokenSource? test;
    public bool IsTesting => test is not null;
    public bool CanTest => !Settings.Offline;
    public string TestNote => Settings.Offline ? Phrase.Of("Not while OmniGraft stays offline") : Phrase.Of($"Asks {string.Join(Phrase.Comma, ConnectionHosts.SkipLast(1))} and {ConnectionHosts[^1]}, without a sign-in");
    private static readonly IReadOnlyList<string> ConnectionHosts = Internet.Places.First(p => p.Use == InternetUse.Check).Hosts;

    /// Through the proxy that is chosen now. It changes nothing. False when there is no answer, as something else was chosen meanwhile.
    public async Task<bool> TestConnectionAsync()
    {
        if (IsTesting || !CanTest) return false;
        if (HasOwnProxy && IsOffline)
        {
            SayConnection("\uE7BA", $"{Phrase.Of("Your own proxy can’t be used. Nothing was asked.")} {ProxyNote}");
            return true;
        }
        using var mine = CancellationTokenSource.CreateLinkedTokenSource(quitting.Token);
        test = mine;
        SayConnection("", Phrase.Of("Testing…"));
        string sign, text;
        try
        {
            var found = await Task.Run(() => backend.TestConnectionAsync(mine.Token));
            var step = found.Step is { Place: not HealthPlace.Internet } its ? " " + its.Tell : "";
            (sign, text) = (found.Level == HealthLevel.Fine ? "\uE73E" : "\uE7BA", HealthModel.Curly($"{found.Title}. {found.Meaning}{step}"));
        }
        catch (Exception e) when (e is not OutOfMemoryException) { (sign, text) = ("\uE7BA", Problem.Describe(e, Phrase.Of("The connection couldn’t be tested."))); }
        if (test != mine) return false;
        test = null;
        if (quitting.IsCancellationRequested) return false;
        SayConnection(sign, text);
        return true;
    }

    public string AddressNote => Settings.Offline ? Phrase.Of("Not while OmniGraft stays offline") : Phrase.Of($"Asks {PublicAddress.Host} of Cloudflare, which sees your address, and downloads {PublicAddressSize} MB. Nothing is kept.");
    private const int PublicAddressSize = 10;
    private PublicAddress? address;
    private string addressNow = "";
    private bool isLookingUp;
    /// Made anew when names are hidden meanwhile.
    public string AddressState => address is not { } its ? addressNow : string.Join("\n", new[]
    {
        HiddenNames.Hides ? Phrase.Of("Your address is hidden, as names are.") : its.Country.Length > 0 ? Phrase.Of($"{its.Address}, seen in {its.Country}") : its.Address,
        its.Speed is { } speed ? Phrase.Of($"Downloads about {Numbers.Count((int)Math.Max(1, Math.Round(speed)))} megabits a second") : Phrase.Of("The speed couldn’t be measured."),
    });

    public async Task LookUpAddressAsync()
    {
        if (isLookingUp || !CanTest) return;
        isLookingUp = true;
        Say(null, Phrase.Of("Looking it up…"));
        try { Say(await Task.Run(() => backend.LookUpAddressAsync(quitting.Token)), ""); }
        catch (Exception e) when (e is not OutOfMemoryException) { Say(null, Problem.Describe(e, Phrase.Of("The address couldn’t be looked up."))); }
        finally { isLookingUp = false; }
        void Say(PublicAddress? its, string text)
        {
            (address, addressNow) = (its, text);
            Changed(nameof(AddressState));
        }
    }

    private void SayConnection(string sign, string text)
    {
        (ConnectionSign, ConnectionState) = (sign, text);
        Changed(nameof(ConnectionSign));
        Changed(nameof(ConnectionState));
        Changed(nameof(IsTesting));
    }
}

internal partial interface IBackend
{
    /// Asks the pages in HealthCheck.Addresses, without a sign-in.
    Task<HealthFinding> TestConnectionAsync(CancellationToken cancel);
    Task<PublicAddress> LookUpAddressAsync(CancellationToken cancel);
}

internal sealed partial class LiveBackend
{
    public Task<PublicAddress> LookUpAddressAsync(CancellationToken cancel) => PublicAddress.AskAsync(cancel);
    public Task<HealthFinding> TestConnectionAsync(CancellationToken cancel) => HealthCheck.ConnectionAsync(HealthSources.OfThisPc(() => store), cancel);
}

internal partial class DemoBackend
{
    // An address that is set aside for examples.
    public Task<PublicAddress> LookUpAddressAsync(CancellationToken cancel) => Task.FromResult(new PublicAddress("203.0.113.7", "Germany", 94));
    /// Whether the made-up proxy lets nothing through, for pictures.
    public bool ProxyRefuses { get; init; }
    public Task<HealthFinding> TestConnectionAsync(CancellationToken cancel) => HealthCheck.ConnectionAsync(HealthSources.OfThisPc(() => throw new InvalidOperationException()) with
    {
        Choice = () => settings.Internet with { Offline = false },
        Ask = (_, _) => Task.FromResult(new System.Net.Http.HttpResponseMessage(ProxyRefuses ? System.Net.HttpStatusCode.ProxyAuthenticationRequired : System.Net.HttpStatusCode.OK)),
    }, cancel);
}
