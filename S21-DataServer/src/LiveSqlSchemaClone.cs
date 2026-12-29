using System.Data;
using System.Data.Common;
using System.Data.Odbc;
using System.Globalization;
using System.Text.RegularExpressions;

namespace MuServer.DataServer;

/// <summary>
/// Copies supported SQL Server schema metadata for selected tables into a fresh
/// MuDsRepair_{GUID} database. It never copies rows; source-database access uses
/// only system-catalog SELECTs over the already verified target connection.
/// </summary>
internal static class LiveSqlSchemaClone
{
    private static readonly HashSet<string> AllowedTables = new(StringComparer.OrdinalIgnoreCase)
    {
        "CashShopData", "MuRummyCard", "warehouse", "QuestKillCount", "GameServerInfo",
        "BanChatInfo", "BanPostInfo", "SNSData", "HelperData", "ArtifactSystem",
        "EnhanceSkillTree", "MasterSkillTree", "FavoriteWarpList",
        "MonsterSoulConverterItem", "MonsterSoulConverterWeeklyPurchases",
        // 2026-10-31（D3 公会投影腿）：公会内存表的装载与等级投影要跑真 SQL，需要 Guild/GuildMember
        // 的真 schema（G_Name varchar(8)、G_Mark varbinary(32)、G_Level tinyint）与 Character（cLevel int）。
        // 三张表在源库均无外键（本轮实测 fk_count=0），落在本工具「FK 明确拒绝」的守卫之外。
        "Guild", "GuildMember", "Character"
    };

    private static readonly HashSet<string> TypesWithLength = new(StringComparer.OrdinalIgnoreCase)
    {
        "char", "varchar", "binary", "varbinary", "nchar", "nvarchar"
    };

    private static readonly HashSet<string> TypesWithScale = new(StringComparer.OrdinalIgnoreCase)
    {
        "time", "datetime2", "datetimeoffset"
    };

    /// <summary>
    /// Clone dbo.{table}'s columns, defaults, checks, PK/unique constraints and
    /// rowstore indexes into target. Refuses unsupported source features before
    /// running any target DDL. Target must be a fresh random MuDsRepair_{GUID} DB.
    /// </summary>
    /// <summary>
    /// DS27-04: apply the only table that exists in the original S21 distribution but is
    /// missing from the local MuOnline database. The DDL is copied verbatim from the
    /// original MuOnline Create Script.sql; keep it in sync with
    /// sql/2026-10-27_deathexprecovery.sql. Target must be a fresh MuDsRepair_{GUID} DB.
    /// </summary>
    public static async Task ApplyDeathExpRecoveryAsync(OdbcConnection target, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (target.State != ConnectionState.Open)
            await target.OpenAsync(ct).ConfigureAwait(false);
        string targetDatabase = await ReadDatabaseNameAsync(target, ct).ConfigureAwait(false);
        if (!Regex.IsMatch(targetDatabase, @"^MuDsRepair_[0-9a-fA-F]{32}$", RegexOptions.CultureInvariant))
            throw new InvalidOperationException($"Target database identity '{targetDatabase}' is not a random MuDsRepair_GUID database; refusing DDL.");

        using var stream = typeof(LiveSqlSchemaClone).Assembly.GetManifestResourceStream("MuServer.DataServer.sql.deathexprecovery.sql")
            ?? throw new InvalidOperationException("Embedded migration sql/2026-10-27_deathexprecovery.sql is missing.");
        using var reader = new StreamReader(stream);
        string ddl = await reader.ReadToEndAsync(ct).ConfigureAwait(false);

        using var command = target.CreateCommand();
        command.CommandTimeout = 30;
        command.CommandText = ddl;
        await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);

