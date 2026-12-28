using OmniGraft.Core;

namespace OmniGraft.App;

internal partial class DemoBackend
{
    /// Nothing on the disk is looked at, as the files are made up.
    public MadeLook LookAtMade(MadeFile file, IReadOnlySet<string> allowed) =>
        !file.IsClear ? new(MadeState.Unclear)
        : file.Path.StartsWith(@"\\", StringComparison.Ordinal) && !allowed.Contains(@"\\office-nas") ? new(MadeState.Network, @"\\office-nas")
        : new(file.Name switch { "old-cart.ts" => MadeState.Gone, "cart.ts" or "prices.csv" => MadeState.Changed, "backup.json" => MadeState.NoDrive, _ => MadeState.Same }, Real: file.Path);

    public void OpenMade(MadeFile file, IReadOnlySet<string> allowed) { }
    public void ShowMade(MadeFile file, IReadOnlySet<string> allowed) { }
}

internal static partial class DemoFiles
{
    /// One of each kind that is easy to get wrong.
    public static IReadOnlyList<MadeFile> Of(Chat chat, bool many = false)
    {
        if (chat.Home.IsExport || chat.Folder.Length == 0) return [];
        var at = chat.Last;
        var files = new List<MadeFile>();
        void Add(string path, bool isClear = true) => files.Add(new(path, at = at.AddMinutes(-3), isClear));
        Add($@"{chat.Folder}\src\cart.ts");
        if (chat.Helper is not null) return files;
        Add($@"{chat.Folder}\src\cart.test.ts");
        Add($@"{chat.Folder}\src\old-cart.ts");
        Add($@"{chat.Folder}\docs\How discounts are added up.md");
        Add($@"{chat.Folder}\docs\prices.csv");
        Add($@"{chat.Folder}\docs\ملخص التغييرات التي أجريت على صفحة الدفع وحساب الخصومات في المتجر.docx");
        Add($@"{chat.Folder}\notes.txt");
        Add(@"\\office-nas\shared\reports\totals.xlsx");
        Add(@"E:\Backups\backup.json");
        Add("report?.txt", isClear: false);
        for (var i = 1; many && i <= 1200; i++) Add($@"{chat.Folder}\src\pages\part-{i / 40 + 1}\page-{i}.ts");
        return files;
    }
}
