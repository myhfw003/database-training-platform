#!/usr/bin/env bash
# 每日 02:30 由宿主机 cron 执行：SeaweedFS 数据目录硬链接快照（07 §5.2），保留 30 天。
# SeaweedFS 单节点数据在 compose 卷 sw-data；这里通过临时容器把卷内容 rsync 到 /data/dtp/backup/sw/YYYY-MM-DD/。
# 也可直接对宿主机卷目录执行：DTP_SW_SRC=/var/lib/docker/volumes/dtp_sw-data/_data DTP_SW_HOST_MODE=1
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
DEPLOY_DIR="$(dirname "$SCRIPT_DIR")"
cd "$DEPLOY_DIR"

BACKUP_ROOT="${DTP_BACKUP_DIR:-/data/dtp/backup/sw}"
RETAIN_DAYS="${DTP_BACKUP_RETAIN_DAYS:-30}"
today="$(date +%F)"
target="$BACKUP_ROOT/$today"
prev="$(ls -1d "$BACKUP_ROOT"/????-??-?? 2>/dev/null | sort | tail -1 || true)"
mkdir -p "$target"

if [[ "${DTP_SW_HOST_MODE:-0}" == "1" && -n "${DTP_SW_SRC:-}" ]]; then
  if [[ -n "$prev" && "$prev" != "$target" ]]; then
    rsync -a --delete --link-dest="$prev" "$DTP_SW_SRC/" "$target/"
  else
    rsync -a --delete "$DTP_SW_SRC/" "$target/"
  fi
else
  # 通过 busybox/alpine 临时容器读取 compose 卷 dtp_sw-data（只读）并同步到宿主机备份目录
  link_opt=()
  [[ -n "$prev" && "$prev" != "$target" ]] && link_opt=(--link-dest="/backup/$(basename "$prev")")
  docker run --rm \
    -v dtp_sw-data:/src:ro \
    -v "$BACKUP_ROOT:/backup" \
    alpine:3.20 sh -c "apk add --no-cache rsync >/dev/null && mkdir -p /backup/$today && rsync -a --delete ${link_opt[*]:-} /src/ /backup/$today/"
fi

echo "[backup-sw] $(date '+%F %T') 已生成快照 $target ($(du -sh "$target" | cut -f1))"
find "$BACKUP_ROOT" -maxdepth 1 -type d -name '????-??-??' -mtime +"$RETAIN_DAYS" -exec rm -rf {} +
