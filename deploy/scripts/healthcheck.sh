#!/usr/bin/env bash
# 宿主机 cron 每 5 分钟运行：检查 API / Worker 健康端点与磁盘使用率（07 §6）
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
DEPLOY_DIR="$(dirname "$SCRIPT_DIR")"
cd "$DEPLOY_DIR"

# 从 deploy/.env 读取 DTP_ALERT_WEBHOOK 等运维配置（不覆盖调用方已显式传入的环境变量）
if [[ -f .env ]]; then
  while IFS='=' read -r key value; do
    if [[ "$key" =~ ^(DTP_[A-Z0-9_]+)$ && -z "${!key:-}" ]]; then
      export "$key=$value"
    fi
  done < .env
fi

LOG_FILE="${DTP_HEALTH_LOG:-/data/dtp/logs/healthcheck.log}"
DATA_DIR="${DTP_DATA_DIR:-/data/dtp}"
THRESHOLD="${DTP_DISK_THRESHOLD:-85}"
mkdir -p "$(dirname "$LOG_FILE")"

ts="$(date '+%F %T')"
failed=0

log() { echo "$ts $*" | tee -a "$LOG_FILE"; }

# API（经 nginx 入口）
if api_body="$(curl -fsS --max-time 5 http://127.0.0.1/healthz 2>&1)"; then
  log "api ok $(printf '%s' "$api_body" | tr -d '\n' | cut -c1-200)"
else
  log "api UNHEALTHY: $api_body"
  failed=1
fi

# Worker（仅内部网络可达，经 compose 查询容器健康状态）
if command -v docker >/dev/null 2>&1; then
  worker_id="$(docker compose ps -q worker 2>/dev/null || true)"
  if [[ -n "$worker_id" ]]; then
    worker_health="$(docker inspect --format '{{if .State.Health}}{{.State.Health.Status}}{{else}}{{.State.Status}}{{end}}' "$worker_id" 2>/dev/null || echo unknown)"
    if [[ "$worker_health" == "healthy" ]]; then
      log "worker ok"
    else
      log "worker UNHEALTHY: $worker_health"
      failed=1
    fi
  else
    log "worker 容器未运行"
    failed=1
  fi
fi

# 磁盘使用率
if [[ -d "$DATA_DIR" ]]; then
  usage="$(df -P "$DATA_DIR" | awk 'NR==2 {gsub(/%/,"",$5); print $5}')"
  if [[ -n "$usage" && "$usage" -ge "$THRESHOLD" ]]; then
    log "disk ALERT: $DATA_DIR 使用率 ${usage}% >= ${THRESHOLD}%"
    failed=1
  else
    log "disk ok: ${usage}%"
  fi
fi

# 告警外发（可选）：设置 DTP_ALERT_WEBHOOK 后，失败时 POST JSON（可接企业微信/钉钉机器人中转或自建告警网关）
if [[ "$failed" -ne 0 && -n "${DTP_ALERT_WEBHOOK:-}" ]]; then
  payload="$(printf '{"source":"dtp-healthcheck","host":"%s","time":"%s","message":"DTP 健康检查失败，详见 %s"}' "$(hostname)" "$ts" "$LOG_FILE")"
  if curl -fsS --max-time 5 -X POST -H 'Content-Type: application/json' -d "$payload" "$DTP_ALERT_WEBHOOK" >/dev/null 2>&1; then
    log "alert sent to webhook"
  else
    log "alert webhook failed: $DTP_ALERT_WEBHOOK"
  fi
fi

exit "$failed"
