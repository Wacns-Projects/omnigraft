using System.Runtime.InteropServices;
using System.Text;

namespace OmniGraft.Core;

/// <summary>Reads a database of another app with the SQLite that is part of Windows. It never changes the database and leaves
/// no file beside it. Whatever goes wrong is an IOException, so that the caller can use the app's other files instead. Its
/// message names the database, but never a folder or a value.</summary>
internal sealed class Sqlite : IDisposable
{
    private readonly Connection connection;
    private readonly string path, name;
    /// Only without an app to share files with. Then SQLite looks for no changes, so Read does.
    private readonly FileStream? alone;
    private readonly (long Length, DateTime Written) asOpened;

    /// Keep it open only for a few short questions: the app can't tidy up its files meanwhile.
    public static Sqlite Open(string path)
    {
        var name = Path.GetFileName(path);
        if (!File.Exists(path)) throw new FileNotFoundException(Phrase.Of($"The database {name} isn't there."));
        try
        {
            if (IsHalfWritten(path + "-journal", name)) throw new IOException(Phrase.Of($"The database {name} is being changed."));
            // Held until SQLite has it open too. Were the app to close and remove it in between, SQLite would make a new one.
            using var log = OpenIfThere(path + "-wal", name);
            // The shared file is neither made nor changed. An empty log needs it too, as the app can write again at any moment.
            if (log is not null && File.Exists(path + "-shm")) return new(path, name, "readonly_shm=1");
            // "immutable" would miss what is only in the log, without a word.
            if (log?.Length > 0) throw new IOException(Phrase.Of($"The database {name} can't be read without changing it."));
            // Nobody has it open, and only "immutable" keeps SQLite from making the files to share.
            var alone = OpenIfThere(path, name) ?? throw new FileNotFoundException(Phrase.Of($"The database {name} isn't there."));
            try { return new(path, name, "immutable=1", alone); }
            catch { alone.Dispose(); throw; }
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { throw new IOException(Phrase.Of("This Windows has no SQLite that OmniGraft can use."), e); }
    }

    private Sqlite(string path, string name, string how, FileStream? alone = null)
    {
        (this.path, this.name, this.alone) = (path, name, alone);
        if (alone is not null) asOpened = Now(alone);
        // Escaped as a whole, or # ? and % would mean something else.
        var code = sqlite3_open_v2(Utf8($"file:{Uri.EscapeDataString(path)}?mode=ro&{how}"), out connection, ReadOnly | IsUri | OneAtATime, 0);
        try
        {
            Check(code);
            sqlite3_busy_timeout(connection, 1000);
            // Sorting could otherwise put titles into a temporary file.
            Read("PRAGMA temp_store = MEMORY", _ => 0);
            // Opening alone reads nothing, so a broken file would only show later.
            Read("SELECT count(*) FROM sqlite_master", _ => 0);
        }
        catch { connection.Dispose(); throw; }
    }

    public void Dispose()
    {
        connection.Dispose();
        alone?.Dispose();
    }

    /// From the open file, because a folder's list tells of changes late.
    private static (long, DateTime) Now(FileStream file) => (file.Length, File.GetLastWriteTimeUtc(file.SafeFileHandle));

    /// An app has opened the database since. What was read may be old, or half old and half new.
    private void RefuseIfChanged()
    {
        if (alone is null) return;
        using var log = OpenIfThere(path + "-wal", name);
        if (log?.Length > 0 || IsHalfWritten(path + "-journal", name) || Now(alone) != asOpened) throw new IOException(Phrase.Of($"The database {name} is being changed."));
    }

    public bool HasTable(string table) =>
        Read("SELECT 1 FROM sqlite_master WHERE type IN ('table', 'view') AND name = ? COLLATE NOCASE", _ => 1, table).Count > 0;

    public bool HasColumn(string table, string column) =>
        Read("SELECT 1 FROM pragma_table_info(?) WHERE name = ? COLLATE NOCASE", _ => 1, table, column).Count > 0;

    /// Values take the place of each ? in turn. They are never put into the text of the question.
    public List<T> Read<T>(string sql, RowReader<T> use, params object?[] values)
    {
        var text = Utf8(sql);
        nint statement = 0;
        try
        {
            Check(sqlite3_prepare_v2(connection, text, text.Length, out statement, 0));
            for (var i = 0; i < values.Length; i++) Check(Bind(statement, i + 1, values[i]));
            var rows = new List<T>();
            int code;
            while ((code = sqlite3_step(statement)) == HasRow) rows.Add(use(new(statement)));
            if (code != Done) Check(code);
            RefuseIfChanged();
            return rows;
        }
        finally { sqlite3_finalize(statement); }
    }

    private static int Bind(nint statement, int place, object? value)
    {
        switch (value)
        {
            case null: return sqlite3_bind_null(statement, place);
            case string text:
                var bytes = Utf8(text);
                // -1 lets SQLite keep a copy.
                return sqlite3_bind_text(statement, place, bytes, bytes.Length - 1, -1);
            case int number: return sqlite3_bind_int64(statement, place, number);
            case long number: return sqlite3_bind_int64(statement, place, number);
            case double number: return sqlite3_bind_double(statement, place, number);
            default: throw new ArgumentException($"A database can't be asked for a {value.GetType().Name}.");
        }
    }

    private void Check(int code)
    {
        if (code != 0) throw new IOException(Phrase.Of($"The database {name} can't be read: {Marshal.PtrToStringUTF8(sqlite3_errmsg(connection))} ({code})."));
    }

    /// Changes that were not finished, or not yet. A journal that is kept for later begins with a zero.
    private static bool IsHalfWritten(string journal, string name)
    {
        using var file = OpenIfThere(journal, name);
        return file?.ReadByte() > 0;
    }

    private static FileStream? OpenIfThere(string file, string name)
    {
        try { return new(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1); }
        catch (FileNotFoundException) { return null; }
        // Windows' own words have the whole path in them.
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new IOException(Phrase.Of($"The database {name} is in use or can't be opened.")); }
    }

