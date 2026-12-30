#!/usr/bin/env bash
# 每日 02:30 由宿主机 cron 执行：MinIO 数据卷快照（07 §5.2），保留 30 天。
# MinIO 单节点数据在 compose 卷 dtp_minio-data（项目名 dtp + 卷名 minio-data）；用 alpine/busybox tar 打快照，无需联网安装工具。
# 也可直接备份宿主机卷目录：DTP_OBJ_HOST_MODE=1 DTP_OBJ_SRC=/var/lib/docker/volumes/dtp_minio-data/_data
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
DEPLOY_DIR="$(dirname "$SCRIPT_DIR")"
cd "$DEPLOY_DIR"

BACKUP_ROOT="${DTP_BACKUP_DIR:-/data/dtp/backup/minio}"
RETAIN_DAYS="${DTP_BACKUP_RETAIN_DAYS:-30}"
today="$(date +%F)"
target="$BACKUP_ROOT/$today.tar.gz"
mkdir -p "$BACKUP_ROOT"

if [[ "${DTP_OBJ_HOST_MODE:-0}" == "1" && -n "${DTP_OBJ_SRC:-}" ]]; then
  tar -C "$DTP_OBJ_SRC" -czf "$target.tmp" . && mv "$target.tmp" "$target"
else
  docker run --rm \
    -v dtp_minio-data:/src:ro \
    -v "$BACKUP_ROOT:/backup" \
    alpine:3.20 sh -c "tar -C /src -czf /backup/$today.tar.gz.tmp . && mv /backup/$today.tar.gz.tmp /backup/$today.tar.gz"
fi

echo "[backup-minio] $(date '+%F %T') 已生成快照 $target ($(du -h "$target" | cut -f1))"
find "$BACKUP_ROOT" -maxdepth 1 -type f -name '????-??-??.tar.gz' -mtime +"$RETAIN_DAYS" -delete