        using var verify = target.CreateCommand();
        verify.CommandTimeout = 15;
        verify.CommandText = "SELECT COUNT_BIG(*) FROM sys.columns c JOIN sys.tables t ON t.object_id=c.object_id JOIN sys.schemas s ON s.schema_id=t.schema_id WHERE s.name='dbo' AND t.name='DeathExpRecovery'";
        long columns = Convert.ToInt64(await verify.ExecuteScalarAsync(ct).ConfigureAwait(false), CultureInfo.InvariantCulture);
        if (columns != 6)
            throw new InvalidOperationException($"DeathExpRecovery migration produced {columns} columns (expected 6).");
    }

    public static async Task CloneAsync(OdbcConnection target, string sourceDatabase, string table, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (string.IsNullOrWhiteSpace(sourceDatabase) || sourceDatabase.Length > 128 || sourceDatabase.Contains('\0'))
            throw new ArgumentException("Source database name is invalid.", nameof(sourceDatabase));
        if (!AllowedTables.Contains(table))
            throw new ArgumentException("Only allow-listed tables are enabled for isolated cloning.", nameof(table));

        if (target.State != ConnectionState.Open)
            await target.OpenAsync(ct).ConfigureAwait(false);
        string targetDatabase = await ReadDatabaseNameAsync(target, ct).ConfigureAwait(false);
        if (!Regex.IsMatch(targetDatabase, @"^MuDsRepair_[0-9a-fA-F]{32}$", RegexOptions.CultureInvariant))
            throw new InvalidOperationException($"Target database identity '{targetDatabase}' is not a random MuDsRepair_GUID database; refusing DDL.");
        if (string.Equals(targetDatabase, sourceDatabase, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Source and target database identities are equal; refusing to clone in place.");

        await EnsureTargetTableAbsentAsync(target, table, ct).ConfigureAwait(false);
        var metadata = await ReadTableMetadataAsync(target, sourceDatabase, table, ct).ConfigureAwait(false);
        string ddl = BuildDdl(metadata);

        // The complete DDL batch is transactional: no partially cloned table is
        // left behind if a source feature cannot be represented by SQL Server.
        using var tx = target.BeginTransaction(IsolationLevel.Serializable);
        try
        {
            using var command = target.CreateCommand();
            command.Transaction = tx;
            command.CommandTimeout = 60;
            command.CommandText = ddl;
            await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            await VerifyCatalogCountsAsync(target, sourceDatabase, targetDatabase, table, tx, ct).ConfigureAwait(false);
            await tx.CommitAsync(ct).ConfigureAwait(false);
        }
        catch
        {
            try { await tx.RollbackAsync(CancellationToken.None).ConfigureAwait(false); }
            catch { /* Preserve the original DDL diagnostic. */ }
            throw;
        }
    }

    private static async Task<string> ReadDatabaseNameAsync(OdbcConnection connection, CancellationToken ct)
    {
        using var command = connection.CreateCommand();
        command.CommandTimeout = 15;
        command.CommandText = "SELECT DB_NAME()";
        return Convert.ToString(await command.ExecuteScalarAsync(ct).ConfigureAwait(false), CultureInfo.InvariantCulture) ?? "";
    }

    private static async Task EnsureTargetTableAbsentAsync(OdbcConnection target, string table, CancellationToken ct)
    {
        using var command = target.CreateCommand();
        command.CommandTimeout = 15;
        command.CommandText = "SELECT COUNT_BIG(*) FROM sys.tables t JOIN sys.schemas s ON s.schema_id=t.schema_id WHERE s.name='dbo' AND t.name=?";
        command.Parameters.Add("@table", OdbcType.NVarChar, 128).Value = table;
        if (Convert.ToInt64(await command.ExecuteScalarAsync(ct).ConfigureAwait(false), CultureInfo.InvariantCulture) != 0)
            throw new InvalidOperationException($"Target dbo.{table} already exists; refusing to overwrite or merge schema.");
    }

    private static async Task VerifyCatalogCountsAsync(OdbcConnection connection, string sourceDatabase, string targetDatabase,
        string table, OdbcTransaction transaction, CancellationToken ct)
    {
        var source = await ReadCatalogCountsAsync(connection, sourceDatabase, table, transaction, ct).ConfigureAwait(false);
        var target = await ReadCatalogCountsAsync(connection, targetDatabase, table, transaction, ct).ConfigureAwait(false);
        string[] categories = { "columns", "identity", "computed", "defaults", "checks", "indexes", "keys", "uniqueIndexes", "ordinaryIndexes" };
        var differences = categories.Where(key => source.GetValueOrDefault(key) != target.GetValueOrDefault(key))
            .Select(key => $"{key}: source={source.GetValueOrDefault(key)}, target={target.GetValueOrDefault(key)}").ToArray();
        if (differences.Length != 0)
            throw new InvalidOperationException($"sys catalog count comparison failed for dbo.{table}: {string.Join("; ", differences)}");
    }

    private static async Task<Dictionary<string, long>> ReadCatalogCountsAsync(OdbcConnection connection, string database,
        string table, OdbcTransaction transaction, CancellationToken ct)
    {
        string db = QuoteIdentifier(database);
        string query = $@"
SELECT 'columns',COUNT_BIG(*) FROM {db}.sys.columns c JOIN {db}.sys.tables t ON t.object_id=c.object_id JOIN {db}.sys.schemas s ON s.schema_id=t.schema_id WHERE s.name='dbo' AND t.name=?
UNION ALL SELECT 'identity',COUNT_BIG(*) FROM {db}.sys.identity_columns c JOIN {db}.sys.tables t ON t.object_id=c.object_id JOIN {db}.sys.schemas s ON s.schema_id=t.schema_id WHERE s.name='dbo' AND t.name=?
UNION ALL SELECT 'computed',COUNT_BIG(*) FROM {db}.sys.computed_columns c JOIN {db}.sys.tables t ON t.object_id=c.object_id JOIN {db}.sys.schemas s ON s.schema_id=t.schema_id WHERE s.name='dbo' AND t.name=?
UNION ALL SELECT 'defaults',COUNT_BIG(*) FROM {db}.sys.default_constraints c JOIN {db}.sys.tables t ON t.object_id=c.parent_object_id JOIN {db}.sys.schemas s ON s.schema_id=t.schema_id WHERE s.name='dbo' AND t.name=?
UNION ALL SELECT 'checks',COUNT_BIG(*) FROM {db}.sys.check_constraints c JOIN {db}.sys.tables t ON t.object_id=c.parent_object_id JOIN {db}.sys.schemas s ON s.schema_id=t.schema_id WHERE s.name='dbo' AND t.name=?
UNION ALL SELECT 'indexes',COUNT_BIG(*) FROM {db}.sys.indexes i JOIN {db}.sys.tables t ON t.object_id=i.object_id JOIN {db}.sys.schemas s ON s.schema_id=t.schema_id WHERE s.name='dbo' AND t.name=? AND i.index_id>0
UNION ALL SELECT 'keys',COUNT_BIG(*) FROM {db}.sys.indexes i JOIN {db}.sys.tables t ON t.object_id=i.object_id JOIN {db}.sys.schemas s ON s.schema_id=t.schema_id WHERE s.name='dbo' AND t.name=? AND (i.is_primary_key=1 OR i.is_unique_constraint=1)
UNION ALL SELECT 'uniqueIndexes',COUNT_BIG(*) FROM {db}.sys.indexes i JOIN {db}.sys.tables t ON t.object_id=i.object_id JOIN {db}.sys.schemas s ON s.schema_id=t.schema_id WHERE s.name='dbo' AND t.name=? AND i.is_unique=1 AND i.is_primary_key=0 AND i.is_unique_constraint=0
UNION ALL SELECT 'ordinaryIndexes',COUNT_BIG(*) FROM {db}.sys.indexes i JOIN {db}.sys.tables t ON t.object_id=i.object_id JOIN {db}.sys.schemas s ON s.schema_id=t.schema_id WHERE s.name='dbo' AND t.name=? AND i.index_id>0 AND i.is_primary_key=0 AND i.is_unique_constraint=0";
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandTimeout = 30;
        command.CommandText = query;
        for (int i = 0; i < 9; i++) command.Parameters.Add($"@p{i + 1}", OdbcType.NVarChar, 128).Value = table;
        using var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
        var counts = new Dictionary<string, long>(StringComparer.Ordinal);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
            counts[reader.GetString(0)] = Convert.ToInt64(reader.GetValue(1), CultureInfo.InvariantCulture);
        if (counts.Count != 9) throw new InvalidOperationException($"Could not read all sys catalog counts for dbo.{table} in '{database}'.");
        return counts;
    }

    private static async Task<TableMetadata> ReadTableMetadataAsync(OdbcConnection source, string database, string table, CancellationToken ct)
    {
        string db = QuoteIdentifier(database);
        var result = new TableMetadata(database, table);

        string temporal = await OptionalCatalogColumnAsync(source, db, "tables", "temporal_type", "CAST(0 AS int)", result, ct).ConfigureAwait(false);
        string memoryOptimized = await OptionalCatalogColumnAsync(source, db, "tables", "is_memory_optimized", "CAST(0 AS bit)", result, ct).ConfigureAwait(false);
        string fileTable = await OptionalCatalogColumnAsync(source, db, "tables", "is_filetable", "CAST(0 AS bit)", result, ct).ConfigureAwait(false);
        string replicated = await OptionalCatalogColumnAsync(source, db, "tables", "is_replicated", "CAST(0 AS bit)", result, ct).ConfigureAwait(false);
        string cdc = await OptionalCatalogColumnAsync(source, db, "tables", "is_tracked_by_cdc", "CAST(0 AS bit)", result, ct).ConfigureAwait(false);

        using (var command = source.CreateCommand())
        {
            command.CommandTimeout = 30;
            command.CommandText = $"SELECT {temporal},{memoryOptimized},{fileTable},{replicated},{cdc} " +
                $"FROM {db}.sys.tables t JOIN {db}.sys.schemas s ON s.schema_id=t.schema_id WHERE s.name='dbo' AND t.name=?";
            command.Parameters.Add("@table", OdbcType.NVarChar, 128).Value = table;
            using var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
            if (!await reader.ReadAsync(ct).ConfigureAwait(false))
                throw new InvalidOperationException($"Source table dbo.{table} was not found in '{database}'.");
            if (Convert.ToInt32(reader.GetValue(0), CultureInfo.InvariantCulture) != 0
                || Convert.ToBoolean(reader.GetValue(1), CultureInfo.InvariantCulture)
                || Convert.ToBoolean(reader.GetValue(2), CultureInfo.InvariantCulture)
                || Convert.ToBoolean(reader.GetValue(3), CultureInfo.InvariantCulture)
                || Convert.ToBoolean(reader.GetValue(4), CultureInfo.InvariantCulture))
                throw new NotSupportedException($"dbo.{table} is temporal, memory-optimized, a FileTable, replicated, or CDC-tracked; the clone refuses to omit that table-level feature.");
        }

        result.Triggers = await ReadNamesAsync(source,
            $"SELECT tr.name FROM {db}.sys.triggers tr JOIN {db}.sys.tables t ON t.object_id=tr.parent_id JOIN {db}.sys.schemas s ON s.schema_id=t.schema_id WHERE s.name='dbo' AND t.name=? AND tr.is_ms_shipped=0",
            table, ct).ConfigureAwait(false);
        if (result.Triggers.Count != 0)
            throw new NotSupportedException($"dbo.{table} has triggers ({string.Join(", ", result.Triggers)}); triggers are not copied because their modules and external dependencies are outside this table clone.");

        result.ForeignKeys = await ReadNamesAsync(source,
            $"SELECT fk.name FROM {db}.sys.foreign_keys fk JOIN {db}.sys.tables t ON t.object_id=fk.parent_object_id JOIN {db}.sys.schemas s ON s.schema_id=t.schema_id WHERE s.name='dbo' AND t.name=?",
            table, ct).ConfigureAwait(false);
        if (result.ForeignKeys.Count != 0)
            throw new NotSupportedException($"dbo.{table} has foreign keys ({string.Join(", ", result.ForeignKeys)}); related tables are not copied, so FK cloning is explicitly unsupported.");

        await ReadColumnsAsync(source, db, result, ct).ConfigureAwait(false);
        await ReadIndexesAsync(source, db, result, ct).ConfigureAwait(false);
        await ReadChecksAsync(source, db, result, ct).ConfigureAwait(false);
        if (result.Columns.Count == 0)
            throw new InvalidOperationException($"Source dbo.{table} has no visible columns.");
        return result;
    }

    private static async Task<string> OptionalCatalogColumnAsync(OdbcConnection connection, string database, string view,
        string column, string fallback, TableMetadata metadata, CancellationToken ct)
    {
        using var command = connection.CreateCommand();
        command.CommandTimeout = 15;
        command.CommandText = $@"SELECT CASE WHEN EXISTS (
SELECT 1 FROM {database}.sys.all_objects o
JOIN {database}.sys.all_columns c ON c.object_id=o.object_id
JOIN {database}.sys.schemas s ON s.schema_id=o.schema_id
WHERE s.name='sys' AND o.name=? AND c.name=?) THEN 1 ELSE 0 END";
        command.Parameters.Add("@view", OdbcType.NVarChar, 128).Value = view;
        command.Parameters.Add("@column", OdbcType.NVarChar, 128).Value = column;
        bool exists = Convert.ToInt32(await command.ExecuteScalarAsync(ct).ConfigureAwait(false), CultureInfo.InvariantCulture) != 0;
        if (exists) return $"{view switch { "tables" => "t", "indexes" => "i", "partitions" => "p", _ => "c" }}.{column}";
        string note = $"[source] sys.{view}.{column} absent; SQL Server version has no represented feature for this property (using capability=false).";
        metadata.CompatibilityNotes.Add(note);
        Console.WriteLine($"SCHEMA COMPAT {note}");
        return fallback;
    }

    private static async Task<List<string>> ReadNamesAsync(OdbcConnection source, string sql, string table, CancellationToken ct)
    {
        using var command = source.CreateCommand();
        command.CommandTimeout = 30;
        command.CommandText = sql;
        command.Parameters.Add("@table", OdbcType.NVarChar, 128).Value = table;
        using var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
        var names = new List<string>();
        while (await reader.ReadAsync(ct).ConfigureAwait(false)) names.Add(reader.GetString(0));
        return names;
    }

    private static async Task ReadColumnsAsync(OdbcConnection source, string db, TableMetadata table, CancellationToken ct)
    {
        string sparse = await OptionalCatalogColumnAsync(source, db, "columns", "is_sparse", "CAST(0 AS bit)", table, ct).ConfigureAwait(false);
        string columnSet = await OptionalCatalogColumnAsync(source, db, "columns", "is_column_set", "CAST(0 AS bit)", table, ct).ConfigureAwait(false);
        string filestream = await OptionalCatalogColumnAsync(source, db, "columns", "is_filestream", "CAST(0 AS bit)", table, ct).ConfigureAwait(false);
        string generated = await OptionalCatalogColumnAsync(source, db, "columns", "generated_always_type", "CAST(0 AS int)", table, ct).ConfigureAwait(false);
        string hidden = await OptionalCatalogColumnAsync(source, db, "columns", "is_hidden", "CAST(0 AS bit)", table, ct).ConfigureAwait(false);
        string encryption = await OptionalCatalogColumnAsync(source, db, "columns", "encryption_type", "CAST(0 AS int)", table, ct).ConfigureAwait(false);
        string masked = await OptionalCatalogColumnAsync(source, db, "columns", "is_masked", "CAST(0 AS bit)", table, ct).ConfigureAwait(false);
        using var command = source.CreateCommand();
        command.CommandTimeout = 30;
        command.CommandText = $@"
SELECT c.column_id,c.name,ty.name,ty.user_type_id,ty.system_type_id,ty.is_user_defined,ty.is_assembly_type,
       c.max_length,c.precision,c.scale,c.is_nullable,c.collation_name,c.is_identity,
       CONVERT(nvarchar(128),ic.seed_value),CONVERT(nvarchar(128),ic.increment_value),
       c.is_computed,cc.definition,cc.is_persisted,{sparse},{columnSet},{filestream},
       c.is_rowguidcol,{generated},{hidden},{encryption},{masked},
       dc.name,dc.definition
FROM {db}.sys.tables t
JOIN {db}.sys.schemas s ON s.schema_id=t.schema_id
JOIN {db}.sys.columns c ON c.object_id=t.object_id
JOIN {db}.sys.types ty ON ty.user_type_id=c.user_type_id
LEFT JOIN {db}.sys.identity_columns ic ON ic.object_id=c.object_id AND ic.column_id=c.column_id
LEFT JOIN {db}.sys.computed_columns cc ON cc.object_id=c.object_id AND cc.column_id=c.column_id
LEFT JOIN {db}.sys.default_constraints dc ON dc.parent_object_id=c.object_id AND dc.parent_column_id=c.column_id
WHERE s.name='dbo' AND t.name=? ORDER BY c.column_id";
        command.Parameters.Add("@table", OdbcType.NVarChar, 128).Value = table.Table;
        using var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            string name = reader.GetString(1), type = reader.GetString(2);
            bool isComputed = B(reader, 15);
            var col = new ColumnMetadata
            {
                Id = I(reader, 0), Name = name, Type = type,
                UserTypeId = I(reader, 3), SystemTypeId = I(reader, 4),
                IsUserDefined = B(reader, 5), IsAssemblyType = B(reader, 6),
                MaxLength = I(reader, 7), Precision = I(reader, 8), Scale = I(reader, 9),
                Nullable = B(reader, 10), Collation = S(reader, 11), Identity = B(reader, 12),
                IdentitySeed = S(reader, 13), IdentityIncrement = S(reader, 14),
                Computed = isComputed, ComputedDefinition = S(reader, 16), Persisted = !reader.IsDBNull(17) && B(reader, 17),
                Sparse = B(reader, 18), ColumnSet = B(reader, 19), FileStream = B(reader, 20),
                RowGuid = B(reader, 21), GeneratedAlwaysType = I(reader, 22), Hidden = B(reader, 23),
                EncryptionType = reader.IsDBNull(24) ? 0 : I(reader, 24), Masked = B(reader, 25),
                DefaultName = S(reader, 26), DefaultDefinition = S(reader, 27)
            };
            ValidateColumn(col, table.Table);
            table.Columns.Add(col);
        }
    }

    private static void ValidateColumn(ColumnMetadata c, string table)
    {
        string where = $"dbo.{table}.{c.Name}";
        if (c.IsUserDefined || c.IsAssemblyType || c.UserTypeId != c.SystemTypeId)
            throw new NotSupportedException($"{where} uses user-defined/CLR type '{c.Type}' (including alias types); clone refuses to substitute a built-in type.");
        if (c.Sparse || c.ColumnSet || c.FileStream || c.GeneratedAlwaysType != 0 || c.Hidden || c.EncryptionType != 0 || c.Masked)
            throw new NotSupportedException($"{where} has sparse, column-set, FILESTREAM, generated, hidden, encrypted, or masked metadata not represented by this clone.");
        if (c.Computed && string.IsNullOrWhiteSpace(c.ComputedDefinition))
            throw new NotSupportedException($"{where} has an unavailable computed-column definition.");
        if (c.Identity && (string.IsNullOrWhiteSpace(c.IdentitySeed) || string.IsNullOrWhiteSpace(c.IdentityIncrement)))
            throw new NotSupportedException($"{where} identity seed/increment metadata is unavailable.");
        if (c.DefaultDefinition is not null && string.IsNullOrWhiteSpace(c.DefaultName))
            throw new NotSupportedException($"{where} has a default without a readable constraint name.");
        _ = SqlType(c);
        if (!c.Computed && c.Collation is not null) _ = SqlCollation(c.Collation);
    }

    private static async Task ReadIndexesAsync(OdbcConnection source, string db, TableMetadata table, CancellationToken ct)
    {
        string hasFilter = await OptionalCatalogColumnAsync(source, db, "indexes", "has_filter", "CAST(0 AS bit)", table, ct).ConfigureAwait(false);
        string filterDefinition = await OptionalCatalogColumnAsync(source, db, "indexes", "filter_definition", "CAST(NULL AS nvarchar(max))", table, ct).ConfigureAwait(false);
        string dataCompression = await OptionalCatalogColumnAsync(source, db, "partitions", "data_compression", "CAST(0 AS int)", table, ct).ConfigureAwait(false);
        using (var command = source.CreateCommand())
        {
            command.CommandTimeout = 30;
            command.CommandText = $@"
SELECT i.index_id,i.name,i.type_desc,i.is_unique,i.is_primary_key,i.is_unique_constraint,
       i.is_disabled,i.is_hypothetical,i.is_padded,i.fill_factor,i.ignore_dup_key,
       i.allow_row_locks,i.allow_page_locks,{hasFilter},{filterDefinition},
       ds.name,ds.type_desc,
       CASE WHEN EXISTS (SELECT 1 FROM {db}.sys.partitions p WHERE p.object_id=i.object_id AND p.index_id=i.index_id AND {dataCompression}<>0) THEN 1 ELSE 0 END
FROM {db}.sys.tables t JOIN {db}.sys.schemas s ON s.schema_id=t.schema_id
JOIN {db}.sys.indexes i ON i.object_id=t.object_id
LEFT JOIN {db}.sys.data_spaces ds ON ds.data_space_id=i.data_space_id
WHERE s.name='dbo' AND t.name=? AND i.index_id>0 ORDER BY i.index_id";
            command.Parameters.Add("@table", OdbcType.NVarChar, 128).Value = table.Table;
            using var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                var ix = new IndexMetadata
                {
                    Id = I(reader, 0), Name = S(reader, 1) ?? throw new InvalidOperationException("Index name metadata is null."),
                    Type = S(reader, 2) ?? "", Unique = B(reader, 3), Primary = B(reader, 4), UniqueConstraint = B(reader, 5),
                    Disabled = B(reader, 6), Hypothetical = B(reader, 7), Padded = B(reader, 8), FillFactor = I(reader, 9),
                    IgnoreDupKey = B(reader, 10), AllowRowLocks = B(reader, 11), AllowPageLocks = B(reader, 12),
                    HasFilter = B(reader, 13), Filter = S(reader, 14), DataSpace = S(reader, 15) ?? "",
                    DataSpaceType = S(reader, 16) ?? "", Compressed = B(reader, 17)
                };
                ValidateIndex(ix, table.Table);
                table.Indexes.Add(ix);
            }
        }

        using (var command = source.CreateCommand())
        {
            command.CommandTimeout = 30;
            command.CommandText = $@"
SELECT i.index_id,c.name,ic.key_ordinal,ic.is_included_column,ic.is_descending_key
FROM {db}.sys.tables t JOIN {db}.sys.schemas s ON s.schema_id=t.schema_id
JOIN {db}.sys.indexes i ON i.object_id=t.object_id
JOIN {db}.sys.index_columns ic ON ic.object_id=i.object_id AND ic.index_id=i.index_id
JOIN {db}.sys.columns c ON c.object_id=ic.object_id AND c.column_id=ic.column_id
WHERE s.name='dbo' AND t.name=? AND i.index_id>0 ORDER BY i.index_id,ic.key_ordinal,ic.index_column_id";
            command.Parameters.Add("@table", OdbcType.NVarChar, 128).Value = table.Table;
            using var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                int id = I(reader, 0);
                var ix = table.Indexes.SingleOrDefault(x => x.Id == id) ?? throw new InvalidOperationException($"Index column metadata refers to unknown index id {id}.");
                var column = new IndexColumn(S(reader, 1) ?? "", I(reader, 2), B(reader, 3), B(reader, 4));
                if (column.KeyOrdinal > 0) ix.Keys.Add(column);
                else if (column.Included) ix.Includes.Add(column);
                else throw new NotSupportedException($"Index '{ix.Name}' has a catalog column that is neither a key nor included column.");
            }
        }
        foreach (var ix in table.Indexes)
        {
            if (!ix.Primary && !ix.UniqueConstraint && ix.Keys.Count == 0)
                throw new NotSupportedException($"Index '{ix.Name}' has no readable key columns.");
        }
    }

    private static void ValidateIndex(IndexMetadata ix, string table)
    {
        if (ix.Hypothetical) throw new NotSupportedException($"dbo.{table} has hypothetical index '{ix.Name}'; it is not a runtime index and will not be silently copied.");
        if (ix.Disabled) throw new NotSupportedException($"dbo.{table} has disabled index '{ix.Name}'; disabled-index state is not reproduced.");
        if (ix.Type is not ("CLUSTERED" or "NONCLUSTERED"))
            throw new NotSupportedException($"dbo.{table} index '{ix.Name}' is {ix.Type}; only rowstore clustered/nonclustered indexes are supported.");
        if (ix.DataSpaceType.Equals("PARTITION_SCHEME", StringComparison.OrdinalIgnoreCase))
            throw new NotSupportedException($"dbo.{table} index '{ix.Name}' is partitioned on scheme '{ix.DataSpace}'; partition functions/schemes are not copied.");
        if (!string.IsNullOrEmpty(ix.DataSpace) && !ix.DataSpace.Equals("PRIMARY", StringComparison.OrdinalIgnoreCase))
            throw new NotSupportedException($"dbo.{table} index '{ix.Name}' is placed on filegroup '{ix.DataSpace}', which is not mapped in the scratch database.");
        if (ix.Compressed) throw new NotSupportedException($"dbo.{table} index '{ix.Name}' uses data compression; compression layout is not reproduced.");
        if (ix.HasFilter && string.IsNullOrWhiteSpace(ix.Filter))
            throw new NotSupportedException($"dbo.{table} filtered index '{ix.Name}' has no readable filter definition.");
        if ((ix.Primary || ix.UniqueConstraint) && (ix.Disabled || ix.HasFilter))
            throw new NotSupportedException($"dbo.{table} constraint index '{ix.Name}' has an unsupported disabled/filtered state.");
    }

    private static async Task ReadChecksAsync(OdbcConnection source, string db, TableMetadata table, CancellationToken ct)
    {
        using var command = source.CreateCommand();
        command.CommandTimeout = 30;
        command.CommandText = $@"
SELECT cc.name,cc.definition,cc.is_disabled,cc.is_not_trusted,cc.is_not_for_replication
FROM {db}.sys.check_constraints cc
JOIN {db}.sys.tables t ON t.object_id=cc.parent_object_id
JOIN {db}.sys.schemas s ON s.schema_id=t.schema_id
WHERE s.name='dbo' AND t.name=? ORDER BY cc.object_id,cc.parent_column_id,cc.name";
        command.Parameters.Add("@table", OdbcType.NVarChar, 128).Value = table.Table;
        using var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            string name = reader.GetString(0), definition = S(reader, 1) ?? "";
            if (string.IsNullOrWhiteSpace(definition))
                throw new NotSupportedException($"dbo.{table.Table} check constraint '{name}' has no readable definition.");
            table.Checks.Add(new CheckMetadata(name, definition, B(reader, 2), B(reader, 3), B(reader, 4)));
        }
    }

    private static string BuildDdl(TableMetadata table)
    {
        var definitions = table.Columns.Select(BuildColumn).ToList();
        foreach (var ix in table.Indexes.Where(x => x.Primary || x.UniqueConstraint))
        {
            if (ix.Keys.Count == 0) throw new NotSupportedException($"Constraint index '{ix.Name}' has no key columns.");
            string kind = ix.Primary ? "PRIMARY KEY" : "UNIQUE";
            definitions.Add($"CONSTRAINT {QuoteIdentifier(ix.Name)} {kind} {ix.Type} ({string.Join(", ", ix.Keys.OrderBy(x => x.KeyOrdinal).Select(FormatIndexKey))})");
        }
        string qualified = "[dbo]." + QuoteIdentifier(table.Table);
        var batches = new List<string> { $"CREATE TABLE {qualified} (\n  {string.Join(",\n  ", definitions)}\n)" };

        foreach (var check in table.Checks)
        {
            string trust = check.NotTrusted ? "WITH NOCHECK " : "WITH CHECK ";
            string nfr = check.NotForReplication ? " NOT FOR REPLICATION" : "";
            batches.Add($"ALTER TABLE {qualified} {trust}ADD CONSTRAINT {QuoteIdentifier(check.Name)} CHECK{nfr} ({check.Definition})");
            if (check.Disabled) batches.Add($"ALTER TABLE {qualified} NOCHECK CONSTRAINT {QuoteIdentifier(check.Name)}");
        }

        foreach (var ix in table.Indexes.Where(x => !x.Primary && !x.UniqueConstraint))
        {
            string unique = ix.Unique ? "UNIQUE " : "";
            string keys = string.Join(", ", ix.Keys.OrderBy(x => x.KeyOrdinal).Select(FormatIndexKey));
            string include = ix.Includes.Count == 0 ? "" : " INCLUDE (" + string.Join(", ", ix.Includes.Select(x => QuoteIdentifier(x.Name))) + ")";
            string filter = ix.HasFilter ? " WHERE " + ix.Filter : "";
            string options = $"PAD_INDEX={(ix.Padded ? "ON" : "OFF")}, FILLFACTOR={ix.FillFactor}, IGNORE_DUP_KEY={(ix.IgnoreDupKey ? "ON" : "OFF")}, ALLOW_ROW_LOCKS={(ix.AllowRowLocks ? "ON" : "OFF")}, ALLOW_PAGE_LOCKS={(ix.AllowPageLocks ? "ON" : "OFF")}";
            batches.Add($"CREATE {unique}{ix.Type} INDEX {QuoteIdentifier(ix.Name)} ON {qualified} ({keys}){include}{filter} WITH ({options})");
        }
        return string.Join(";\n", batches) + ";";
    }

    private static string BuildColumn(ColumnMetadata c)
    {
        string name = QuoteIdentifier(c.Name);
        if (c.Computed)
            return $"{name} AS {c.ComputedDefinition}{(c.Persisted ? " PERSISTED" : "")}";
        string definition = $"{name} {SqlType(c)}";
        if (c.Collation is not null) definition += " COLLATE " + SqlCollation(c.Collation);
        definition += c.Nullable ? " NULL" : " NOT NULL";
        if (c.Identity) definition += $" IDENTITY({c.IdentitySeed},{c.IdentityIncrement})";
        if (c.RowGuid) definition += " ROWGUIDCOL";
        if (c.DefaultDefinition is not null)
            definition += $" CONSTRAINT {QuoteIdentifier(c.DefaultName!)} DEFAULT {c.DefaultDefinition}";
        return definition;
    }

    private static string SqlType(ColumnMetadata c)
    {
        string type = c.Type.ToLowerInvariant();
        if (TypesWithLength.Contains(type))
        {
            int length = c.MaxLength;
            if (length == -1) return type + "(max)";
            if (length <= 0) throw new NotSupportedException($"Column '{c.Name}' has invalid {type} max_length={length}.");
            if (type is "nvarchar" or "nchar") length /= 2;
            return $"{type}({length.ToString(CultureInfo.InvariantCulture)})";
        }
        if (type is "decimal" or "numeric") return $"{type}({c.Precision},{c.Scale})";
        if (TypesWithScale.Contains(type)) return $"{type}({c.Scale})";
        if (type == "float") return $"float({c.Precision})";
        if (type is "xml" or "geometry" or "geography" or "hierarchyid")
            throw new NotSupportedException($"Column '{c.Name}' uses unsupported type '{c.Type}' (typed XML/CLR types require external type/schema dependencies).");
        return type;
    }

    private static string FormatIndexKey(IndexColumn c)
        => QuoteIdentifier(c.Name) + (c.Descending ? " DESC" : " ASC");

    private static string SqlCollation(string value)
    {
        if (!Regex.IsMatch(value, @"^[A-Za-z0-9_]+$", RegexOptions.CultureInvariant))
            throw new NotSupportedException($"Source collation name '{value}' contains unsupported characters.");
        return value;
    }

    private static string QuoteIdentifier(string name)
    {
        if (name.Contains('\0')) throw new InvalidOperationException("SQL identifier contains a NUL character.");
        return "[" + name.Replace("]", "]]", StringComparison.Ordinal) + "]";
    }

    private static int I(DbDataReader r, int i) => Convert.ToInt32(r.GetValue(i), CultureInfo.InvariantCulture);
    private static bool B(DbDataReader r, int i) => Convert.ToBoolean(r.GetValue(i), CultureInfo.InvariantCulture);
    private static string? S(DbDataReader r, int i) => r.IsDBNull(i) ? null : Convert.ToString(r.GetValue(i), CultureInfo.InvariantCulture);

    private sealed class TableMetadata(string database, string table)
    {
        public string Database { get; } = database;
        public string Table { get; } = table;
        public List<ColumnMetadata> Columns { get; } = new();
        public List<IndexMetadata> Indexes { get; } = new();
        public List<CheckMetadata> Checks { get; } = new();
        public List<string> Triggers { get; set; } = new();
        public List<string> ForeignKeys { get; set; } = new();
        public List<string> CompatibilityNotes { get; } = new();
    }

    private sealed class ColumnMetadata
    {
        public int Id { get; init; } public string Name { get; init; } = ""; public string Type { get; init; } = "";
        public int UserTypeId { get; init; } public int SystemTypeId { get; init; } public bool IsUserDefined { get; init; }
        public bool IsAssemblyType { get; init; } public int MaxLength { get; init; } public int Precision { get; init; }
        public int Scale { get; init; } public bool Nullable { get; init; } public string? Collation { get; init; }
        public bool Identity { get; init; } public string? IdentitySeed { get; init; } public string? IdentityIncrement { get; init; }
        public bool Computed { get; init; } public string? ComputedDefinition { get; init; } public bool Persisted { get; init; }
        public bool Sparse { get; init; } public bool ColumnSet { get; init; } public bool FileStream { get; init; }
        public bool RowGuid { get; init; } public int GeneratedAlwaysType { get; init; } public bool Hidden { get; init; }
        public int EncryptionType { get; init; } public bool Masked { get; init; } public string? DefaultName { get; init; }
        public string? DefaultDefinition { get; init; }
    }

    private sealed class IndexMetadata
    {
        public int Id { get; init; } public string Name { get; init; } = ""; public string Type { get; init; } = "";
        public bool Unique { get; init; } public bool Primary { get; init; } public bool UniqueConstraint { get; init; }
        public bool Disabled { get; init; } public bool Hypothetical { get; init; } public bool Padded { get; init; }
        public int FillFactor { get; init; } public bool IgnoreDupKey { get; init; } public bool AllowRowLocks { get; init; }
        public bool AllowPageLocks { get; init; } public bool HasFilter { get; init; } public string? Filter { get; init; }
        public string DataSpace { get; init; } = ""; public string DataSpaceType { get; init; } = ""; public bool Compressed { get; init; }
        public List<IndexColumn> Keys { get; } = new(); public List<IndexColumn> Includes { get; } = new();
    }

    private sealed record IndexColumn(string Name, int KeyOrdinal, bool Included, bool Descending);
    private sealed record CheckMetadata(string Name, string Definition, bool Disabled, bool NotTrusted, bool NotForReplication);
}
