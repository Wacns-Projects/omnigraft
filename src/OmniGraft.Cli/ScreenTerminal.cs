using System.Runtime.InteropServices;
using OmniGraft.Core;

/// <summary>What the full-screen view needs of a terminal.</summary>
internal interface ITerminal
{
    (int Width, int Height) Size { get; }
    bool HasKey { get; }
    ConsoleKeyInfo ReadKey();
    void Write(string text);
}

/// <summary>A page of its own in this terminal, so that what was there is back afterwards, with the cursor and the modes of before.</summary>
internal sealed partial class ScreenTerminal : ITerminal, IDisposable
{
    private const string Instead = "Use the ordinary commands instead: omnigraft list, omnigraft usage and omnigraft settings.";
    private readonly nint output = GetStdHandle(-11), input = GetStdHandle(-10);
    private readonly int outputMode, inputMode;
    private readonly bool hadCursor;
    private int isOpen = 1;

    public ScreenTerminal()
    {
        if (Console.IsInputRedirected || Console.IsOutputRedirected) throw new GraftException("The full-screen view needs a terminal, and what it shows can't go into a file or to another program. " + Instead);
        if (!GetConsoleMode(output, out outputMode) || !GetConsoleMode(input, out inputMode)) throw new GraftException("This terminal can't show the full-screen view. " + Instead);
        hadCursor = Console.CursorVisible;
        // Without this mode, an older console would print the codes instead of obeying them.
        if (!SetConsoleMode(output, outputMode | 1 | 4)) throw new GraftException("This console is too old for the full-screen view. " + Instead);
        // Also when something on another thread goes wrong, or the program is ended in some other orderly way.
        AppDomain.CurrentDomain.UnhandledException += (_, _) => Dispose();
        AppDomain.CurrentDomain.ProcessExit += (_, _) => Dispose();
        // Without going on in the next line, so that a sign that is wider than it was counted can't move the page.
        Write("\e[?1049h\e[?25l\e[?7l\e[2J");
    }

    public (int, int) Size => (Console.WindowWidth, Console.WindowHeight);
    public bool HasKey => Console.KeyAvailable;
    public ConsoleKeyInfo ReadKey() => Console.ReadKey(true);

    /// As it is, whatever letters the code page of an older console has.
    public void Write(string text)
    {
        for (var from = 0; from < text.Length;)
        {
            if (!WriteConsoleW(output, text[from..Math.Min(text.Length, from + 8000)], Math.Min(text.Length - from, 8000), out var written, 0) || written == 0) throw new IOException("The terminal is gone.");
            from += written;
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref isOpen, 0) == 0) return;
        try { Write("\e[0m" + ((outputMode & 2) != 0 ? "\e[?7h" : "") + "\e[?1049l" + (hadCursor ? "\e[?25h" : "")); }
        catch (IOException) { }
        SetConsoleMode(output, outputMode);
        SetConsoleMode(input, inputMode);
    }

    [DllImport("kernel32.dll")] private static extern nint GetStdHandle(int which);
    [DllImport("kernel32.dll")] private static extern bool GetConsoleMode(nint handle, out int mode);
    [DllImport("kernel32.dll")] private static extern bool SetConsoleMode(nint handle, int mode);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool WriteConsoleW(nint handle, string text, int length, out int written, nint reserved);
}
