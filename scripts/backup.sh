#!/usr/bin/env bash
# =============================================================================
# PayGuard — Backup & Recovery Script
# =============================================================================
# Usage:
#   ./scripts/backup.sh                  # Run all backups (daily cron job)
#   ./scripts/backup.sh postgres          # PostgreSQL only
#   ./scripts/backup.sh config            # Config exports (Redis, RabbitMQ)
#   ./scripts/backup.sh storage           # Object storage sync
#   ./scripts/backup.sh all-upload        # Run backups + upload to off-site
#   ./scripts/backup.sh verify            # Verify backup integrity
#   ./scripts/backup.sh restore           # Interactive restore menu
#
# Schedule (crontab):
#   0 2 * * * /opt/payguard/scripts/backup.sh all-upload >> /var/log/payguard-backup.log 2>&1
#   0 3 * * 0 /opt/payguard/scripts/backup.sh config >> /var/log/payguard-backup.log 2>&1
# =============================================================================

set -euo pipefail

# ── Configuration ──────────────────────────────────────────────────────────
BACKUP_DIR="${BACKUP_DIR:-/backups/payguard}"
LOG_FILE="${LOG_FILE:-/var/log/payguard-backup.log}"
TIMESTAMP="$(date +%Y%m%d_%H%M%S)"
DATE_ONLY="$(date +%Y-%m-%d)"
RETENTION_DAILY=7
RETENTION_WEEKLY=4
RETENTION_MONTHLY=3

# Load .env if available (before connection string parsing)
if [[ -f .env ]]; then
    set -a; source .env; set +a
fi

# Supabase (production) — parsed from ConnectionStrings__Default
# Format: Host=aws-0-eu-central-1.pooler.supabase.com;Database=postgres;Username=postgres.qhhcyysaojfedlfcposp;Password=...;SSL Mode=VerifyFull
_CONN="${ConnectionStrings__Default:-}"
if [[ -n "$_CONN" ]]; then
    SUPABASE_HOST="${_CONN%%;*}"
    SUPABASE_HOST="${SUPABASE_HOST##*Host=}"
    SUPABASE_DB="${_CONN##*Database=}"
    SUPABASE_DB="${SUPABASE_DB%%;*}"
    SUPABASE_USER="${_CONN##*Username=}"
    SUPABASE_USER="${SUPABASE_USER%%;*}"
    export PGPASSWORD="${_CONN##*Password=}"
    PGPASSWORD="${PGPASSWORD%%;*}"
fi

# RabbitMQ (CloudAMQP)
RABBITMQ_HOST="${RABBITMQ_HOST:-}"
RABBITMQ_USER="${RABBITMQ_USER:-}"
RABBITMQ_PASS="${RABBITMQ_PASS:-}"

# S3-compatible off-site storage (optional — set these to enable upload)
S3_BUCKET="${S3_BUCKET:-}"
S3_ENDPOINT="${S3_ENDPOINT:-}"
S3_ACCESS_KEY="${S3_ACCESS_KEY:-}"
S3_SECRET_KEY="${S3_SECRET_KEY:-}"

# ── Helpers ────────────────────────────────────────────────────────────────

mkdir -p "${BACKUP_DIR}/postgres" "${BACKUP_DIR}/config" "${BACKUP_DIR}/storage" "${BACKUP_DIR}/immudb"

log() { echo "[$(date '+%Y-%m-%d %H:%M:%S')] $*" | tee -a "$LOG_FILE"; }

error_exit() { log "ERROR: $*"; exit 1; }

cleanup_old() {
    local dir="$1" pattern="$2" keep="$3"
    ls -1tr "${dir}/${pattern}" 2>/dev/null | head -n -"${keep}" | while read -r f; do
        rm -f "${dir}/${f}"
        log "Cleaned up old backup: ${dir}/${f}"
    done
}

