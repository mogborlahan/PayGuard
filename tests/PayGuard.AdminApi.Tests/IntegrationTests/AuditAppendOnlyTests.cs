using System.Reflection;
using PayGuard.Admin.Domain;

namespace PayGuard.AdminApi.Tests.IntegrationTests;

/// <summary>
/// Regression tests for the append-only audit trail enforcement (§1 P1 of the
/// Audit Trail Architecture). The InMemory test DB cannot enforce Postgres triggers,
/// so these tests guard the two enforceable layers:
///   1. The DB migration SQL still contains the row-level trigger + REVOKE statements.
///   2. The application layer exposes no UPDATE/DELETE mutation path for AuditLog.
/// </summary>
public class AuditAppendOnlyTests
{
    // ── DB-layer enforcement (migration SQL) ────────────────────────────

    [Fact]
    public void AppendOnlyMigration_ContainsMutationTrigger()
    {
        var sql = ReadMigrationSql();

        Assert.Contains("prevent_audit_mutation", sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("BEFORE UPDATE OR DELETE", sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("RAISE EXCEPTION", sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Audit records are append-only", sql, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void AppendOnlyMigration_RevokesUpdateAndDelete()
    {
        var sql = ReadMigrationSql();

        Assert.Contains("REVOKE UPDATE, DELETE ON admin.audit_logs", sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("payguard_audit_writer", sql, StringComparison.OrdinalIgnoreCase);
        // The trigger must be applied to admin.audit_logs itself
        Assert.Contains("'admin.audit_logs'", sql, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void AppendOnlyMigration_ProtectsOtherLedgerTables()
    {
        var sql = ReadMigrationSql();

        Assert.Contains("admin.system_configuration_history", sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("identity.session_event_logs", sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("identity.refresh_token_usage_log", sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("scoring.trust_score_event_ledger", sql, StringComparison.OrdinalIgnoreCase);
    }

    private static string ReadMigrationSql()
    {
        // Walk up from the test output directory until we find the migration at
        // <repo root>/scripts/migrations/001-append-only-audit.sql. Robust against
        // differing bin/Debug/netX.Y output nesting depths.
        var relative = Path.Combine("scripts", "migrations", "001-append-only-audit.sql");
        var dir = new DirectoryInfo(AppContext.BaseDirectory);

        for (var i = 0; i < 10 && dir is not null; i++, dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, relative);
            if (File.Exists(candidate))
                return File.ReadAllText(candidate);
        }

        throw new FileNotFoundException("001-append-only-audit.sql not found — the append-only enforcement migration is missing.");
    }

    // ── Application-layer enforcement (no mutation paths) ───────────────

    [Fact]
    public void AuditLog_HasNoPublicMutators_AfterCreation()
    {
        // Entity enforces immutability via private/protected setters — no PUBLIC setters
        // may exist (protected setters on BaseEntity are the only non-readonly members).
        var publicWriteableProps = typeof(AuditLog)
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.SetMethod is not null && p.SetMethod.IsPublic)
            .Select(p => p.Name)
            .ToList();

        Assert.Empty(publicWriteableProps);
    }

    [Fact]
    public void AdminRepository_HasNoUpdateOrDeleteMethodForAuditLog()
    {
        var repoMethods = typeof(PayGuard.Admin.Infrastructure.AdminRepository)
            .GetMethods(BindingFlags.Public | BindingFlags.Instance)
            .Select(m => m.Name)
            .ToList();

        Assert.DoesNotContain(repoMethods, n => n.StartsWith("UpdateAuditLog", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(repoMethods, n => n.StartsWith("DeleteAuditLog", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(repoMethods, n => n.StartsWith("RemoveAuditLog", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void AuditLog_ComputeHash_IsDeterministic()
    {
        var adminId = Guid.NewGuid();
        var hash1 = AuditLog.ComputeHash(adminId, "Action", "Entity", "123", "details", "Admin", null);
        var hash2 = AuditLog.ComputeHash(adminId, "Action", "Entity", "123", "details", "Admin", null);

        Assert.Equal(hash1, hash2);
        Assert.Equal(64, hash1.Length); // SHA-256 hex
    }

    [Fact]
    public void AuditLog_ComputeHash_ChangesWhenContentChanges()
    {
        var adminId = Guid.NewGuid();
        var baseHash = AuditLog.ComputeHash(adminId, "Action", "Entity", "123", "details", "Admin", null);
        var tamperedHash = AuditLog.ComputeHash(adminId, "Action", "Entity", "123", "TAMPERED", "Admin", null);

        Assert.NotEqual(baseHash, tamperedHash);
    }
}