    private static byte[] Utf8(string text) => Encoding.UTF8.GetBytes(text + '\0');

    public delegate T RowReader<out T>(Row row);

    /// <summary>One row, which is gone when the next one comes. Columns count from 0, and a missing value is null.</summary>
    public readonly ref struct Row(nint statement)
    {
        public string? Text(int column)
        {
            if (sqlite3_column_type(statement, column) is IsNull or IsBlob) return null;
            // First the text and then its length, which is that of the text only then.
            var text = sqlite3_column_text(statement, column);
            return text == 0 ? null : Marshal.PtrToStringUTF8(text, sqlite3_column_bytes(statement, column));
        }

        /// Null too when it is text, which SQLite would take for 0.
        public long? Number(int column) =>
            sqlite3_column_type(statement, column) is IsWhole or IsReal ? sqlite3_column_int64(statement, column) : null;

        public double? Real(int column) =>
            sqlite3_column_type(statement, column) is IsWhole or IsReal ? sqlite3_column_double(statement, column) : null;
    }

    private sealed class Connection() : SafeHandle(0, true)
    {
        public override bool IsInvalid => handle == 0;
        protected override bool ReleaseHandle() => sqlite3_close_v2(handle) == 0;
    }

    private const int ReadOnly = 0x1, IsUri = 0x40, OneAtATime = 0x10000;
    private const int HasRow = 100, Done = 101;
    private const int IsWhole = 1, IsReal = 2, IsBlob = 4, IsNull = 5;

    // Only the one in Windows' own folder, never one that lies beside the app.
    private const string Dll = "winsqlite3.dll";
    private const DllImportSearchPath Windows = DllImportSearchPath.System32;
    [DllImport(Dll), DefaultDllImportSearchPaths(Windows)] private static extern int sqlite3_open_v2(byte[] file, out Connection connection, int flags, nint system);
    [DllImport(Dll), DefaultDllImportSearchPaths(Windows)] private static extern int sqlite3_close_v2(nint connection);
    [DllImport(Dll), DefaultDllImportSearchPaths(Windows)] private static extern int sqlite3_busy_timeout(Connection connection, int milliseconds);
    [DllImport(Dll), DefaultDllImportSearchPaths(Windows)] private static extern nint sqlite3_errmsg(Connection connection);
    [DllImport(Dll), DefaultDllImportSearchPaths(Windows)] private static extern int sqlite3_prepare_v2(Connection connection, byte[] sql, int length, out nint statement, nint rest);
    [DllImport(Dll), DefaultDllImportSearchPaths(Windows)] private static extern int sqlite3_step(nint statement);
    [DllImport(Dll), DefaultDllImportSearchPaths(Windows)] private static extern int sqlite3_finalize(nint statement);
    [DllImport(Dll), DefaultDllImportSearchPaths(Windows)] private static extern int sqlite3_bind_null(nint statement, int place);
    [DllImport(Dll), DefaultDllImportSearchPaths(Windows)] private static extern int sqlite3_bind_int64(nint statement, int place, long value);
    [DllImport(Dll), DefaultDllImportSearchPaths(Windows)] private static extern int sqlite3_bind_double(nint statement, int place, double value);
    [DllImport(Dll), DefaultDllImportSearchPaths(Windows)] private static extern int sqlite3_bind_text(nint statement, int place, byte[] text, int length, nint keep);
    [DllImport(Dll), DefaultDllImportSearchPaths(Windows)] private static extern int sqlite3_column_type(nint statement, int column);
    [DllImport(Dll), DefaultDllImportSearchPaths(Windows)] private static extern long sqlite3_column_int64(nint statement, int column);
    [DllImport(Dll), DefaultDllImportSearchPaths(Windows)] private static extern double sqlite3_column_double(nint statement, int column);
    [DllImport(Dll), DefaultDllImportSearchPaths(Windows)] private static extern nint sqlite3_column_text(nint statement, int column);
    [DllImport(Dll), DefaultDllImportSearchPaths(Windows)] private static extern int sqlite3_column_bytes(nint statement, int column);
}
