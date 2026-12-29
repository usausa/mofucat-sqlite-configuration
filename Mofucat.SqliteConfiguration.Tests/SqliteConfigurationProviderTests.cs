namespace Mofucat.SqliteConfiguration.Tests;

public sealed class SqliteConfigurationProviderTests
{
    [Fact]
    public void NewTableUsesCaseInsensitivePrimaryKey()
    {
        using var db = new TemporarySqliteDatabase();
        using var root = CreateConfiguration(db.Path);

        using var con = OpenConnection(db.Path);
        InsertRow(con, "MyKey", "1");

        var exception = Assert.Throws<SqliteException>(() => InsertRow(con, "myKey", "2"));

        Assert.Contains("UNIQUE", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task UpdateAndDeleteAsyncUpdatesDatabaseAndConfiguration()
    {
        using var db = new TemporarySqliteDatabase();
        using var root = CreateConfiguration(db.Path);
        var configurationOperator = root.GetConfigurationOperator();
        var cancel = TestContext.Current.CancellationToken;

        await configurationOperator.UpdateAsync("Dynamic:Value1", "Updated", cancel);

        Assert.Equal("Updated", root["dynamic:value1"]);
        Assert.Equal("Updated", GetValue(db.Path, "Dynamic:Value1"));

        await configurationOperator.DeleteAsync("Dynamic:Value1", cancel);

        Assert.Null(root["Dynamic:Value1"]);
        Assert.Null(GetValue(db.Path, "Dynamic:Value1"));
    }

    [Fact]
    public async Task BulkUpdateAndDeleteAsyncUpdatesDatabaseAndConfiguration()
    {
        using var db = new TemporarySqliteDatabase();
        using var root = CreateConfiguration(db.Path);
        var configurationOperator = root.GetConfigurationOperator();

        await configurationOperator.BulkUpdateAsync(
            new KeyValuePair<string, object?>("Feature:A", true),
            new KeyValuePair<string, object?>("Feature:B", false));

        Assert.Equal("true", root["Feature:A"]);
        Assert.Equal("false", root["Feature:B"]);

        await configurationOperator.BulkDeleteAsync("Feature:A", "Feature:B");

        Assert.Null(root["Feature:A"]);
        Assert.Null(root["Feature:B"]);
    }

    [Fact]
    public async Task BulkUpdateAndDeleteAsyncAcceptsLazy()
    {
        using var db = new TemporarySqliteDatabase();
        using var root = CreateConfiguration(db.Path);
        var configurationOperator = root.GetConfigurationOperator();
        var cancel = TestContext.Current.CancellationToken;

        await configurationOperator.BulkUpdateAsync(CreateEntries(), cancel);

        Assert.Equal("1", root["Lazy:A"]);
        Assert.Equal("2", root["Lazy:B"]);

        await configurationOperator.BulkDeleteAsync(CreateKeys(), cancel);

        Assert.Null(root["Lazy:A"]);
        Assert.Null(root["Lazy:B"]);
    }

    [Fact]
    public async Task ReloadAsyncReflectsExternalDatabaseChanges()
    {
        using var db = new TemporarySqliteDatabase();
        using var root = CreateConfiguration(db.Path);
        var configurationOperator = root.GetConfigurationOperator();
        var cancel = TestContext.Current.CancellationToken;

        await using (var con = OpenConnection(db.Path))
        {
            InsertRow(con, "External:Value", "42");
        }

        Assert.Null(root["External:Value"]);

        await configurationOperator.ReloadAsync(cancel);

        Assert.Equal("42", root["External:Value"]);
    }

    [Fact]
    public async Task ConcurrentReadAndUpdateDoesNotThrow()
    {
        using var db = new TemporarySqliteDatabase();
        using var root = CreateConfiguration(db.Path);
        var configurationOperator = root.GetConfigurationOperator();
        var cancel = TestContext.Current.CancellationToken;

        await configurationOperator.UpdateAsync("Stress:Key", "initial", cancel);

        var readerTask = Task.Run(
            async () =>
            {
                for (var i = 0; i < 2000; i++)
                {
                    cancel.ThrowIfCancellationRequested();
                    // ReSharper disable once AccessToDisposedClosure
                    _ = root["Stress:Key"];
                    await Task.Yield();
                }
            },
            cancel);

        var writerTask = Task.Run(
            async () =>
            {
                for (var i = 0; i < 100; i++)
                {
                    cancel.ThrowIfCancellationRequested();
                    await configurationOperator.UpdateAsync("Stress:Key", i.ToString(CultureInfo.InvariantCulture), cancel).ConfigureAwait(true);
                }
            },
            cancel);

        await Task.WhenAll(readerTask, writerTask).ConfigureAwait(true);

        Assert.Equal("99", root["Stress:Key"]);
    }

    [Fact]
    public async Task UpdateAsyncWithObjectUsesInvariantCultureForDouble()
    {
        var previousCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("de-DE");

            using var db = new TemporarySqliteDatabase();
            using var root = CreateConfiguration(db.Path);
            var configurationOperator = root.GetConfigurationOperator();
            var cancel = TestContext.Current.CancellationToken;

            await configurationOperator.UpdateAsync("Culture:Double", 3.14, cancel);

            var stored = (string?)GetValue(db.Path, "Culture:Double");
            Assert.Equal("3.14", stored);
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
        }
    }

    [Fact]
    public async Task UpdateAsyncWithObjectUsesInvariantCultureForDateTime()
    {
        var previousCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("de-DE");

            using var db = new TemporarySqliteDatabase();
            using var root = CreateConfiguration(db.Path);
            var configurationOperator = root.GetConfigurationOperator();
            var cancel = TestContext.Current.CancellationToken;

            var dt = new DateTime(2024, 1, 15, 10, 30, 0, DateTimeKind.Utc);
            await configurationOperator.UpdateAsync("Culture:DateTime", dt, cancel);

            await configurationOperator.ReloadAsync(cancel);

            var stored = root["Culture:DateTime"];
            Assert.Equal("2024-01-15T10:30:00.0000000Z", stored);
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
        }
    }

