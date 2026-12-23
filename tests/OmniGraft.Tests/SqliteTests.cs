using System.Runtime.InteropServices;
using System.Text;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

public sealed class SqliteTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "og-sqlite-" + Guid.NewGuid().ToString("N"));
    public SqliteTests() => Directory.CreateDirectory(root);
    public void Dispose() => Directory.Delete(root, true);

    /// The app that owns the database. Only the tests can write. It has a copy of the dll to itself, because within one copy
    /// SQLite shares its files between connections, which two programs can't.
    private sealed class Writer : IDisposable
    {
        private const string Copy = "og-sqlite-of-the-app.dll";
        private nint connection;

        static Writer() => File.Copy(Path.Combine(Environment.SystemDirectory, "winsqlite3.dll"), Path.Combine(AppContext.BaseDirectory, Copy), overwrite: true);

        public Writer(string file, params string[] sql)
        {
            // Reads, writes and makes the file.
            Assert.Equal(0, sqlite3_open_v2(Encoding.UTF8.GetBytes(file + '\0'), out connection, 6, 0));
            foreach (var one in sql) Do(one);
        }

        public void Do(string sql) => Assert.Equal(0, sqlite3_exec(connection, Encoding.UTF8.GetBytes(sql + '\0'), 0, 0, 0));
        public void Dispose() { sqlite3_close_v2(connection); connection = 0; }

        [DllImport(Copy)] private static extern int sqlite3_open_v2(byte[] file, out nint connection, int flags, nint system);
        [DllImport(Copy)] private static extern int sqlite3_exec(nint connection, byte[] sql, nint use, nint data, nint error);
        [DllImport(Copy)] private static extern int sqlite3_close_v2(nint connection);
    }

    private const string Log = "PRAGMA journal_mode = WAL", Table = "CREATE TABLE chats (id TEXT, title TEXT, size INTEGER)";
    private const string One = "INSERT INTO chats VALUES ('a', 'First', 1)", Two = "INSERT INTO chats VALUES ('b', 'Second', 2)";

    private string New(string name = "chats.sqlite") => Path.Combine(root, name);

    private string Closed(string name = "chats.sqlite")
    {
        using (new Writer(New(name), Log, Table, One)) { }
        Assert.False(File.Exists(New(name) + "-wal"));
        return New(name);
    }

    /// An app that has saved the second chat only in the log so far.
    private Writer Busy(string file)
    {
        var writer = new Writer(file, Log, Table, One, "PRAGMA wal_checkpoint(TRUNCATE)", Two);
        Assert.True(new FileInfo(file + "-wal").Length > 0);
        return writer;
    }

    /// What an app leaves behind when it is ended.
    private string LeftBehind(params string[] endings)
    {
        var (from, to) = (New("running.sqlite"), New("left.sqlite"));
        using (Busy(from))
        {
            foreach (var ending in endings)
            {
                using var stream = new FileStream(from + ending, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var copy = File.Create(to + ending);
                stream.CopyTo(copy);
            }
        }
        return to;
    }

    private static byte[] Bytes(string file)
    {
        using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1);
        // The rest of the shared file is locked in part, and what a reader could change comes first.
        var bytes = new byte[file.EndsWith("-shm") ? Math.Min(120, stream.Length) : stream.Length];
        stream.ReadExactly(bytes);
        return bytes;
    }

    private Dictionary<string, string> Everything() =>
        Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).ToDictionary(f => f, f => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Bytes(f))));

    /// Neither a new file nor a changed one.
    private T Unchanged<T>(Func<T> read)
    {
        var before = Everything();
        var result = read();
        Assert.Equal(before, Everything());
        return result;
    }

    private List<string?> Titles(string file) => Unchanged(() =>
    {
        var before = Directory.GetFiles(root);
        using var database = Sqlite.Open(file);
        var titles = database.Read("SELECT title FROM chats ORDER BY id", row => row.Text(0));
        Assert.Equal(before, Directory.GetFiles(root));
        return titles;
    });

    private IOException Refused(string file) => Unchanged(() => Assert.ThrowsAny<IOException>(() => Sqlite.Open(file)));

    [Fact]
    public void AClosedDatabaseIsReadWithoutANewFile() => Assert.Equal(["First"], Titles(Closed()));

    [Fact]
    public void WhatIsOnlyInTheLogIsReadWhileTheAppIsOpen()
    {
        using var app = Busy(New());
        Assert.Equal(["First", "Second"], Titles(New()));
        // And the app goes on as before.
        app.Do("INSERT INTO chats VALUES ('c', 'Third', 3)");
        Assert.Equal(["First", "Second", "Third"], Titles(New()));
    }

    [Fact]
    public void AChangeThatIsNotFinishedIsLeftOut()
    {
        using var app = Busy(New());
        app.Do("BEGIN IMMEDIATE");
        app.Do("INSERT INTO chats VALUES ('c', 'Third', 3)");
        Assert.Equal(["First", "Second"], Titles(New()));
    }

    [Fact]
    public void TheAppCanCloseWhileItIsRead()
    {
        var app = Busy(New());
        using (var database = Sqlite.Open(New()))
        {
            app.Dispose();
            Assert.Equal(2, database.Read("SELECT id FROM chats", row => row.Text(0)).Count);
        }
        Assert.Equal(["First", "Second"], Titles(New()));
    }

    [Fact]
    public void TheLogOfAnAppThatWasEndedIsReadAndStays() => Assert.Equal(["First", "Second"], Titles(LeftBehind("", "-wal", "-shm")));

    [Fact]
    public void ALogWithoutItsSharedFileIsRefusedInsteadOfGivingOldRows() => Refused(LeftBehind("", "-wal"));

    [Fact]
    public void AnEmptyLogBesideAClosedDatabaseIsNoHindrance()
    {
        File.WriteAllBytes(Closed() + "-wal", []);
        Assert.Equal(["First"], Titles(New()));
    }

    [Fact]
    public void AnEmptyLogOfAnOpenAppIsNoHindrance()
    {
        using var app = Busy(New());
        app.Do("PRAGMA wal_checkpoint(TRUNCATE)");
        Assert.Equal(0, new FileInfo(New() + "-wal").Length);
        Assert.Equal(["First", "Second"], Titles(New()));
    }

    [Fact]
    public void WhatTheAppSavesWhileItIsReadIsSeenAlsoAfterItEmptiedItsLog()
    {
        using var app = Busy(New());
        app.Do("PRAGMA wal_checkpoint(TRUNCATE)");
        using var database = Sqlite.Open(New());
        List<string?> Now() => database.Read("SELECT id FROM chats ORDER BY id", row => row.Text(0));
        Assert.Equal(["a", "b"], Now());
        app.Do("INSERT INTO chats VALUES ('c', 'Third', 3)");
        Assert.Equal(["a", "b", "c"], Now());
    }

    /// Nothing tells SQLite of these changes, as there was no app to share files with.
    [Theory]
    [InlineData(Log, false)]
    [InlineData(Log, true)]
    [InlineData("PRAGMA journal_mode = DELETE", false)]
    [InlineData("PRAGMA journal_mode = DELETE", true)]
    public void AnAppThatStartsWhileItsDatabaseIsReadGivesNoOldRows(string mode, bool closesAgain)
    {
        using (new Writer(New(), mode, Table, One)) { }
        using var database = Sqlite.Open(New());
        Assert.Single(database.Read("SELECT id FROM chats", row => row.Text(0)));
        var app = new Writer(New(), Two);
        if (closesAgain) app.Dispose();
        Assert.ThrowsAny<IOException>(() => database.Read("SELECT id FROM chats", row => row.Text(0)));
        app.Dispose();
        Assert.Equal(["First", "Second"], Titles(New()));
    }

    [Fact]
    public void ABrokenFileIsRefused()
    {
        File.WriteAllText(New("text.sqlite"), new string('x', 5000));
        Refused(New("text.sqlite"));
        File.WriteAllBytes(New("cut.sqlite"), Bytes(Closed())[..4096]);
        Unchanged(() => Assert.ThrowsAny<IOException>(() =>
        {
            using var database = Sqlite.Open(New("cut.sqlite"));
            return database.Read("SELECT title FROM chats", row => row.Text(0));
        }));
    }

    [Fact]
    public void AMissingFileIsRefusedAndNotMade()
    {
        Refused(New());
        Refused(Path.Combine(root, "nowhere", "chats.sqlite"));
        Refused(root);
    }

    [Fact]
    public void AFileThatNobodyElseMayOpenIsRefusedUntilItIsFree()
    {
        Closed();
        using (new FileStream(New(), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            Assert.ThrowsAny<IOException>(() => Sqlite.Open(New()));
        Assert.Equal(["First"], Titles(New()));
        using (new FileStream(New() + "-wal", FileMode.Create, FileAccess.ReadWrite, FileShare.None))
            Assert.DoesNotContain(root, Assert.ThrowsAny<IOException>(() => Sqlite.Open(New())).ToString());
    }

    [Fact]
    public void AHalfWrittenDatabaseWithoutALogIsRefused()
    {
        using (new Writer(New(), "PRAGMA journal_mode = PERSIST", Table, One)) { }
        // The journal is kept, but nothing is under way.
        Assert.True(new FileInfo(New() + "-journal").Length > 0);
        Assert.Equal(["First"], Titles(New()));
        File.WriteAllBytes(New() + "-journal", [0xd9, 0xd5, 0x05, 0xf9]);
        Refused(New());
    }

    [Theory]
    [InlineData("a#b%20c%.sqlite")]
    [InlineData("Größe & محادثات 会話 👋.sqlite")]
    [InlineData("a b+c='d';mode=rw&x.sqlite")]
    public void AnyNameCanBeRead(string name)
    {
        Closed(name);
        Assert.Equal(["First"], Titles(New(name)));
        // The only way a ? gets into a path on Windows.
        Assert.Equal(["First"], Titles(@"\\?\" + New(name)));
        using var app = new Writer(New(name), Two);
        Assert.Equal(["First", "Second"], Titles(New(name)));
        Assert.Equal(["First", "Second"], Titles(@"\\?\" + New(name)));
    }

    [Fact]
    public void AQuestionMarkInTheNameDoesNotBecomeAnOption() =>
        Assert.ThrowsAny<IOException>(() => Sqlite.Open(Closed() + "?mode=rwc"));

    [Fact]
    public void TablesAndColumnsCanBeLookedFor()
    {
        using var database = Sqlite.Open(Closed());
        Assert.True(database.HasTable("chats"));
        Assert.True(database.HasTable("Chats"));
        Assert.False(database.HasTable("chat"));
        Assert.False(database.HasTable("chats' OR '1' = '1"));
        Assert.True(database.HasColumn("chats", "title"));
        Assert.True(database.HasColumn("CHATS", "Title"));
        Assert.False(database.HasColumn("chats", "name"));
        Assert.False(database.HasColumn("chat", "title"));
    }

    [Fact]
    public void ValuesComeAsTheyWereSaved()
    {
        using (new Writer(New(), "CREATE TABLE v (a, b, c, d, e, f, g)", "INSERT INTO v VALUES ('Größe 会話 👋', '', 9007199254740993, 1.5, NULL, x'00ff', '7')")) { }
        using var database = Sqlite.Open(New());
        database.Read("SELECT * FROM v", row =>
        {
            Assert.Equal("Größe 会話 👋", row.Text(0));
            Assert.Null(row.Number(0));
            Assert.Null(row.Real(0));
            Assert.Equal("", row.Text(1));
            Assert.Equal(9007199254740993, row.Number(2));
            Assert.Equal("9007199254740993", row.Text(2));
            Assert.Equal(1.5, row.Real(3));
            Assert.Equal(1, row.Number(3));
            Assert.Null(row.Text(4));
            Assert.Null(row.Number(4));
            Assert.Null(row.Real(4));
            Assert.Null(row.Text(5));
            Assert.Equal("7", row.Text(6));
            Assert.Null(row.Text(7));
            return true;
        });
    }

    [Fact]
    public void ValuesInAQuestionStayValues()
    {
        using var database = Sqlite.Open(Closed());
        const string odd = "'); DROP TABLE chats; -- ü 👋\0end";
        Assert.Equal([(odd, "", 5L, long.MinValue, 2.5, null)],
            database.Read("SELECT ?, ?, ?, ?, ?, ?", row => (row.Text(0), row.Text(1), row.Number(2), row.Number(3), row.Real(4), row.Text(5)), odd, "", 5, long.MinValue, 2.5, null));
        Assert.Equal(["First"], database.Read("SELECT title FROM chats WHERE id = ? AND size = ?", row => row.Text(0), "a", 1));
        Assert.Empty(database.Read("SELECT title FROM chats WHERE id = ?", row => row.Text(0), "a' OR 1 = 1"));
    }

    [Fact]
    public void AQuestionThatFailsSaysWhyWithoutTheFolderOrAValue()
    {
        using var database = Sqlite.Open(Closed());
        var error = Assert.ThrowsAny<IOException>(() => database.Read("SELECT nothing FROM chats WHERE id = ?", row => row.Text(0), "secret"));
        Assert.Contains("nothing", error.Message);
        Assert.Contains("chats.sqlite", error.Message);
        Assert.DoesNotContain("secret", error.Message);
        Assert.DoesNotContain(root, error.ToString());
        Assert.ThrowsAny<IOException>(() => database.Read("SELECT 1", row => row.Number(0), "too many"));
        // It can still be asked something else.
        Assert.Equal(["First"], database.Read("SELECT title FROM chats", row => row.Text(0)));
    }

    [Fact]
    public void NothingCanBeWritten()
    {
        using var app = Busy(New());
        using var database = Sqlite.Open(New());
        Unchanged(() => Assert.ThrowsAny<IOException>(() => database.Read(Two, row => row.Text(0))));
    }

    [Fact]
    public void ARowReaderThatFailsLeavesNothingOpen()
    {
        using (var database = Sqlite.Open(Closed()))
            Assert.Throws<FormatException>(() => database.Read<int>("SELECT 1", _ => throw new FormatException()));
        // Windows would refuse this while the database is open.
        File.Delete(New());
    }
}
