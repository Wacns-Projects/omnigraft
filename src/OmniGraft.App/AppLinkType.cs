using System.Runtime.InteropServices;
using Microsoft.Win32;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>Offers OmniGraft to Windows, for this user only, as a program that can open the links of an app. Which program really opens them is the person's choice in the settings of Windows:
/// OmniGraft only reads that, and never touches what the app has registered.</summary>
// Where a program is offered follows LinkRegistration.cs in Claude Graft, (c) 2026 Aaditya Vitthal More, MIT.
internal sealed class AppLinkType
{
    public static readonly AppLinkType Claude = new(LinkApp.Claude), ChatGpt = new(LinkApp.ChatGpt), Antigravity = new(LinkApp.Antigravity), ClaudeCode = new(LinkApp.ClaudeCode);
    public static readonly IReadOnlyList<AppLinkType> All = [Claude, ChatGpt, Antigravity, ClaudeCode];
    public static AppLinkType Of(LinkApp app) => All.First(t => t.app == app);

    private readonly LinkApp app;
    private readonly string scheme;
    private AppLinkType(LinkApp app) => (this.app, scheme, Id, Question) = (app, AppLinks.SchemeOf(app), $"OmniGraft.{AppLinks.NameOf(app).Replace(" ", "")}Link", AppLinks.SchemeOf(app) + "://omnigraft/chosen");

    internal const string Usual = "Software";
    /// What Windows remembers as the choice.
    internal string Id { get; }
    private const string Name = "OmniGraft";
    /// Opened so that Windows asks which program takes these links. It goes to whichever is chosen: OmniGraft lets it go, and the app knows no such page.
    internal string Question { get; }
    /// Claude Graft's own, which does the same for its accounts.
    private const string ClaudeGraft = "ClaudeGraft.Link";

    /// Windows can hand it on with other capitals or a slash at its end.
    public bool IsQuestion(string link) => link.TrimEnd('/').Equals(Question, StringComparison.OrdinalIgnoreCase);

    private string Command(string exe) => $"\"{exe}\" {AppLinkStart.OptionOf(app)} \"%1\"";
    private string Class(string root) => $@"{root}\Classes\{Id}";
    private static string Abilities(string root) => $@"{root}\OmniGraft\Capabilities";
    private static string List(string root) => $@"{root}\RegisteredApplications";

    /// Whether it is this very program that is offered.
    public bool IsOffered(string exe, string root = Usual) => Said(root) is { } said && said.Equals(Command(exe), StringComparison.OrdinalIgnoreCase);

    public void Offer(string exe, string root = Usual)
    {
        // Another copy that is still there keeps them.
        if (Said(root) is { } said && ExeOf(said) is { } its && !Files.Same(its, exe) && File.Exists(its)) throw new GraftException(Phrase.Of("Another copy of OmniGraft takes these links already. Turn this off there first."));
        using (var type = Registry.CurrentUser.CreateSubKey(Class(root)))
        {
            type.SetValue("", "URL:" + AppLinks.NameOf(app));
            type.SetValue("URL Protocol", "");
            using (var icon = type.CreateSubKey("DefaultIcon")) icon.SetValue("", $"\"{exe}\",0");
            using (var application = type.CreateSubKey("Application")) { application.SetValue("ApplicationName", Name); application.SetValue("ApplicationIcon", $"\"{exe}\",0"); }
            using var command = type.CreateSubKey(@"shell\open\command");
            command.SetValue("", Command(exe));
        }
        using (var abilities = Registry.CurrentUser.CreateSubKey(Abilities(root)))
        {
            abilities.SetValue("ApplicationName", Name);
            abilities.SetValue("ApplicationDescription", "Asks which account a link is for.");
            using var links = abilities.CreateSubKey("URLAssociations");
            links.SetValue(scheme, Id);
        }
        using (var list = Registry.CurrentUser.CreateSubKey(List(root))) list.SetValue(Name, Abilities(root));
        Tell(root);
    }

    /// Takes out all that Offer wrote, if it is this program's. Windows then goes back to the app, or asks once. The links of the other apps stay.
    public void Remove(string exe, string root = Usual)
    {
        if (Said(root) is not { } said || ExeOf(said) is not { } its || !Files.Same(its, exe)) return;
        bool isLast;
        using (var links = Registry.CurrentUser.OpenSubKey(Abilities(root) + @"\URLAssociations", writable: true)) { links?.DeleteValue(scheme, throwOnMissingValue: false); isLast = links is not { ValueCount: > 0 }; }
        if (isLast)
        {
            using (var list = Registry.CurrentUser.OpenSubKey(List(root), writable: true))
                if (list?.GetValue(Name) as string == Abilities(root)) list.DeleteValue(Name, throwOnMissingValue: false);
            Registry.CurrentUser.DeleteSubKeyTree(Abilities(root), throwOnMissingSubKey: false);
            // Its folder can hold something else one day.
            using var own = Registry.CurrentUser.OpenSubKey($@"{root}\OmniGraft");
            if (own is { SubKeyCount: 0, ValueCount: 0 }) Registry.CurrentUser.DeleteSubKey($@"{root}\OmniGraft", throwOnMissingSubKey: false);
        }
        BeNew(root);
        // Last, as this is what tells that there is something to remove.
        Registry.CurrentUser.DeleteSubKeyTree(Class(root), throwOnMissingSubKey: false);
        Tell(root);
    }

    /// Windows asks again only for a program that it hasn't shown yet, and notes here which it has. Only the note about OmniGraft goes, never what the person chose.
    public void BeNew(string root = Usual)
    {
        using var shown = Registry.CurrentUser.OpenSubKey($@"{root}\Microsoft\Windows\CurrentVersion\ApplicationAssociationToasts", writable: true);
        shown?.DeleteValue($"{Id}_{scheme}", throwOnMissingValue: false);
    }

    /// Whether the person chose OmniGraft for them. Null when Windows doesn't say.
    public bool? IsChosen() => Chosen() is { } id ? Id.Equals(id, StringComparison.OrdinalIgnoreCase) : null;
    public bool IsClaudeGraft() => ClaudeGraft.Equals(Chosen(), StringComparison.OrdinalIgnoreCase);

    private string? Chosen()
    {
        try
        {
            var asked = (IApplicationAssociationRegistration)new ApplicationAssociationRegistration();
            return asked.QueryCurrentDefault(scheme, 1, 1, out var id) < 0 ? null : id;
        }
        catch (Exception e) when (e is COMException or InvalidCastException) { return null; }
    }

    private string? Said(string root)
    {
        using var command = Registry.CurrentUser.OpenSubKey(Class(root) + @"\shell\open\command");
        return command?.GetValue("") as string;
    }

    internal static string? ExeOf(string command) => command.StartsWith('"') && command.IndexOf('"', 1) is > 1 and var end ? command[1..end] : null;

    /// So that the settings of Windows show it at once.
    private static void Tell(string root) { if (root == Usual) SHChangeNotify(0x08000000, 0, 0, 0); }

    [DllImport("shell32.dll")] private static extern void SHChangeNotify(int what, uint flags, nint one, nint two);

    [ComImport, Guid("591209c7-767b-42b2-9fba-44ee4615f2c7")]
    private class ApplicationAssociationRegistration;

    [ComImport, Guid("4e530b0a-e611-4c77-a3ac-9031d022281b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IApplicationAssociationRegistration
    {
        /// Type 1 is a kind of link, and level 1 what really counts now.
        [PreserveSig] int QueryCurrentDefault([MarshalAs(UnmanagedType.LPWStr)] string query, int type, int level, [MarshalAs(UnmanagedType.LPWStr)] out string id);
    }
}
