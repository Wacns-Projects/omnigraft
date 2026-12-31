using System.Diagnostics;

namespace OmniGraft.Core;

/// <summary>A program that opens a whole folder, such as Visual Studio Code.</summary>
public sealed record Editor(string Name, string File);

/// <summary>Finds the editors on this PC in the places they install themselves to. Nothing is started for it.</summary>
public static class Editors
{
    private static readonly (string Exe, string Name)[] Known =
    [
        ("Code.exe", "Visual Studio Code"), ("Code - Insiders.exe", "Visual Studio Code Insiders"), ("Cursor.exe", "Cursor"), ("Windsurf.exe", "Windsurf"), ("VSCodium.exe", "VSCodium"), ("Zed.exe", "Zed"),
        ("sublime_text.exe", "Sublime Text"), ("devenv.exe", "Visual Studio"), ("rider64.exe", "Rider"), ("idea64.exe", "IntelliJ IDEA"), ("pycharm64.exe", "PyCharm"), ("webstorm64.exe", "WebStorm"),
        ("phpstorm64.exe", "PhpStorm"), ("goland64.exe", "GoLand"), ("clion64.exe", "CLion"), ("rubymine64.exe", "RubyMine"), ("rustrover64.exe", "RustRover"), ("studio64.exe", "Android Studio"),
    ];

    public static IReadOnlyList<Editor> Find() => Find(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles));

    /// In the order of the list, each once.
    internal static IReadOnlyList<Editor> Find(string local, string programs)
    {
        var own = Path.Combine(local, "Programs");
        var places = new List<string>();
        foreach (var root in new[] { own, programs })
            places.AddRange(new[] { "Microsoft VS Code", "Microsoft VS Code Insiders", "cursor", "Windsurf", "VSCodium", "Zed", "Sublime Text", @"Android\Android Studio\bin" }.Select(p => Path.Combine(root, p)));
        // These have the version in the name of the folder, and the newest counts.
        foreach (var maker in new[] { own, Path.Combine(programs, "JetBrains") }) places.AddRange(Below(maker).Select(f => Path.Combine(f, "bin")));
        places.AddRange(Below(Path.Combine(programs, "Microsoft Visual Studio")).SelectMany(Below).Select(f => Path.Combine(f, "Common7", "IDE")));
        return [.. Known.Select(k => (k.Name, File: places.Select(p => Path.Combine(p, k.Exe)).FirstOrDefault(File.Exists))).Where(e => e.File is not null).Select(e => new Editor(e.Name, e.File!))];
    }

    private static IEnumerable<string> Below(string folder)
    {
        try { return Directory.Exists(folder) ? [.. Directory.GetDirectories(folder).OrderDescending(StringComparer.OrdinalIgnoreCase)] : []; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }

    /// One that the person chose has the name of its file.
    public static Editor Named(string file) => new(Known.FirstOrDefault(k => k.Exe.Equals(Path.GetFileName(file), StringComparison.OrdinalIgnoreCase)).Name ?? Path.GetFileNameWithoutExtension(file), file);

    public static string? Problem(string file) => !Path.IsPathFullyQualified(file) || !StartFolder.IsOnDrive(file) || !file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? Phrase.Of("Choose a program that ends in .exe, on a drive of this PC.")
        : File.Exists(file) ? null : Phrase.Of($"{file} isn’t there any more.");

    public static ProcessStartInfo Plan(string file, string folder)
    {
        if ((Problem(file) ?? ProjectList.Problem(folder)) is { } problem) throw new GraftException(problem);
        var start = new ProcessStartInfo(file) { UseShellExecute = false, WorkingDirectory = folder, ArgumentList = { folder } };
        // With it, an editor made with Electron would start as something else.
        start.Environment.Remove("ELECTRON_RUN_AS_NODE");
        return start;
    }
}
