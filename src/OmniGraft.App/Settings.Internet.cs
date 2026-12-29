using System.Text.Json;
using System.Text.Json.Nodes;
using OmniGraft.Core;

namespace OmniGraft.App;

/// What the person chose about the internet. InternetChoice reads the same names from the file, for the omnigraft command.
internal sealed partial class Settings
{
    /// OmniGraft connects to nothing by itself. While nobody knows what was chosen, it doesn't either.
    public bool Offline { get { LearnInternet(); return field || IsOnlyForNow(); } set { field = value; Choose(); } }
    public ProxyUse ProxyUse { get; set; }
    public string ProxyAddress { get; set; } = "";
    /// Sites that are reached without it, with commas between them.
    public string ProxyExcept { get; set; } = "";
    public string ProxyUser { get; set; } = "";
    /// Encrypted by ProxyPassword. In no backup, and never shown.
    public string ProxyPassword { get; set; } = "";

    internal InternetChoice Internet => new()
    {
        IsUnknown = Offline && IsOnlyForNow(nameof(Offline)), Offline = Offline && !IsOnlyForNow(nameof(Offline)), Proxy = ProxyUse, Address = ProxyAddress, Except = ProxyExcept, User = ProxyUser, Password = ProxyPassword,
    };

    /// Nobody has chosen it yet. The file says so with a null, which InternetChoice takes for offline too, so that the command connects as little as the app.
    internal void LeaveOffline() { lock (gate) onlyForNow.Add(nameof(Offline)); }
    private JsonObject WithOffline(JsonObject its)
    {
        if (IsOnlyForNow(nameof(Offline))) its[nameof(Offline)] = null;
        return its;
    }

    private bool knowsInternet;
    /// The choice could be read after all. Raised on whatever thread asked for it.
    internal event Action? InternetLearned;

    /// A file that was only held for a moment can be read soon after, and then counts at once.
    private void LearnInternet()
    {
        if (unread is null) return;
        if (TakeInternet()) InternetLearned?.Invoke();
    }

    private bool TakeInternet()
    {
        lock (gate)
        {
            if (knowsInternet || wasDamaged || unread is not { } folder) return false;
            var its = InternetChoice.In(folder, waits: false, wasThere: true);
            if (its.IsUnknown) return false;
            knowsInternet = true;
            var chosen = Now();
            void Take(string name, Action take) { if (JsonNode.DeepEquals(chosen[name], before[name])) take(); }
            Take(nameof(ProxyUse), () => ProxyUse = its.Proxy);
            Take(nameof(ProxyAddress), () => ProxyAddress = its.Address);
            Take(nameof(ProxyExcept), () => ProxyExcept = its.Except);
            Take(nameof(ProxyUser), () => ProxyUser = its.User);
            Take(nameof(ProxyPassword), () => ProxyPassword = its.Password);
            if (onlyForNow.Contains(nameof(Offline))) Offline = its.Offline;
            var now = Now();
            // Taken over, not chosen, so it is no change to save.
            foreach (var name in new[] { nameof(Offline), nameof(ProxyUse), nameof(ProxyAddress), nameof(ProxyExcept), nameof(ProxyUser), nameof(ProxyPassword) })
                if (name == nameof(Offline) ? !chosen.ContainsKey(name) : JsonNode.DeepEquals(chosen[name], before[name])) before[name] = now[name]?.DeepClone();
            return true;
        }
    }

    /// The text of the file for the undo of a restore or a reset. A password isn't kept a second time, and after the undo it has to be typed again.
    internal static string? WithoutPassword(string? text)
    {
        string[] secrets = [nameof(ProxyPassword), nameof(MessageSecret)];
        if (text is null || !secrets.Any(s => text.Contains(s, StringComparison.Ordinal))) return text;
        try
        {
            if (JsonNode.Parse(text) is not JsonObject its) return text;
            foreach (var name in secrets) if (its[name] is JsonValue saved && (!saved.TryGetValue(out string? value) || value.Length > 0)) its[name] = "-";
            return its.ToJsonString(Json);
        }
        catch (Exception e) when (e is JsonException or ArgumentException) { return null; }
    }
}
