using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace PayGuard.Admin.Migrations
{
    /// <inheritdoc />
    public partial class AddP2AdminSchema : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Idempotent ops: the admin schema may already contain these objects via the
            // AdminApi raw-SQL bootstrap, so every statement here is IF NOT EXISTS guarded.

            // Audit log hash-chaining columns (tamper detection)
            migrationBuilder.Sql(@"ALTER TABLE admin.audit_logs ADD COLUMN IF NOT EXISTS ""ActorType"" character varying(10) NOT NULL DEFAULT 'Admin'");
            migrationBuilder.Sql(@"ALTER TABLE admin.audit_logs ADD COLUMN IF NOT EXISTS ""PreviousHash"" text");
            migrationBuilder.Sql(@"ALTER TABLE admin.audit_logs ADD COLUMN IF NOT EXISTS ""RecordHash"" text NOT NULL DEFAULT ''");
            migrationBuilder.Sql(@"CREATE INDEX IF NOT EXISTS IX_audit_logs_ActorType ON admin.audit_logs (""ActorType"")");

            // Break-glass access
            migrationBuilder.Sql(@"CREATE TABLE IF NOT EXISTS admin.break_glass_access (
                ""Id"" uuid NOT NULL, ""RequestedBy"" uuid NOT NULL,
                ""Aspect"" integer NOT NULL, ""Reason"" character varying(1000) NOT NULL,
                ""Status"" integer NOT NULL, ""ExpiresAt"" timestamp with time zone NOT NULL,
                ""RevokedBy"" uuid, ""RevocationReason"" character varying(500),
                ""ResolvedAt"" timestamp with time zone, ""IsDrill"" boolean NOT NULL,
                ""CreatedAt"" timestamp with time zone NOT NULL, ""UpdatedAt"" timestamp with time zone NOT NULL,
                PRIMARY KEY (""Id""))");
            migrationBuilder.Sql(@"CREATE INDEX IF NOT EXISTS IX_break_glass_access_Status ON admin.break_glass_access (""Status"")");
            migrationBuilder.Sql(@"CREATE INDEX IF NOT EXISTS IX_break_glass_access_ExpiresAt ON admin.break_glass_access (""ExpiresAt"")");
            migrationBuilder.Sql(@"CREATE INDEX IF NOT EXISTS IX_break_glass_access_RequestedBy ON admin.break_glass_access (""RequestedBy"")");

            // Error events
            migrationBuilder.Sql(@"CREATE TABLE IF NOT EXISTS admin.error_events (
                ""Id"" uuid NOT NULL, ""Source"" integer NOT NULL,
                ""Category"" integer NOT NULL, ""Severity"" integer NOT NULL,
                ""Message"" character varying(2000) NOT NULL, ""ExceptionType"" character varying(200),
                ""StackTrace"" text, ""CorrelationId"" character varying(64),
                ""UserId"" uuid, ""HttpStatusCode"" integer, ""Metadata"" character varying(4000),
                ""IsResolved"" boolean NOT NULL, ""ResolvedBy"" uuid, ""ResolvedAt"" timestamp with time zone,
                ""CreatedAt"" timestamp with time zone NOT NULL, ""UpdatedAt"" timestamp with time zone NOT NULL,
                PRIMARY KEY (""Id""))");
            migrationBuilder.Sql(@"CREATE INDEX IF NOT EXISTS IX_error_events_Severity ON admin.error_events (""Severity"")");
            migrationBuilder.Sql(@"CREATE INDEX IF NOT EXISTS IX_error_events_Source ON admin.error_events (""Source"")");
            migrationBuilder.Sql(@"CREATE INDEX IF NOT EXISTS IX_error_events_Category ON admin.error_events (""Category"")");
            migrationBuilder.Sql(@"CREATE INDEX IF NOT EXISTS IX_error_events_CreatedAt ON admin.error_events (""CreatedAt"")");
            migrationBuilder.Sql(@"CREATE INDEX IF NOT EXISTS IX_error_events_IsResolved ON admin.error_events (""IsResolved"")");
            migrationBuilder.Sql(@"CREATE INDEX IF NOT EXISTS IX_error_events_CorrelationId ON admin.error_events (""CorrelationId"")");

            // Immutable audit outbox (mirrors AddImmutableAuditOutbox)
            migrationBuilder.Sql(@"CREATE TABLE IF NOT EXISTS admin.immutable_audit_outbox (
                ""Id"" uuid NOT NULL, ""AuditLogId"" uuid NOT NULL, ""ActorId"" uuid NOT NULL,
                ""Action"" character varying(100) NOT NULL, ""EntityType"" character varying(50) NOT NULL,
                ""EntityId"" character varying(100) NOT NULL, ""Details"" character varying(2000),
                ""AttemptCount"" integer NOT NULL, ""NextAttemptAtUtc"" timestamp with time zone NOT NULL,
                ""ClaimedAtUtc"" timestamp with time zone, ""DeliveredAtUtc"" timestamp with time zone,
                ""LastError"" character varying(2000), ""CreatedAt"" timestamp with time zone NOT NULL,
                ""UpdatedAt"" timestamp with time zone NOT NULL,
                PRIMARY KEY (""Id""))");
            migrationBuilder.Sql(@"CREATE UNIQUE INDEX IF NOT EXISTS IX_immutable_audit_outbox_AuditLogId ON admin.immutable_audit_outbox (""AuditLogId"")");
            migrationBuilder.Sql(@"CREATE INDEX IF NOT EXISTS IX_immutable_audit_outbox_DeliveredAtUtc_NextAttemptAtUtc ON admin.immutable_audit_outbox (""DeliveredAtUtc"", ""NextAttemptAtUtc"")");

            // Immutable audit worker heartbeat (mirrors AddImmutableAuditWorkerHeartbeat)
            migrationBuilder.Sql(@"CREATE TABLE IF NOT EXISTS admin.immutable_audit_worker_heartbeat (
                ""Id"" integer NOT NULL, ""LastSeenAtUtc"" timestamp with time zone NOT NULL,
                ""ProcessedCount"" bigint NOT NULL, ""DeliveredCount"" bigint NOT NULL,
                ""FailedCount"" bigint NOT NULL, ""LastError"" character varying(2000),
                PRIMARY KEY (""Id""))");
            // Model expects the int PK to be identity-by-default; the legacy table was created without it.
            migrationBuilder.Sql(@"DO $$
                BEGIN
                    IF NOT EXISTS (SELECT 1 FROM information_schema.columns
                                   WHERE table_schema = 'admin' AND table_name = 'immutable_audit_worker_heartbeat'
                                     AND column_name = 'Id' AND is_identity = 'YES') THEN
                        ALTER TABLE admin.immutable_audit_worker_heartbeat ALTER COLUMN ""Id"" ADD GENERATED BY DEFAULT AS IDENTITY;
                    END IF;
                END $$;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "RecordHash",
                schema: "admin",
                table: "audit_logs");

            migrationBuilder.DropColumn(
                name: "PreviousHash",
                schema: "admin",
                table: "audit_logs");

            migrationBuilder.DropIndex(
                name: "IX_audit_logs_ActorType",
                schema: "admin",
                table: "audit_logs");

            migrationBuilder.DropColumn(
                name: "ActorType",
                schema: "admin",
                table: "audit_logs");

            migrationBuilder.Sql(@"ALTER TABLE admin.immutable_audit_worker_heartbeat ALTER COLUMN ""Id"" DROP IDENTITY IF EXISTS");
        }
    }
}