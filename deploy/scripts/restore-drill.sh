#!/usr/bin/env bash
# 备份恢复演练（07 §5.1，公测 P1）：把最新（或指定）元数据库 dump 恢复到一个临时库并校验核心表行数，不触碰生产库 dtp。
# 用法：deploy/scripts/restore-drill.sh [dump 文件路径]
# 环境变量：DTP_BACKUP_DIR、DTP_BACKUP_MAX_AGE_HOURS（默认 26）、DTP_PG_CONTAINER（指定后直接 docker exec 该容器，不依赖 compose）
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
DEPLOY_DIR="$(dirname "$SCRIPT_DIR")"
cd "$DEPLOY_DIR"

if [[ -f .env ]]; then
  set -a
  # shellcheck disable=SC1091
  source .env
  set +a
fi

BACKUP_DIR="${DTP_BACKUP_DIR:-/data/dtp/backup/pg}"
MAX_AGE_HOURS="${DTP_BACKUP_MAX_AGE_HOURS:-26}"
PG_USER="${POSTGRES_USER:?请设置 POSTGRES_USER（.env 或环境变量）}"
drill_db="dtp_restore_drill_$(date +%Y%m%d%H%M%S)"

dump="${1:-}"
if [[ -z "$dump" ]]; then
  dump="$(ls -1t "$BACKUP_DIR"/dtp-*.dump 2>/dev/null | head -1 || true)"
fi
if [[ -z "$dump" || ! -s "$dump" ]]; then
  echo "[drill] 未找到可用的备份文件（$BACKUP_DIR/dtp-*.dump）" >&2
  exit 1
fi

age_hours=$(( ( $(date +%s) - $(stat -c %Y "$dump") ) / 3600 ))
if (( age_hours > MAX_AGE_HOURS )); then
  echo "[drill] 最新备份 $dump 已过期（${age_hours}h > ${MAX_AGE_HOURS}h），请检查定时备份任务" >&2
  exit 1
fi

run_pg() {
  if [[ -n "${DTP_PG_CONTAINER:-}" ]]; then
    docker exec -i "$DTP_PG_CONTAINER" "$@"
  else
    docker compose exec -T postgres "$@"
  fi
}

cleanup() {
  run_pg psql -U "$PG_USER" -d postgres -v ON_ERROR_STOP=1 -c "DROP DATABASE IF EXISTS \"$drill_db\";" >/dev/null 2>&1 || true
}
trap cleanup EXIT

echo "[drill] 使用备份：$dump（${age_hours} 小时前）"
run_pg psql -U "$PG_USER" -d postgres -v ON_ERROR_STOP=1 -c "CREATE DATABASE \"$drill_db\";" >/dev/null
run_pg pg_restore -U "$PG_USER" -d "$drill_db" --no-owner --exit-on-error < "$dump"

counts="$(run_pg psql -U "$PG_USER" -d "$drill_db" -At -F ' ' -c "
  SELECT 'users', count(*) FROM users
  UNION ALL SELECT 'tasks', count(*) FROM tasks
  UNION ALL SELECT 'task_versions', count(*) FROM task_versions
  UNION ALL SELECT 'attempts', count(*) FROM attempts
  UNION ALL SELECT 'attempt_events', count(*) FROM attempt_events
  UNION ALL SELECT 'platform_events', count(*) FROM platform_events;")"
echo "[drill] 恢复成功，核心表行数："
echo "$counts" | sed 's/^/[drill]   /'

users_count="$(echo "$counts" | awk '$1=="users"{print $2}')"
if [[ -z "$users_count" || "$users_count" -lt 1 ]]; then
  echo "[drill] 校验失败：users 表为空" >&2
  exit 1
fi
echo "[drill] $(date '+%F %T') 恢复演练通过（临时库 $drill_db 已清理）"
