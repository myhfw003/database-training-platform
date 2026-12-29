#!/usr/bin/env bash
# 初始化平台：等待 API 健康 → 执行 EF Core 迁移 → 打印 schema 版本（07 §2.3）
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
DEPLOY_DIR="$(dirname "$SCRIPT_DIR")"
cd "$DEPLOY_DIR"

if [[ ! -f .env ]]; then
  echo "[init] 缺少 .env，请先 cp .env.example .env 并填写" >&2
  exit 1
fi

COMPOSE=(docker compose)

wait_http() {
  local url="$1" name="$2"
  for i in $(seq 1 60); do
    if curl -fsS --max-time 3 "$url" >/dev/null 2>&1; then
      echo "[init] $name 就绪"
      return 0
    fi
    sleep 2
  done
  echo "[init] 等待 $name 超时：$url" >&2
  return 1
}

echo "[init] 等待 API /healthz"
wait_http "http://127.0.0.1/healthz" "nginx->api"

echo "[init] 执行数据库迁移"
"${COMPOSE[@]}" run --rm api migrate

echo "[init] 当前 schema 版本"
curl -fsSk --max-time 5 "https://127.0.0.1/api/v1/schema"
echo

REPO_DIR="$(dirname "$DEPLOY_DIR")"
if [[ -d "$REPO_DIR/tasks" ]]; then
  echo "[init] 导入内置任务包"
  "$SCRIPT_DIR/import-builtin-tasks.sh"
fi

echo "[init] 完成（已执行迁移、写入场景/案例种子并导入内置任务包；管理员由 .env 的 BOOTSTRAP_ADMIN_* 首次初始化）"
