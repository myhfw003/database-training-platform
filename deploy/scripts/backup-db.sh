#!/usr/bin/env bash
# 每日 02:00 由宿主机 cron 执行：备份元数据库并清理 30 天前的 dump（07 §5.1）
# cron 示例：0 2 * * * /opt/dtp/deploy/scripts/backup-db.sh >> /data/dtp/logs/backup.log 2>&1
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
DEPLOY_DIR="$(dirname "$SCRIPT_DIR")"
cd "$DEPLOY_DIR"

if [[ ! -f .env ]]; then
  echo "[backup] 缺少 .env" >&2
  exit 1
fi
set -a
# shellcheck disable=SC1091
source .env
set +a

BACKUP_DIR="${DTP_BACKUP_DIR:-/data/dtp/backup/pg}"
RETAIN_DAYS="${DTP_BACKUP_RETAIN_DAYS:-30}"
mkdir -p "$BACKUP_DIR"

target="$BACKUP_DIR/dtp-$(date +%F).dump"
tmp="$target.partial"

docker compose exec -T postgres pg_dump -U "$POSTGRES_USER" -d dtp -Fc > "$tmp"
mv "$tmp" "$target"
echo "[backup] $(date '+%F %T') 已生成 $target ($(du -h "$target" | cut -f1))"

find "$BACKUP_DIR" -name 'dtp-*.dump' -mtime +"$RETAIN_DAYS" -delete
