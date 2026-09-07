using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PayGuard.Dispute.Migrations
{
    /// <inheritdoc />
    public partial class DisputeLifecycleHardening : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "Resolution",
                schema: "dispute",
                table: "disputes",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(200)",
                oldMaxLength: 200,
                oldNullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "Appealed",
                schema: "dispute",
                table: "disputes",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<Guid>(
                name: "AssignedAdminId",
                schema: "dispute",
                table: "disputes",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "Escalated",
                schema: "dispute",
                table: "disputes",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "EvidenceDeadline",
                schema: "dispute",
                table: "disputes",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "EvidenceMerkleRoot",
                schema: "dispute",
                table: "disputes",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ResolutionBuyerBps",
                schema: "dispute",
                table: "disputes",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ResolutionSellerBps",
                schema: "dispute",
                table: "disputes",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ResolutionType",
                schema: "dispute",
                table: "disputes",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "SlaDeadline",
                schema: "dispute",
                table: "disputes",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "Flagged",
                schema: "dispute",
                table: "dispute_messages",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "FlaggedReason",
                schema: "dispute",
                table: "dispute_messages",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SenderRole",
                schema: "dispute",
                table: "dispute_messages",
                type: "character varying(16)",
                maxLength: 16,
                nullable: false,
                defaultValue: "USER");

            migrationBuilder.AddColumn<string>(
                name: "FileHash",
                schema: "dispute",
                table: "dispute_evidence",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            // ── Trust-score integration (Severity / FaultParty / DisputeFaultLink) ──
            // These were applied out-of-band on existing databases before a migration was
            // generated, so guard with IF NOT EXISTS: fresh DBs get them here, existing
            // DBs (which already have the table/columns) skip them harmlessly.
            migrationBuilder.Sql(@"
                ALTER TABLE dispute.disputes ADD COLUMN IF NOT EXISTS ""Severity"" integer NULL;
                ALTER TABLE dispute.disputes ADD COLUMN IF NOT EXISTS ""FaultParty"" integer NULL;
                CREATE TABLE IF NOT EXISTS dispute.dispute_fault_links (
                    ""Id"" uuid NOT NULL,
                    ""DisputeId"" uuid NOT NULL,
                    ""UserId"" uuid NOT NULL,
                    ""FaultParty"" integer NOT NULL,
                    ""Severity"" integer NOT NULL,
                    ""ResolutionDate"" timestamp with time zone NOT NULL,
                    ""AppliedToScore"" boolean NOT NULL,
                    ""CreatedAt"" timestamp with time zone NOT NULL,
                    CONSTRAINT ""PK_dispute_fault_links"" PRIMARY KEY (""Id""),
                    CONSTRAINT ""FK_dispute_fault_links_disputes_DisputeId"" FOREIGN KEY (""DisputeId"")
                        REFERENCES dispute.disputes (""Id"") ON DELETE CASCADE
                );
                CREATE INDEX IF NOT EXISTS ""IX_dispute_fault_links_AppliedToScore""
                    ON dispute.dispute_fault_links (""AppliedToScore"");
                CREATE INDEX IF NOT EXISTS ""IX_dispute_fault_links_DisputeId""
                    ON dispute.dispute_fault_links (""DisputeId"");
                CREATE INDEX IF NOT EXISTS ""IX_dispute_fault_links_UserId""
                    ON dispute.dispute_fault_links (""UserId"");
            ");

            migrationBuilder.CreateIndex(
                name: "IX_disputes_AssignedAdminId",
                schema: "dispute",
                table: "disputes",
                column: "AssignedAdminId");

            migrationBuilder.CreateIndex(
                name: "IX_disputes_SlaDeadline",
                schema: "dispute",
                table: "disputes",
                column: "SlaDeadline");

            migrationBuilder.CreateIndex(
                name: "IX_dispute_messages_Flagged",
                schema: "dispute",
                table: "dispute_messages",
                column: "Flagged");

            // ── Append-only hardening (evidence + chat are immutable) ─────────────
            // Defense in depth: the DB trigger blocks UPDATE/DELETE even when the role
            // holds the grants (e.g. the app connects as the schema owner, for whom a
            // REVOKE would otherwise be a no-op). Edits/retractions must be modelled as
            // new rows, never destructive mutations.
            migrationBuilder.Sql(@"
                CREATE OR REPLACE FUNCTION dispute.prevent_mutation() RETURNS trigger AS $$
                BEGIN
                    RAISE EXCEPTION 'Table % is append-only: % is not permitted', TG_TABLE_NAME, TG_OP;
                END;
                $$ LANGUAGE plpgsql;

                DROP TRIGGER IF EXISTS trg_dispute_evidence_append_only ON dispute.dispute_evidence;
                CREATE TRIGGER trg_dispute_evidence_append_only
                BEFORE UPDATE OR DELETE ON dispute.dispute_evidence
                FOR EACH ROW EXECUTE FUNCTION dispute.prevent_mutation();

                DROP TRIGGER IF EXISTS trg_dispute_messages_append_only ON dispute.dispute_messages;
                CREATE TRIGGER trg_dispute_messages_append_only
                BEFORE UPDATE OR DELETE ON dispute.dispute_messages
                FOR EACH ROW EXECUTE FUNCTION dispute.prevent_mutation();
            ");
            migrationBuilder.Sql("REVOKE UPDATE, DELETE ON dispute.dispute_evidence FROM payguard;");
            migrationBuilder.Sql("REVOKE UPDATE, DELETE ON dispute.dispute_messages FROM payguard;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS trg_dispute_evidence_append_only ON dispute.dispute_evidence;");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS trg_dispute_messages_append_only ON dispute.dispute_messages;");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS dispute.prevent_mutation();");
            migrationBuilder.Sql("GRANT UPDATE, DELETE ON dispute.dispute_evidence TO payguard;");
            migrationBuilder.Sql("GRANT UPDATE, DELETE ON dispute.dispute_messages TO payguard;");

            migrationBuilder.DropTable(
                name: "dispute_fault_links",
                schema: "dispute");

            migrationBuilder.DropIndex(
                name: "IX_disputes_AssignedAdminId",
                schema: "dispute",
                table: "disputes");

            migrationBuilder.DropIndex(
                name: "IX_disputes_SlaDeadline",
                schema: "dispute",
                table: "disputes");

            migrationBuilder.DropIndex(
                name: "IX_dispute_messages_Flagged",
                schema: "dispute",
                table: "dispute_messages");

            migrationBuilder.DropColumn(
                name: "Appealed",
                schema: "dispute",
                table: "disputes");

            migrationBuilder.DropColumn(
                name: "AssignedAdminId",
                schema: "dispute",
                table: "disputes");

            migrationBuilder.DropColumn(
                name: "Escalated",
                schema: "dispute",
                table: "disputes");

            migrationBuilder.DropColumn(
                name: "EvidenceDeadline",
                schema: "dispute",
                table: "disputes");

            migrationBuilder.DropColumn(
                name: "EvidenceMerkleRoot",
                schema: "dispute",
                table: "disputes");

            migrationBuilder.DropColumn(
                name: "FaultParty",
                schema: "dispute",
                table: "disputes");

            migrationBuilder.DropColumn(
                name: "ResolutionBuyerBps",
                schema: "dispute",
                table: "disputes");

            migrationBuilder.DropColumn(
                name: "ResolutionSellerBps",
                schema: "dispute",
                table: "disputes");

            migrationBuilder.DropColumn(
                name: "ResolutionType",
                schema: "dispute",
                table: "disputes");

            migrationBuilder.DropColumn(
                name: "Severity",
                schema: "dispute",
                table: "disputes");

            migrationBuilder.DropColumn(
                name: "SlaDeadline",
                schema: "dispute",
                table: "disputes");

            migrationBuilder.DropColumn(
                name: "Flagged",
                schema: "dispute",
                table: "dispute_messages");

            migrationBuilder.DropColumn(
                name: "FlaggedReason",
                schema: "dispute",
                table: "dispute_messages");

            migrationBuilder.DropColumn(
                name: "SenderRole",
                schema: "dispute",
                table: "dispute_messages");

            migrationBuilder.DropColumn(
                name: "FileHash",
                schema: "dispute",
                table: "dispute_evidence");

            migrationBuilder.AlterColumn<string>(
                name: "Resolution",
                schema: "dispute",
                table: "disputes",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(500)",
                oldMaxLength: 500,
                oldNullable: true);
        }
    }
}