s3_upload() {
    local src="$1" dest="$2"
    if [[ -z "$S3_BUCKET" ]]; then
        log "S3 not configured — skipping upload of ${src}"
        return 0
    fi
    if command -v aws &>/dev/null; then
        AWS_ACCESS_KEY_ID="$S3_ACCESS_KEY" AWS_SECRET_ACCESS_KEY="$S3_SECRET_KEY" \
        aws s3 cp "$src" "${S3_BUCKET}/${dest}" --endpoint-url "${S3_ENDPOINT:-}" --only-show-errors
        log "Uploaded ${src} → ${S3_BUCKET}/${dest}"
    elif command -v rclone &>/dev/null; then
        rclone copy "$src" "s3-backup:${dest}" --progress
        log "Uploaded ${src} → s3-backup:${dest}"
    else
        log "WARNING: No S3 client (awscli/rclone) found — backup stored locally only"
    fi
}

verify_dump() {
    local file="$1"
    if [[ ! -f "$file" ]]; then
        log "VERIFY FAILED: ${file} does not exist"
        return 1
    fi
    local size
    size=$(stat -c%s "$file" 2>/dev/null || stat -f%z "$file" 2>/dev/null)
    if [[ "$size" -lt 1000 ]]; then
        log "VERIFY FAILED: ${file} is too small (${size} bytes)"
        return 1
    fi
    log "VERIFY OK: ${file} (${size} bytes)"
    return 0
}

# ── Backup Functions ───────────────────────────────────────────────────────

backup_postgres() {
    log "=== PostgreSQL backup started ==="

    local dump_file="${BACKUP_DIR}/postgres/payguard_${TIMESTAMP}.dump"

    if [[ -z "${PGPASSWORD:-}" ]]; then
        log "WARNING: No PGPASSWORD set — checking .env file"
        if [[ -f .env ]]; then
            set -a; source .env; set +a
        fi
    fi

    if [[ -z "${PGPASSWORD:-}" ]]; then
        log "WARNING: PGPASSWORD still not set — trying local Docker PostgreSQL"
        if docker compose ps postgres &>/dev/null; then
            log "Found local Docker PostgreSQL"
            docker compose exec -T postgres pg_dump \
                -U payguard -d payguard \
                --format=custom --compress=9 \
                > "$dump_file" || error_exit "Local pg_dump failed"
        else
            error_exit "No PostgreSQL connection available — set ConnectionStrings__Default in .env"
        fi
    else
        log "Dumping remote Supabase database..."
        pg_dump \
            "host=${SUPABASE_HOST} dbname=${SUPABASE_DB} user=${SUPABASE_USER} sslmode=require" \
            --no-owner --no-acl \
            --format=custom --compress=9 \
            --file="$dump_file" || error_exit "Remote pg_dump failed"
    fi

    verify_dump "$dump_file" || error_exit "PostgreSQL backup verification failed"
    s3_upload "$dump_file" "postgres/payguard_${TIMESTAMP}.dump"

    # Retention cleanup
    cleanup_old "${BACKUP_DIR}/postgres" "payguard_*.dump" "$RETENTION_DAILY"

    log "=== PostgreSQL backup completed: ${dump_file} ==="
}

backup_config() {
    log "=== Config exports started ==="

    # RabbitMQ definitions (topology export)
    if [[ -n "$RABBITMQ_HOST" ]] && [[ -n "$RABBITMQ_USER" ]]; then
        local rmq_file="${BACKUP_DIR}/config/rabbitmq_definitions_${TIMESTAMP}.json"
        curl -s -u "${RABBITMQ_USER}:${RABBITMQ_PASS}" \
            "https://${RABBITMQ_HOST}/api/definitions" \
            -o "$rmq_file" && log "RabbitMQ definitions exported" || log "WARNING: RabbitMQ export failed"
        s3_upload "$rmq_file" "config/rabbitmq_definitions_${TIMESTAMP}.json"
    else
        log "RabbitMQ not configured — skipping"
    fi

    # Salt (for JWT, encryption keys) — export config snapshot
    local config_file="${BACKUP_DIR}/config/payguard_config_snapshot_${TIMESTAMP}.txt"
    {
        echo "=== PayGuard Configuration Snapshot ==="
        echo "Date: ${DATE_ONLY}"
        echo "Git Commit: $(git rev-parse --short HEAD 2>/dev/null || echo 'unknown')"
        echo "Git Branch: $(git rev-parse --abbrev-ref HEAD 2>/dev/null || echo 'unknown')"
        echo "=== Environment (sanitized) ==="
        # Only export non-secret variables
        grep -v 'SECRET\|PASSWORD\|KEY\|TOKEN\|secret\|password\|key\|token' .env 2>/dev/null || true
        echo "=== Docker Compose Services ==="
        docker compose config --services 2>/dev/null || true
    } > "$config_file"
    log "Config snapshot saved"
    s3_upload "$config_file" "config/payguard_config_snapshot_${TIMESTAMP}.txt"

    cleanup_old "${BACKUP_DIR}/config" "*.json" 2
    cleanup_old "${BACKUP_DIR}/config" "*.txt" 4

    log "=== Config exports completed ==="
}

