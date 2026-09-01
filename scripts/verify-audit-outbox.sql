-- Read-only audit worker verification queries.
SELECT COUNT(*) AS pending_outbox
FROM admin.immutable_audit_outbox
WHERE "DeliveredAtUtc" IS NULL;

SELECT COUNT(*) AS delivered_outbox
FROM admin.immutable_audit_outbox
WHERE "DeliveredAtUtc" IS NOT NULL;

SELECT "LastSeenAtUtc", "ProcessedCount", "DeliveredCount", "FailedCount", "LastError"
FROM admin.immutable_audit_worker_heartbeat
WHERE "Id" = 1;
