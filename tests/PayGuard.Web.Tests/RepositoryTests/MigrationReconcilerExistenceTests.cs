using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using PayGuard.Web.Infrastructure;
using Xunit;

namespace PayGuard.Web.Tests.RepositoryTests;

/// <summary>
/// P5 regression tests (docs/operations/ERROR_EVENTS_TRIAGE.md): the migration reconciler's
/// schema-existence checks must tolerate out-of-band object naming.
///
/// The 09-04→09-13 dispute_rulings incident was caused by a bootstrap-created table
/// carrying Postgres's default PK name (<c>dispute_rulings_pkey</c>) instead of EF's
/// canonical <c>PK_dispute_rulings</c>: the strict existence check returned false,
/// the migration stayed pending, and every boot retried it (27 error events).
/// </summary>
public class MigrationReconcilerExistenceTests
{
    private static readonly MethodInfo ToExistenceChecks = typeof(DatabaseMigrationService)
        .GetMethod("ToExistenceChecks", BindingFlags.NonPublic | BindingFlags.Static)
        ?? throw new InvalidOperationException("ToExistenceChecks not found — reconciler internals changed; update these tests.");

    private static List<(string Sql, object? A, object? B, object? C)>? InvokeRaw(MigrationOperation operation)
        => ToExistenceChecks.Invoke(null, new object?[] { operation }) as List<(string Sql, object? A, object? B, object? C)>;

    private static List<(string Sql, object? A, object? B, object? C)> Invoke(MigrationOperation operation)
        => InvokeRaw(operation)
           ?? throw new InvalidOperationException("Expected verifiable operation — checks must not be null.");

    private static CreateTableOperation BuildRulingsTable(string pkName)
    {
        var table = new CreateTableOperation
        {
            Schema = "dispute",
            Name = "dispute_rulings",
        };
        table.Columns.Add(new AddColumnOperation
        {
            Schema = "dispute",
            Table = "dispute_rulings",
            Name = "Id",
            ClrType = typeof(Guid),
            ColumnType = "uuid",
            IsNullable = false,
        });
        if (pkName is not null)
        {
            table.PrimaryKey = new AddPrimaryKeyOperation
            {
                Schema = "dispute",
                Table = "dispute_rulings",
                Name = pkName,
                Columns = new[] { "Id" },
            };
        }
        return table;
    }

    [Fact]
    public void CreateTable_WithCanonicalPkName_ProducesPkExistenceCheck()
    {
        var checks = Invoke(BuildRulingsTable("PK_dispute_rulings"));

        var pkCheck = checks.Single(c => c.Sql.Contains("PRIMARY KEY"));
        Assert.Equal("dispute", pkCheck.A);
        Assert.Equal("dispute_rulings", pkCheck.B);
        Assert.Equal("PK_dispute_rulings", pkCheck.C);
    }

    [Fact]
    public void PkExistenceCheck_ToleratesPostgresDefaultName()
    {
        // The exact wedge from the P5 incident: bootstrap created the table with
        // dispute_rulings_pkey, EF migration expects PK_dispute_rulings.
        var checks = Invoke(BuildRulingsTable("PK_dispute_rulings"));

        var pkCheck = checks.Single(c => c.Sql.Contains("PRIMARY KEY"));
        // The check SQL itself must accept the <table>_pkey alternative, not just @c.
        Assert.Contains("|| '_pkey'", pkCheck.Sql);
        Assert.Contains("constraint_type = 'PRIMARY KEY'", pkCheck.Sql);
    }

    [Fact]
    public void CreateTable_AlwaysEmitsTableAndColumnChecks()
    {
        var checks = Invoke(BuildRulingsTable("PK_dispute_rulings"));

        Assert.Contains(checks, c => c.Sql.Contains("information_schema.tables"));
        Assert.Contains(checks, c => c.Sql.Contains("information_schema.columns"));
    }

    [Fact]
    public void AddPrimaryKeyOperation_UsesPkTolerantCheck()
    {
        var op = new AddPrimaryKeyOperation
        {
            Schema = "dispute",
            Table = "dispute_rulings",
            Name = "PK_dispute_rulings",
            Columns = new[] { "Id" },
        };

        var checks = Invoke(op);

        var pkCheck = checks.Single();
        Assert.Contains("|| '_pkey'", pkCheck.Sql);
        Assert.Equal("dispute", pkCheck.A);
        Assert.Equal("dispute_rulings", pkCheck.B);
        Assert.Equal("PK_dispute_rulings", pkCheck.C);
    }

    [Fact]
    public void UnverifiableOperation_ReturnsNullChecks()
    {
        // Drop operations can't be existence-verified — must stay null so the
        // migration is applied rather than baselined.
        var checks = InvokeRaw(new DropIndexOperation
        {
            Schema = "dispute",
            Table = "dispute_rulings",
            Name = "IX_dispute_rulings_DisputeId_Status",
        });

        Assert.Null(checks);
    }
}