backup_storage() {
    log "=== Object storage sync started ==="

    local storage_dir="${BACKUP_DIR}/storage"

    # If using MinIO locally (dev)
    if docker compose ps minio &>/dev/null; then
        log "MinIO is running — backing up via volume snapshot"
        local vol_file="${storage_dir}/minio_vol_${TIMESTAMP}.tar.gz"
        # Mount the Docker volume and tar it
        docker run --rm \
            -v minio_data:/source:ro \
            -v "${storage_dir}:/dest" \
            alpine tar czf "/dest/minio_vol_${TIMESTAMP}.tar.gz" \
            -C /source . && log "MinIO volume backed up" || log "WARNING: MinIO backup failed"
        s3_upload "$vol_file" "storage/minio_vol_${TIMESTAMP}.tar.gz"
    else
        log "MinIO not local — Supabase Storage has built-in backups"
        log "TIP: Enable cross-region replication in Supabase Storage dashboard"
    fi

    cleanup_old "${storage_dir}" "*.tar.gz" "$RETENTION_DAILY"
    log "=== Object storage sync completed ==="
}

backup_immudb() {
    log "=== immudb backup started ==="

    if docker compose ps immudb &>/dev/null; then
        local immudb_file="${BACKUP_DIR}/immudb/payguard_export_${TIMESTAMP}.snapshot"
        docker compose exec -T immudb immuclient \
            -a localhost:3322 --username "${IMMUDB_USER:-immudb}" --password "${IMMUDB_PASSWORD:-immudb_dev}" \
            export --db payguard 2>/dev/null > "$immudb_file" \
            && log "immudb exported" || log "WARNING: immudb export failed (may not be running)"
        # immudb is append-only — the data directory also serves as backup
        local immu_dir_backup="${BACKUP_DIR}/immudb/immudb_data_${TIMESTAMP}.tar.gz"
        docker run --rm \
            -v immudb_data:/source:ro \
            -v "${BACKUP_DIR}/immudb:/dest" \
            alpine tar czf "/dest/immudb_data_${TIMESTAMP}.tar.gz" \
            -C /source . && log "immudb data directory backed up" || true
        s3_upload "$immudb_file" "immudb/payguard_export_${TIMESTAMP}.snapshot"
    else
        log "immudb not local — skipping"
    fi

    log "=== immudb backup completed ==="
}

# ── Verify Backups ─────────────────────────────────────────────────────────

verify_backups() {
    log "=== Backup verification started ==="
    local failed=0
    local latest_postgres
    latest_postgres=$(ls -1t "${BACKUP_DIR}/postgres/"payguard_*.dump 2>/dev/null | head -1)
    if [[ -n "$latest_postgres" ]]; then
        verify_dump "$latest_postgres" || ((failed++))
    else
        log "WARNING: No PostgreSQL backups found"
    fi
    log "=== Verification completed with ${failed} failure(s) ==="
    return "$failed"
}

# ── Interactive Restore Menu ────────────────────────────────────────────────

