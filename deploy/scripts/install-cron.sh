#!/usr/bin/env bash
# 安装宿主机定时任务（07 §5、§6，公测 P1）：健康检查/告警每 5 分钟、元数据库备份每日 02:00、对象存储（MinIO）快照 02:30、恢复演练每周日 03:00。
# 用法：sudo deploy/scripts/install-cron.sh [/opt/dtp]
set -euo pipefail

if [[ "${EUID:-$(id -u)}" -ne 0 ]]; then
  echo "[cron] 请使用 sudo 运行" >&2
  exit 1
fi

REPO_DIR="${1:-$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)}"
LOG_DIR="/data/dtp/logs"
mkdir -p "$LOG_DIR"

cat > /etc/cron.d/dtp <<CRON
# 数据库训练平台运维定时任务（由 deploy/scripts/install-cron.sh 生成）
SHELL=/bin/bash
PATH=/usr/local/sbin:/usr/local/bin:/usr/sbin:/usr/bin:/sbin:/bin
# 健康检查与告警（失败时写 healthcheck.log，并在设置 DTP_ALERT_WEBHOOK 时外发）
*/5 * * * * root $REPO_DIR/deploy/scripts/healthcheck.sh >> $LOG_DIR/healthcheck.cron.log 2>&1
# 元数据库每日备份（02:00）
0 2 * * * root $REPO_DIR/deploy/scripts/backup-db.sh >> $LOG_DIR/backup.log 2>&1
# 对象存储硬链接快照（02:30）
30 2 * * * root $REPO_DIR/deploy/scripts/backup-minio.sh >> $LOG_DIR/backup-minio.log 2>&1
# 备份恢复演练（每周日 03:00，恢复到临时库校验后删除）
0 3 * * 0 root $REPO_DIR/deploy/scripts/restore-drill.sh >> $LOG_DIR/restore-drill.log 2>&1
# 异地备份同步（每日 03:30，未配置 DTP_OFFSITE_TARGET 时自动跳过）
30 3 * * * root $REPO_DIR/deploy/scripts/backup-offsite.sh >> $LOG_DIR/backup-offsite.log 2>&1
CRON
chmod 644 /etc/cron.d/dtp
echo "[cron] 已写入 /etc/cron.d/dtp（REPO_DIR=$REPO_DIR）；确认 cron 服务运行：systemctl status cron"
