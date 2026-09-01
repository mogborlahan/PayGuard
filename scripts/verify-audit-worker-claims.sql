-- Run this in two PostgreSQL sessions concurrently after the outbox migration.
-- Each session should use a separate transaction and receive different rows.
BEGIN;

SELECT *
FROM admin.immutable_audit_outbox
WHERE "DeliveredAtUtc" IS NULL
  AND "NextAttemptAtUtc" <= NOW()
  AND ("ClaimedAtUtc" IS NULL OR "ClaimedAtUtc" < NOW() - INTERVAL '5 minutes')
ORDER BY "NextAttemptAtUtc"
FOR UPDATE SKIP LOCKED
LIMIT 50;

-- Inspect the selected rows, then ROLLBACK this read-only verification transaction.
ROLLBACK;