restore_menu() {
    echo ""
    echo "╔══════════════════════════════════════════════════════╗"
    echo "║         PayGuard — Restore Assistant                 ║"
    echo "╚══════════════════════════════════════════════════════╝"
    echo ""
    echo "Available backups in ${BACKUP_DIR}:"
    echo ""

    PS3="Select backup type to restore (or 0 to quit): "
    options=("PostgreSQL" "immudb" "Config snapshot" "Cancel")
    select opt in "${options[@]}"; do
        case $opt in
            "PostgreSQL")
                echo ""
                local files=()
                while IFS= read -r f; do
                    files+=("$f")
                done < <(ls -1t "${BACKUP_DIR}/postgres/"payguard_*.dump 2>/dev/null | head -10)

                if [[ ${#files[@]} -eq 0 ]]; then
                    echo "No PostgreSQL backups found."
                    break
                fi

                echo "Select a backup to restore:"
                select restore_file in "${files[@]}" "Cancel"; do
                    if [[ "$restore_file" == "Cancel" ]]; then break; fi
                    if [[ -n "$restore_file" ]]; then
                        echo ""
                        echo "⚠️  WARNING: Restoring ${restore_file} will OVERWRITE the current database."
                        read -r -p "Are you sure? Type 'RESTORE' to confirm: " confirm
                        if [[ "$confirm" == "RESTORE" ]]; then
                            if [[ -n "${PGPASSWORD:-}" ]]; then
                                pg_restore --no-owner --no-acl --clean --if-exists \
                                    -h "$SUPABASE_HOST" -U "$SUPABASE_USER" -d "$SUPABASE_DB" \
                                    "$restore_file"
                                echo "✅ Restore completed."
                            else
                                # Try local Docker
                                docker compose exec -T postgres pg_restore -U payguard -d payguard \
                                    --clean --if-exists < "$restore_file"
                                echo "✅ Restore completed (local)."
                            fi
                        else
                            echo "Restore cancelled."
                        fi
                    fi
                    break
                done
                break
                ;;
            "immudb")
                echo "immudb is append-only. Restore by copying the data directory backup."
                echo "  docker compose stop immudb"
                echo "  docker run --rm -v immudb_data:/data -v ${BACKUP_DIR}/immudb:/backup alpine \\"
                echo "    tar xzf /backup/immudb_data_*.tar.gz -C /data"
                echo "  docker compose start immudb"
                break
                ;;
            "Config snapshot")
                local snap_files=()
                while IFS= read -r f; do
                    snap_files+=("$f")
                done < <(ls -1t "${BACKUP_DIR}/config/payguard_config_snapshot_*.txt" 2>/dev/null | head -5)

                if [[ ${#snap_files[@]} -eq 0 ]]; then
                    echo "No config snapshots found."
                    break
                fi
                select snap in "${snap_files[@]}" "Cancel"; do
                    if [[ -n "$snap" && "$snap" != "Cancel" ]]; then
                        echo "=== Config Snapshot Contents ==="
                        cat "$snap"
                    fi
                    break
                done
                break
                ;;
            "Cancel"|"")
                break
                ;;
        esac
        break
    done
    echo ""
    echo "Restore assistant closed."
}

# ── Main ────────────────────────────────────────────────────────────────────

main() {
    local command="${1:-all}"

    case "$command" in
        postgres|pg)
            backup_postgres
            ;;
        config)
            backup_config
            ;;
        storage)
            backup_storage
            ;;
        immudb)
            backup_immudb
            ;;
        all)
            backup_postgres
            backup_config
            backup_storage
            backup_immudb
            ;;
        all-upload)
            backup_postgres
            backup_config
            backup_storage
            backup_immudb
            log "All backups completed. Uploads handled per-service above."
            ;;
        verify)
            verify_backups
            ;;
        restore)
            restore_menu
            ;;
        *)
            echo "Usage: $0 {postgres|config|storage|immudb|all|all-upload|verify|restore}"
            echo ""
            echo "  postgres    — Backup PostgreSQL (Supabase or local Docker)"
            echo "  config      — Export RabbitMQ definitions + config snapshot"
            echo "  storage     — Sync MinIO / object storage"
            echo "  immudb      — Export immutable audit log"
            echo "  all         — Run all backups"
            echo "  all-upload  — Run all backups + upload to S3"
            echo "  verify      — Verify latest backup integrity"
            echo "  restore     — Interactive restore menu"
            exit 1
            ;;
    esac
}

main "$@"
