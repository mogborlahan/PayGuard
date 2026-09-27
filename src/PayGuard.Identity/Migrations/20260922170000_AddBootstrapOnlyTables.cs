using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations.Builders;

#nullable disable

namespace PayGuard.Identity.Migrations
{
    /// <summary>
    /// Creates the six Identity-model tables that no migration ever created. They entered the
    /// model (and the snapshot) without a matching migration and were provisioned only by the
    /// idempotent bootstrap SQL in Program.cs — so a database built purely by EF migrations
    /// was missing the trust-score, score-appeal, session-event and refresh-token-usage tables
    /// until the web host's bootstrap ran.
    ///
    /// Typed EF operations (CreateTable/CreateIndex), mirroring the model exactly:
    ///  - the reconciler can verify each operation's existence on databases the bootstrap
    ///    already provisioned, and baseline the migration instead of re-running it;
    ///  - a fresh database gets every table from migrations alone, so
    ///    <c>Database:ApplyMigrationsOnStartup</c> is no longer required for correctness.
    /// </summary>
    public partial class AddBootstrapOnlyTables : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(name: "scoring");

            // ── scoring.trust_score_snapshots ──
            migrationBuilder.CreateTable(
                name: "trust_score_snapshots",
                schema: "scoring",
                columns: table => new
                {
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    StandingScore = table.Column<int>(type: "integer", nullable: false),
                    StandingTier = table.Column<int>(type: "integer", nullable: false),
                    DisplayedStandingTier = table.Column<int>(type: "integer", nullable: false),
                    ExperienceLevel = table.Column<int>(type: "integer", nullable: false),
                    TotalCompletedTransactions = table.Column<int>(type: "integer", nullable: false),
                    AccountAgeDays = table.Column<int>(type: "integer", nullable: false),
                    Trend = table.Column<int>(type: "integer", nullable: false),
                    LastComputedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ScoringConfigVersionId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_trust_score_snapshots", x => x.UserId);
                    table.ForeignKey(
                        name: "FK_trust_score_snapshots_users_UserId",
                        column: x => x.UserId,
                        principalSchema: "identity",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            // ── scoring.trust_score_event_ledger ──
            migrationBuilder.CreateTable(
                name: "trust_score_event_ledger",
                schema: "scoring",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    EventType = table.Column<int>(type: "integer", nullable: false),
                    RawScoreDelta = table.Column<decimal>(type: "numeric(8,2)", precision: 8, scale: 2, nullable: false),
                    AppliedScoreDelta = table.Column<decimal>(type: "numeric(8,2)", precision: 8, scale: 2, nullable: false),
                    RunningStandingScoreAfter = table.Column<int>(type: "integer", nullable: false),
                    RunningDisplayedTierAfter = table.Column<int>(type: "integer", nullable: false),
                    DisputeSeverity = table.Column<int>(type: "integer", nullable: true),
                    RelatedTransactionId = table.Column<Guid>(type: "uuid", nullable: true),
                    RelatedDisputeId = table.Column<Guid>(type: "uuid", nullable: true),
                    ScoringConfigVersionId = table.Column<Guid>(type: "uuid", nullable: false),
                    AdminActorId = table.Column<Guid>(type: "uuid", nullable: true),
                    ReasonText = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_trust_score_event_ledger", x => x.Id);
                    table.ForeignKey(
                        name: "FK_trust_score_event_ledger_users_UserId",
                        column: x => x.UserId,
                        principalSchema: "identity",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_trust_score_event_ledger_UserId",
                schema: "scoring", table: "trust_score_event_ledger", column: "UserId");
            migrationBuilder.CreateIndex(
                name: "IX_trust_score_event_ledger_CreatedAt",
                schema: "scoring", table: "trust_score_event_ledger", column: "CreatedAt");
            migrationBuilder.CreateIndex(
                name: "IX_trust_score_event_ledger_EventType",
                schema: "scoring", table: "trust_score_event_ledger", column: "EventType");

            // ── scoring.scoring_config_versions ──
            migrationBuilder.CreateTable(
                name: "scoring_config_versions",
                schema: "scoring",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    VersionLabel = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    DefaultNewUserScore = table.Column<int>(type: "integer", nullable: false, defaultValue: 50),
                    RollingWindowTransactionCount = table.Column<int>(type: "integer", nullable: false, defaultValue: 30),
                    RollingWindowDays = table.Column<int>(type: "integer", nullable: false, defaultValue: 90),
                    VolumeModifierMax = table.Column<decimal>(type: "numeric(5,2)", precision: 5, scale: 2, nullable: false, defaultValue: 0.50m),
                    DisputeMaxPenalty = table.Column<int>(type: "integer", nullable: false, defaultValue: 60),
                    DisputeCurveK = table.Column<decimal>(type: "numeric(5,3)", precision: 5, scale: 3, nullable: false, defaultValue: 0.500m),
                    SeverityMinorQualityComplaint = table.Column<decimal>(type: "numeric(5,2)", precision: 5, scale: 2, nullable: false, defaultValue: 0.50m),
                    SeverityItemNotAsDescribed = table.Column<decimal>(type: "numeric(5,2)", precision: 5, scale: 2, nullable: false, defaultValue: 1.00m),
                    SeverityNonDeliveryConfirmed = table.Column<decimal>(type: "numeric(5,2)", precision: 5, scale: 2, nullable: false, defaultValue: 1.75m),
                    SeverityConfirmedFraud = table.Column<decimal>(type: "numeric(5,2)", precision: 5, scale: 2, nullable: false, defaultValue: 3.00m),
                    ExperienceDampeningFloor = table.Column<decimal>(type: "numeric(5,2)", precision: 5, scale: 2, nullable: false, defaultValue: 0.70m),
                    ExperienceDampeningDecayRate = table.Column<decimal>(type: "numeric(5,2)", precision: 5, scale: 2, nullable: false, defaultValue: 0.15m),
                    KycBoostValue = table.Column<int>(type: "integer", nullable: false, defaultValue: 10),
                    TierPoorMax = table.Column<int>(type: "integer", nullable: false, defaultValue: 29),
                    TierFairMax = table.Column<int>(type: "integer", nullable: false, defaultValue: 54),
                    TierGoodMax = table.Column<int>(type: "integer", nullable: false, defaultValue: 74),
                    TierStrongMax = table.Column<int>(type: "integer", nullable: false, defaultValue: 89),
                    HysteresisBand = table.Column<int>(type: "integer", nullable: false, defaultValue: 2),
                    MaxTierDropPerSingleEvent = table.Column<int>(type: "integer", nullable: false, defaultValue: 1),
                    ExperienceNewMax = table.Column<int>(type: "integer", nullable: false, defaultValue: 4),
                    ExperienceDevelopingMax = table.Column<int>(type: "integer", nullable: false, defaultValue: 49),
                    ExperienceExperiencedMax = table.Column<int>(type: "integer", nullable: false, defaultValue: 499),
                    EffectiveFrom = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    EffectiveTo = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CreatedBy = table.Column<Guid>(type: "uuid", nullable: false),
                    ApprovedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_scoring_config_versions", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_scoring_config_versions_VersionLabel",
                schema: "scoring", table: "scoring_config_versions", column: "VersionLabel", unique: true);
            migrationBuilder.CreateIndex(
                name: "IX_scoring_config_versions_EffectiveFrom",
                schema: "scoring", table: "scoring_config_versions", column: "EffectiveFrom");

            // ── scoring.score_appeals ──
            migrationBuilder.CreateTable(
                name: "score_appeals",
                schema: "scoring",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    RelatedEventId = table.Column<Guid>(type: "uuid", nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    UserStatement = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    AdminNotes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    ResolvedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ResolvedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_score_appeals", x => x.Id);
                    table.ForeignKey(
                        name: "FK_score_appeals_users_UserId",
                        column: x => x.UserId,
                        principalSchema: "identity",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_score_appeals_trust_score_event_ledger_RelatedEventId",
                        column: x => x.RelatedEventId,
                        principalSchema: "scoring",
                        principalTable: "trust_score_event_ledger",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_score_appeals_UserId",
                schema: "scoring", table: "score_appeals", column: "UserId");
            migrationBuilder.CreateIndex(
                name: "IX_score_appeals_Status",
                schema: "scoring", table: "score_appeals", column: "Status");
            migrationBuilder.CreateIndex(
                name: "IX_score_appeals_RelatedEventId",
                schema: "scoring", table: "score_appeals", column: "RelatedEventId");

            // ── identity.session_event_logs ──
            migrationBuilder.CreateTable(
                name: "session_event_logs",
                schema: "identity",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    SessionId = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    EventType = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Metadata = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_session_event_logs", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_session_event_logs_SessionId",
                schema: "identity", table: "session_event_logs", column: "SessionId");
            migrationBuilder.CreateIndex(
                name: "IX_session_event_logs_UserId",
                schema: "identity", table: "session_event_logs", column: "UserId");
            migrationBuilder.CreateIndex(
                name: "IX_session_event_logs_CreatedAt",
                schema: "identity", table: "session_event_logs", column: "CreatedAt");

            // ── identity.refresh_token_usage_log ──
            migrationBuilder.CreateTable(
                name: "refresh_token_usage_log",
                schema: "identity",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    SessionId = table.Column<Guid>(type: "uuid", nullable: true),
                    TokenFamilyId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Jti = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    UsedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    IpAddress = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    Result = table.Column<int>(type: "integer", nullable: false, defaultValue: 0)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_refresh_token_usage_log", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_refresh_token_usage_log_SessionId",
                schema: "identity", table: "refresh_token_usage_log", column: "SessionId");
            migrationBuilder.CreateIndex(
                name: "IX_refresh_token_usage_log_TokenFamilyId",
                schema: "identity", table: "refresh_token_usage_log", column: "TokenFamilyId");
            migrationBuilder.CreateIndex(
                name: "IX_refresh_token_usage_log_UsedAt",
                schema: "identity", table: "refresh_token_usage_log", column: "UsedAt");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(name: "refresh_token_usage_log", schema: "identity");
            migrationBuilder.DropTable(name: "session_event_logs", schema: "identity");
            migrationBuilder.DropTable(name: "score_appeals", schema: "scoring");
            migrationBuilder.DropTable(name: "scoring_config_versions", schema: "scoring");
            migrationBuilder.DropTable(name: "trust_score_event_ledger", schema: "scoring");
            migrationBuilder.DropTable(name: "trust_score_snapshots", schema: "scoring");
        }
    }
}
