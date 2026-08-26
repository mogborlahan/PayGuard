-- 003-widen-delivery-split-codes.sql
-- ============================================================================
-- Baseline for environments whose escrow.delivery_records table already has the
-- IVR split-code columns (SellerPin/BuyerPin/FullCodeHash/DispatchCallSid/...)
-- from the out-of-band patch (002-add-missing-entity-columns.sql) but whose
-- public."__EFMigrationsHistory" does NOT record the EF migration
-- 20260806001114_WidenDeliverySplitCodes.
--
-- Why this exists:
--   The EF migration WidenDeliverySplitCodes is the *fresh-database* delta: it
--   both widens SellerPin/BuyerPin varchar(4) -> varchar(6) (the 6+6 delivery
--   code split) and backfills the stale model snapshot (the IVR fields + IVR
--   tables that were previously patched with raw SQL). On a DB that already has
--   the patched schema, APPLYING the migration would fail with duplicate
--   column/table errors. Startup reconciliation is non-fatal, so the failure
--   would just be re-logged as a PostgresException on every restart and the
--   migration would stay pending forever.
--
-- For such environments, run THIS script instead of letting EF apply the
-- migration: it widens the pin columns and records the migration as applied.
-- Fresh databases must NOT run this script — they apply the migration normally.
-- ============================================================================

BEGIN;

ALTER TABLE escrow.delivery_records
    ALTER COLUMN "SellerPin" TYPE character varying(6),
    ALTER COLUMN "BuyerPin" TYPE character varying(6);

INSERT INTO public."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
VALUES ('20260806001114_WidenDeliverySplitCodes', '10.0.9')
ON CONFLICT DO NOTHING;

COMMIT;
