using System.Data;
using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.Logging;
using Npgsql;
using PayGuard.Admin.Infrastructure;
using PayGuard.Dispute.Infrastructure;
using PayGuard.Escrow.Infrastructure;
using PayGuard.Identity.Infrastructure;
using PayGuard.KYC.Infrastructure;
using PayGuard.Notifications.Infrastructure;
using PayGuard.Payments.Infrastructure;

namespace PayGuard.Web.Infrastructure;

/// <summary>
/// Reconciles the EF Core migration history against schema objects that the legacy
/// bootstrap/seed scripts already created, then auto-applies any genuinely pending
/// migrations at startup. This prevents schema drift (e.g. a migration that was never
/// applied to a long-lived database) from recurring on container rebuilds.
/// </summary>
public static class DatabaseMigrationService
{
    /// <summary>Arbitrary Postgres advisory-lock key serializing concurrent startups.</summary>
    private const int AdvisoryLockKey = 72420910;

    /// <summary>Npgsql default schema when a migration operation does not declare one.</summary>
    private const string DefaultSchema = "public";

    private const string SchemaExistsSql = "SELECT COUNT(*) FROM information_schema.schemata WHERE schema_name = @a";
    private const string TableExistsSql = "SELECT COUNT(*) FROM information_schema.tables WHERE table_schema = @a AND table_name = @b";
    private const string ColumnExistsSql = "SELECT COUNT(*) FROM information_schema.columns WHERE table_schema = @a AND table_name = @b AND column_name = @c";
    private const string SequenceExistsSql = "SELECT COUNT(*) FROM information_schema.sequences WHERE sequence_schema = @a AND sequence_name = @b";
    private const string ConstraintExistsSql = "SELECT COUNT(*) FROM information_schema.table_constraints WHERE constraint_schema = @a AND table_name = @b AND constraint_name = @c";
    // P5 hardening: primary keys created out-of-band (bootstrap scripts) carry Postgres's
    // default name (<table>_pkey) instead of EF's canonical PK_<table>. Requiring the
    // canonical name made the existence check permanently false, wedging the migration
    // as pending and retrying it on every boot (the dispute_rulings race of 09-04→09-13).
    private const string PrimaryKeyExistsSql =
        "SELECT COUNT(*) FROM information_schema.table_constraints " +
        "WHERE constraint_schema = @a AND table_name = @b AND constraint_type = 'PRIMARY KEY' " +
        "AND (constraint_name = @c OR constraint_name = @b || '_pkey')";

    private static readonly Type[] ContextTypes =
    [
        typeof(AdminDbContext),
        typeof(IdentityDbContext),
        typeof(EscrowDbContext),
        typeof(DisputeDbContext),
        typeof(KYCDbContext),
        typeof(NotificationDbContext),
        typeof(PaymentDbContext),
    ];