    [Fact]
    public async Task UpdateAsyncWithNullObjectPreservesNull()
    {
        using var db = new TemporarySqliteDatabase();
        using var root = CreateConfiguration(db.Path);
        var configurationOperator = root.GetConfigurationOperator();
        var cancel = TestContext.Current.CancellationToken;

        await configurationOperator.UpdateAsync("Null:Key", "initial", cancel);
        Assert.Equal("initial", root["Null:Key"]);

        await configurationOperator.UpdateAsync("Null:Key", (object?)null, cancel);

        var stored = GetValue(db.Path, "Null:Key");
        Assert.Equal(DBNull.Value, stored);

        await configurationOperator.ReloadAsync(cancel);

        Assert.Null(root["Null:Key"]);
    }

    [Fact]
    public async Task UpdateAsyncWithCanceledTokenThrows()
    {
        using var db = new TemporarySqliteDatabase();
        using var root = CreateConfiguration(db.Path);
        var configurationOperator = root.GetConfigurationOperator();

        using var cancels = new CancellationTokenSource();
        await cancels.CancelAsync();

        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => configurationOperator.UpdateAsync("Cancel:Key", "value", cancels.Token).AsTask());
    }

    [Fact]
    public async Task UpdateAsyncWithObjectStoresReadableText()
    {
        using var db = new TemporarySqliteDatabase();
        using var root = CreateConfiguration(db.Path);
        var configurationOperator = root.GetConfigurationOperator();
        var cancel = TestContext.Current.CancellationToken;

        (object Value, string Expected)[] values =
        [
            (new DateTime(2024, 1, 15, 10, 30, 5, 123), "2024-01-15T10:30:05.1230000"),
            (new DateTimeOffset(2024, 1, 15, 10, 30, 5, 123, TimeSpan.FromHours(9)), "2024-01-15T10:30:05.1230000+09:00"),
            (new DateOnly(2024, 1, 15), "2024-01-15"),
            (new TimeOnly(10, 30, 5, 123), "10:30:05.1230000"),
            (new TimeSpan(1, 2, 3, 4, 5), "1.02:03:04.0050000"),
            (1.10m, "1.10"),
            (DayOfWeek.Friday, "Friday"),
            (new Version(1, 2, 3), "1.2.3"),
            (new Uri("http://example.com/a%20b"), "http://example.com/a%20b"),
            (new CultureInfo("ja-JP"), "ja-JP"),
            (new byte[] { 1, 2, 3 }, "AQID"),
            ("text", "text")
        ];
        foreach (var (value, expected) in values)
        {
            await configurationOperator.UpdateAsync("Text:Key", value, cancel);

            Assert.Equal(expected, root["Text:Key"]);
            Assert.Equal(expected, GetValue(db.Path, "Text:Key"));
        }
    }

    [Fact]
    public async Task UpdateAsyncWithUnsupportedTypeThrows()
    {
        using var db = new TemporarySqliteDatabase();
        using var root = CreateConfiguration(db.Path);
        var configurationOperator = root.GetConfigurationOperator();
        var cancel = TestContext.Current.CancellationToken;

        await configurationOperator.UpdateAsync("Unsupported:Key", "initial", cancel);

        object[] values = [new[] { 1, 2 }, new List<string> { "a" }, new()];
        foreach (var value in values)
        {
            _ = await Assert.ThrowsAsync<NotSupportedException>(
                () => configurationOperator.UpdateAsync("Unsupported:Key", value, cancel).AsTask());
        }

        Assert.Equal("initial", root["Unsupported:Key"]);
        Assert.Equal("initial", GetValue(db.Path, "Unsupported:Key"));
    }

    [Fact]
    public async Task BulkUpdateAsyncWithUnsupportedTypeUpdatesNothing()
    {
        using var db = new TemporarySqliteDatabase();
        using var root = CreateConfiguration(db.Path);
        var configurationOperator = root.GetConfigurationOperator();

        _ = await Assert.ThrowsAsync<NotSupportedException>(
            () => configurationOperator.BulkUpdateAsync(
                new KeyValuePair<string, object?>("Bulk:A", 1),
                new KeyValuePair<string, object?>("Bulk:B", new List<int> { 1, 2 })).AsTask());

        Assert.Null(root["Bulk:A"]);
        Assert.Null(GetValue(db.Path, "Bulk:A"));
    }

    [Fact]
    public async Task ReloadIsNotBlockedByAnotherConfigurationUpdate()
    {
        using var db = new TemporarySqliteDatabase();
        using var root = CreateConfiguration(db.Path);
        using var other = CreateConfiguration(db.Path);
        var configurationOperator = root.GetConfigurationOperator();
        var cancel = TestContext.Current.CancellationToken;

        await configurationOperator.UpdateAsync("Concurrent:Key", "before", cancel);

        string? during = null;
        await configurationOperator.BulkUpdateAsync(CreateReloadingEntries(), cancel);

        Assert.Equal("before", during);

        other.Reload();

        Assert.Equal("after", other["Concurrent:Key"]);

        IEnumerable<KeyValuePair<string, object?>> CreateReloadingEntries()
        {
            yield return new KeyValuePair<string, object?>("Concurrent:Key", "after");
            // ReSharper disable once AccessToDisposedClosure
            other.Reload();
            // ReSharper disable once AccessToDisposedClosure
            during = other["Concurrent:Key"];
        }
    }

    [Fact]
    public void NewDatabaseUsesWriteAheadLog()
    {
        using var db = new TemporarySqliteDatabase();
        using var root = CreateConfiguration(db.Path);

        Assert.Equal("wal", GetJournalMode(db.Path));
    }

    [Fact]
    public void ExistingDatabaseKeepsJournalMode()
    {
        using var db = new TemporarySqliteDatabase();
        using (var con = OpenConnection(db.Path))
        using (var command = con.CreateCommand())
        {
            command.CommandText = "CREATE TABLE app(id INTEGER)";
            _ = command.ExecuteNonQuery();
        }

        using var root = CreateConfiguration(db.Path);

        Assert.Equal("delete", GetJournalMode(db.Path));
    }

    [Fact]
    public void ReadOnlyDatabaseCanBeLoaded()
    {
        using var db = new TemporarySqliteDatabase();
        using (var con = OpenConnection(db.Path))
        using (var command = con.CreateCommand())
        {
            command.CommandText = "CREATE TABLE setting(Key TEXT NOT NULL COLLATE NOCASE PRIMARY KEY, Value TEXT)";
            _ = command.ExecuteNonQuery();
            InsertRow(con, "ReadOnly:Key", "1");
        }
        SqliteConnection.ClearAllPools();

        File.SetAttributes(db.Path, FileAttributes.ReadOnly);
        try
        {
            using var root = CreateConfiguration(db.Path);

            Assert.Equal("1", root["ReadOnly:Key"]);
        }
        finally
        {
            File.SetAttributes(db.Path, FileAttributes.Normal);
        }
    }

    [Fact]
    public void GetConfigurationOperatorWithoutRegistrationThrows()
    {
        var root = new ConfigurationBuilder().Build();

        var exception = Assert.Throws<InvalidOperationException>(root.GetConfigurationOperator);

        Assert.Equal("SQLite configuration is not registered.", exception.Message);
    }

    //--------------------------------------------------------------------------------
    // Helper
    //--------------------------------------------------------------------------------

    private static ConfigurationRoot CreateConfiguration(string path, Action<SqliteConfigurationOptions>? configure = null) =>
        (ConfigurationRoot)new ConfigurationBuilder()
            .AddSqliteConfiguration(options =>
            {
                options.Path = path;
                options.Table = "setting";
                configure?.Invoke(options);
            })
            .Build();

    private static IEnumerable<KeyValuePair<string, object?>> CreateEntries()
    {
        yield return new KeyValuePair<string, object?>("Lazy:A", 1);
        yield return new KeyValuePair<string, object?>("Lazy:B", 2);
    }

    private static IEnumerable<string> CreateKeys()
    {
        yield return "Lazy:A";
        yield return "Lazy:B";
    }

    private static object? GetValue(string path, string key)
    {
        using var con = OpenConnection(path);
        using var command = con.CreateCommand();
        command.CommandText = "SELECT Value FROM setting WHERE Key = @Key";
        AddParameter(command, "Key", key);

        return command.ExecuteScalar();
    }

    private static object? GetJournalMode(string path)
    {
        using var con = OpenConnection(path);
        using var command = con.CreateCommand();
        command.CommandText = "PRAGMA journal_mode";

        return command.ExecuteScalar();
    }

    private static void InsertRow(SqliteConnection con, string key, string? value)
    {
        using var command = con.CreateCommand();
        command.CommandText = "INSERT INTO setting(Key, Value) VALUES (@Key, @Value)";
        AddParameter(command, "Key", key);
        AddParameter(command, "Value", value);
        _ = command.ExecuteNonQuery();
    }

    private static SqliteConnection OpenConnection(string path)
    {
        var builder = new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Pooling = true
        };

        var con = new SqliteConnection(builder.ConnectionString);
        con.Open();
        return con;
    }

    private static void AddParameter(SqliteCommand command, string name, object? value)
    {
        var parameter = command.CreateParameter();
        parameter.ParameterName = name;
        parameter.Value = value ?? DBNull.Value;
        _ = command.Parameters.Add(parameter);
    }

    private sealed class TemporarySqliteDatabase : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"{Guid.NewGuid():N}.db");

        public void Dispose()
        {
            SqliteConnection.ClearAllPools();

            if (File.Exists(Path))
            {
                File.Delete(Path);
            }
        }
    }
}
