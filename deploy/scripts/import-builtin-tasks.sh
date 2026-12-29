#!/usr/bin/env bash
# 导入仓库 tasks/ 下的内置任务包（08 M8、04 §2.2）：打包→静态校验→以内置作者发布
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
DEPLOY_DIR="$(dirname "$SCRIPT_DIR")"
REPO_DIR="$(dirname "$DEPLOY_DIR")"
cd "$DEPLOY_DIR"

if [[ ! -f .env ]]; then
  echo "[import] 缺少 .env，请先 cp .env.example .env 并填写" >&2
  exit 1
fi

if [[ ! -d "$REPO_DIR/tasks" ]]; then
  echo "[import] 未找到 $REPO_DIR/tasks 目录" >&2
  exit 1
fi

echo "[import] 导入内置任务包"
docker compose run --rm -v "$REPO_DIR/tasks:/tasks:ro" api import-builtin-tasks /tasks
echo "[import] 完成"