    /// <summary>
    /// Runs reconciliation + migration for every module DbContext. Failures are logged and
    /// swallowed so a broken migration can never brick application startup.
    /// </summary>
    public static async Task ReconcileAndMigrateAsync(IServiceProvider services, ILogger logger)
    {
        using var rootScope = services.CreateScope();
        try
        {
            var probe = (DbContext)rootScope.ServiceProvider.GetRequiredService(ContextTypes[0]);
            var connection = probe.Database.GetDbConnection();
            var openedHere = connection.State != ConnectionState.Open;
            if (openedHere)
                await connection.OpenAsync();

            try
            {
                await AcquireAdvisoryLockAsync(connection);
                try
                {
                    foreach (var contextType in ContextTypes)
                    {
                        using var contextScope = services.CreateScope();
                        var context = (DbContext)contextScope.ServiceProvider.GetRequiredService(contextType);
                        try
                        {
                            await ReconcileContextAsync(context, logger);
                        }
                        catch (Exception ex)
                        {
                            logger.LogWarning(ex,
                                "[migrations] {Context}: reconciliation failed and was skipped (startup continues)",
                                contextType.Name);
                        }
                    }
                }
                finally
                {
                    await ReleaseAdvisoryLockAsync(connection);
                }
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "[migrations] Could not acquire advisory lock; startup migrations skipped");
            }
            finally
            {
                if (openedHere)
                    await connection.CloseAsync();
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "[migrations] Database unreachable at startup; migration reconciliation skipped");
        }
    }

    private static async Task ReconcileContextAsync(DbContext context, ILogger logger)
    {
        var applied = (await context.Database.GetAppliedMigrationsAsync()).ToHashSet(StringComparer.Ordinal);
        var pending = context.Database.GetMigrations().Where(m => !applied.Contains(m)).ToList();
        if (pending.Count == 0)
            return;

        logger.LogInformation("[migrations] {Context}: {Count} pending migration(s)",
            context.GetType().Name, pending.Count);

        var migrationsAssembly = context.Database.GetService<IMigrationsAssembly>();
        var providerName = context.Database.ProviderName
            ?? throw new InvalidOperationException("No active database provider for migrations.");
        var connection = context.Database.GetDbConnection();
        var openedHere = connection.State != ConnectionState.Open;
        if (openedHere)
            await connection.OpenAsync();

        try
        {
            var baselined = 0;
            foreach (var migrationId in pending)
            {
                if (!migrationsAssembly.Migrations.TryGetValue(migrationId, out var migrationType))
                    continue;

                var migration = migrationsAssembly.CreateMigration(migrationType, providerName);
                if (await IsSchemaAlreadyPresentAsync(migration.UpOperations, connection))
                {
                    await RecordAppliedAsync(connection, migrationId);
                    baselined++;
                    logger.LogInformation("[migrations] {Context}: baselined {Migration} (schema already present)",
                        context.GetType().Name, migrationId);
                }
            }

            // Apply the remaining pending migrations with a bare MigrateAsync() (no target).
            // Passing a target migration would make EF *revert* any applied/baselined migration
            // that is newer than the target (running its Down() and dropping schema), so a target
            // is deliberately never used. EF applies each migration in its own transaction, so
            // only the first failing migration is rolled back and everything before it stays
            // applied and recorded.
            while (true)
            {
                var pendingNow = (await context.Database.GetPendingMigrationsAsync()).ToList();
                if (pendingNow.Count == 0)
                    break;

                try
                {
                    logger.LogInformation("[migrations] {Context}: applying {Count} pending migration(s): {Ids}",
                        context.GetType().Name, pendingNow.Count, string.Join(", ", pendingNow));
                    await context.Database.MigrateAsync();
                    break;
                }
                catch (Exception ex) when (IsAlreadyExistsError(ex))
                {
                    // EF records each successful migration before attempting the next, so the
                    // first still-pending migration is the one that just failed.
                    var stillPending = (await context.Database.GetPendingMigrationsAsync()).ToList();
                    if (stillPending.Count == 0)
                        break;

                    var failedId = stillPending[0];
                    var failedOperations = GetUpOperations(failedId, migrationsAssembly, providerName);
                    if (failedOperations is not null && await IsSchemaAlreadyPresentAsync(failedOperations, connection))
                    {
                        // The bootstrap/seed scripts already own this schema object; record the
                        // migration as applied so it never retries on future startups.
                        await RecordAppliedAsync(connection, failedId);
                        logger.LogWarning(ex,
                            "[migrations] {Context}: {Migration} failed with 'already exists' and was recorded as applied (schema owned by bootstrap)",
                            context.GetType().Name, failedId);
                        continue;
                    }

                    logger.LogError(ex,
                        "[migrations] {Context}: {Migration} failed with 'already exists' but its schema is NOT fully present; left pending",
                        context.GetType().Name, failedId);
                    break;
                }
                catch (Exception ex)
                {
                    logger.LogError(ex,
                        "[migrations] {Context}: pending migrations failed to apply and were left pending",
                        context.GetType().Name);
                    break;
                }
            }

            var leftPending = (await context.Database.GetPendingMigrationsAsync()).ToList();
            if (leftPending.Count == 0)
            {
                logger.LogInformation("[migrations] {Context}: reconciliation complete", context.GetType().Name);
            }
            else
            {
                logger.LogWarning("[migrations] {Context}: {Count} migration(s) still pending: {Ids}",
                    context.GetType().Name, leftPending.Count, string.Join(", ", leftPending));
            }
        }
        finally
        {
            if (openedHere)
                await connection.CloseAsync();
        }
    }

    /// <summary>
    /// Returns true when every additive operation in the migration already exists in the
    /// database, meaning the migration's changes were applied out-of-band (bootstrap/seed)
    /// and only the history row is missing.
    /// </summary>
    private static async Task<bool> IsSchemaAlreadyPresentAsync(
        IReadOnlyList<MigrationOperation> operations, DbConnection connection)
    {
        foreach (var operation in operations)
        {
            var checks = ToExistenceChecks(operation);
            if (checks is null)
                return false; // drop/rename/sql/data operations cannot be verified → require explicit application

            foreach (var (sql, a, b, c) in checks)
            {
                if (!await RowExistsAsync(connection, sql, a, b, c))
                    return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Maps an additive operation to existence checks, or null when the operation cannot be
    /// verified (and the migration must therefore be applied rather than baselined).
    /// </summary>
    private static List<(string Sql, object? A, object? B, object? C)>? ToExistenceChecks(MigrationOperation operation) => operation switch
    {
        EnsureSchemaOperation s => [(SchemaExistsSql, s.Name, null, null)],
        CreateTableOperation t => CreateTableChecks(t),
        AddColumnOperation c => [(ColumnExistsSql, c.Schema ?? DefaultSchema, c.Table, c.Name)],
        // Index names are an implementation detail the bootstrap does not replicate;
        // if the table exists, the index situation matches whatever the app already runs on.
        CreateIndexOperation i => [(TableExistsSql, i.Schema ?? DefaultSchema, i.Table, null)],
        CreateSequenceOperation sq => [(SequenceExistsSql, sq.Schema ?? DefaultSchema, sq.Name, null)],
        AddPrimaryKeyOperation pk => [(PrimaryKeyExistsSql, pk.Schema ?? DefaultSchema, pk.Table, pk.Name)],
        AddForeignKeyOperation fk => ConstraintChecks(fk.Schema, fk.Table, fk.Name),
        AddUniqueConstraintOperation uc => ConstraintChecks(uc.Schema, uc.Table, uc.Name),
        AddCheckConstraintOperation cc => ConstraintChecks(cc.Schema, cc.Table, cc.Name),
        AlterColumnOperation ac => [(ColumnExistsSql, ac.Schema ?? DefaultSchema, ac.Table, ac.Name)],
        AlterTableOperation at => [(TableExistsSql, at.Schema ?? DefaultSchema, at.Name, null)],
        AlterSequenceOperation asq => [(SequenceExistsSql, asq.Schema ?? DefaultSchema, asq.Name, null)],
        _ => null, // Drop*/Rename*/Sql*/InsertData/UpdateData/DeleteData/AlterDatabase — cannot be verified
    };

    private static List<(string Sql, object? A, object? B, object? C)> CreateTableChecks(CreateTableOperation table)
    {
        var schema = table.Schema ?? DefaultSchema;
        var checks = new List<(string Sql, object? A, object? B, object? C)>
        {
            (TableExistsSql, schema, table.Name, null),
        };
        foreach (var column in table.Columns)
            checks.Add((ColumnExistsSql, schema, table.Name, column.Name));
        if (table.PrimaryKey is not null)
            checks.Add((PrimaryKeyExistsSql, schema, table.Name, table.PrimaryKey.Name));
        return checks;
    }

    private static List<(string Sql, object? A, object? B, object? C)> ConstraintChecks(string? schema, string table, string? name)
        => [(ConstraintExistsSql, schema ?? DefaultSchema, table, name)];

    private static async Task<bool> RowExistsAsync(DbConnection connection, string sql, object? a, object? b, object? c)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        AddParameter(command, "a", a);
        AddParameter(command, "b", b);
        AddParameter(command, "c", c);
        var result = await command.ExecuteScalarAsync();
        return Convert.ToInt64(result) > 0;
    }

    private static void AddParameter(DbCommand command, string name, object? value)
    {
        var parameter = command.CreateParameter();
        parameter.ParameterName = name;
        parameter.Value = value ?? DBNull.Value;
        command.Parameters.Add(parameter);
    }

    private static async Task RecordAppliedAsync(DbConnection connection, string migrationId)
    {
        await EnsureHistoryTableAsync(connection);

        await using var command = connection.CreateCommand();
        command.CommandText =
            "INSERT INTO {0}.\"__EFMigrationsHistory\" (\"MigrationId\", \"ProductVersion\") " +
            "VALUES (@id, @pv) ON CONFLICT (\"MigrationId\") DO NOTHING";
        command.CommandText = string.Format(command.CommandText, await ResolveHistorySchemaAsync(connection) ?? DefaultSchema);
        AddParameter(command, "id", migrationId);
        AddParameter(command, "pv", FormatProductVersion(typeof(DbContext).Assembly.GetName().Version));
        await command.ExecuteNonQueryAsync();
    }

    private static async Task EnsureHistoryTableAsync(DbConnection connection)
    {
        var schema = await ResolveHistorySchemaAsync(connection) ?? DefaultSchema;
        await using var command = connection.CreateCommand();
        command.CommandText =
            $"CREATE TABLE IF NOT EXISTS {schema}.\"__EFMigrationsHistory\" (" +
            "\"MigrationId\" character varying(150) NOT NULL, " +
            "\"ProductVersion\" character varying(32) NOT NULL, " +
            "CONSTRAINT \"PK___EFMigrationsHistory\" PRIMARY KEY (\"MigrationId\"))";
        await command.ExecuteNonQueryAsync();
    }

    private static async Task<string?> ResolveHistorySchemaAsync(DbConnection connection)
    {
        await using var command = connection.CreateCommand();
        command.CommandText =
            "SELECT table_schema FROM information_schema.tables " +
            "WHERE table_name = '__EFMigrationsHistory' ORDER BY table_schema LIMIT 1";
        return await command.ExecuteScalarAsync() as string;
    }

    private static async Task AcquireAdvisoryLockAsync(DbConnection connection)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = $"SELECT pg_advisory_lock({AdvisoryLockKey})";
        await command.ExecuteNonQueryAsync();
    }

    private static async Task ReleaseAdvisoryLockAsync(DbConnection connection)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = $"SELECT pg_advisory_unlock({AdvisoryLockKey})";
        await command.ExecuteNonQueryAsync();
    }

    private static IReadOnlyList<MigrationOperation>? GetUpOperations(
        string migrationId, IMigrationsAssembly migrationsAssembly, string providerName)
    {
        if (!migrationsAssembly.Migrations.TryGetValue(migrationId, out var migrationType))
            return null;

        return migrationsAssembly.CreateMigration(migrationType, providerName).UpOperations;
    }

    private static string FormatProductVersion(Version? version)
        => version is null ? "10.0.9" : $"{version.Major}.{version.Minor}.{version.Build}";

    /// <summary>PostgreSQL SQLSTATEs for "the object already exists" style failures.</summary>
    private static readonly HashSet<string> AlreadyExistsStates = new(StringComparer.Ordinal)
    {
        "42P07", // duplicate_table
        "42701", // duplicate_column
        "42P06", // duplicate_schema
        "42710", // duplicate_object
        "42723", // duplicate_function
        "42P16", // multiple primary keys
    };

    private static bool IsAlreadyExistsError(Exception exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            if (current is PostgresException postgres && AlreadyExistsStates.Contains(postgres.SqlState))
                return true;
        }

        return false;
    }
}
