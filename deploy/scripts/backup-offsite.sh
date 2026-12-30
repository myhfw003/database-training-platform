#!/usr/bin/env bash
# 每日 03:30 由宿主机 cron 执行：把 /data/dtp/backup 同步到异地（07 §5）。
# 在 deploy/.env 设置 DTP_OFFSITE_TARGET（rsync 格式：user@host:/path/ 或 /mnt/nas/dtp-backup/）后生效；
# 未设置时直接跳过并返回 0，不视为失败。保留期由本地脚本控制，异地只追加不删除。
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
DEPLOY_DIR="$(dirname "$SCRIPT_DIR")"
cd "$DEPLOY_DIR"

if [[ -f .env ]]; then
  while IFS='=' read -r key value; do
    if [[ "$key" =~ ^(DTP_[A-Z0-9_]+)$ && -z "${!key:-}" ]]; then
      export "$key=$value"
    fi
  done < .env
fi

SRC_DIR="${DTP_BACKUP_ROOT:-/data/dtp/backup}"
TARGET="${DTP_OFFSITE_TARGET:-}"
if [[ -z "$TARGET" ]]; then
  echo "[offsite] $(date '+%F %T') 未配置 DTP_OFFSITE_TARGET，跳过异地备份"
  exit 0
fi
if [[ ! -d "$SRC_DIR" ]]; then
  echo "[offsite] 备份目录不存在：$SRC_DIR" >&2
  exit 1
fi
if ! command -v rsync >/dev/null 2>&1; then
  echo "[offsite] 缺少 rsync，请先安装（apt install rsync）" >&2
  exit 1
fi

# shellcheck disable=SC2086
rsync -a --partial ${DTP_OFFSITE_RSYNC_OPTS:-} "$SRC_DIR"/ "$TARGET"/
echo "[offsite] $(date '+%F %T') 已同步 $SRC_DIR -> $TARGET"
