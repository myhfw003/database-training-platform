#!/usr/bin/env bash
# 内置实验包试运行门禁（08 M5/M8）：以管理员身份逐个上传→试运行→等待 100%→发布。
# 需在平台已启动且 tasks 未导入（或版本未占用）的环境中执行；环境变量：
#   API_BASE（默认 https://127.0.0.1）、ADMIN_USER、ADMIN_PASSWORD、TRIAL_TIMEOUT_SECONDS（默认 900）
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO_DIR="$(dirname "$(dirname "$SCRIPT_DIR")")"
TASKS_DIR="$REPO_DIR/tasks"
API_BASE="${API_BASE:-https://127.0.0.1}"
ADMIN_USER="${ADMIN_USER:-admin}"
ADMIN_PASSWORD="${ADMIN_PASSWORD:?请设置 ADMIN_PASSWORD（管理员账号密码）}"
TRIAL_TIMEOUT_SECONDS="${TRIAL_TIMEOUT_SECONDS:-900}"

declare -A SCENARIO=(
  [er-order-design]=design [er-normalize-3nf]=design
  [seed-bulk-insert]=seed
  [backup-delete-no-where]=backup [backup-drop-table]=backup [backup-wrong-condition]=backup [backup-update-no-where]=backup
  [perf-slow-query]=perf [perf-index-choice]=perf
  [sec-least-privilege]=security
  [mig-charset]=migrate [mig-pk-conflict]=migrate [mig-drop-rows]=migrate [mig-timezone]=migrate
  [rep-sql-thread-stopped]=replication [rep-lag]=replication [rep-skipped-tx]=replication [rep-diverged-data]=replication [rep-master-crash]=replication
  [ops-service-stopped]=perf [ops-connection-exhausted]=perf [ops-disk-full]=perf
  [pg-er-order-design]=design [pg-er-normalize-3nf]=design
  [pg-seed-bulk-insert]=seed
  [pg-backup-delete-no-where]=backup [pg-backup-drop-table]=backup [pg-backup-wrong-condition]=backup [pg-backup-update-no-where]=backup
  [pg-perf-slow-query]=perf [pg-perf-index-choice]=perf
  [pg-sec-least-privilege]=security
  [pg-rep-sql-thread-stopped]=replication [pg-rep-lag]=replication [pg-rep-diverged-data]=replication [pg-rep-master-crash]=replication
  [pg-ops-service-stopped]=perf [pg-ops-connection-exhausted]=perf [pg-ops-disk-full]=perf
)

echo "[verify] 登录管理员 $ADMIN_USER"
TOKEN=$(curl -fsSk -X POST "$API_BASE/api/v1/auth/login" -H 'Content-Type: application/json' \
  -d "{\"username\":\"$ADMIN_USER\",\"password\":\"$ADMIN_PASSWORD\"}" | python3 -c 'import sys,json; print(json.load(sys.stdin)["accessToken"])')
AUTH=(-H "Authorization: Bearer $TOKEN")

fail=0
for task_dir in "$TASKS_DIR"/*; do
  slug=$(basename "$task_dir")
  for ver_dir in "$task_dir"/*; do
    version=$(basename "$ver_dir")
    scenario="${SCENARIO[$slug]:-}"
    if [[ -z "$scenario" ]]; then
      echo "[verify] $slug: 未登记场景，跳过" >&2; fail=1; continue
    fi
    tmp=$(mktemp -d)
    zip_path="$tmp/$slug-$version.zip"
    (cd "$ver_dir" && zip -qr "$zip_path" .)
    echo "[verify] $slug@$version 上传（场景 $scenario）"
    code=$(curl -sSk -o "$tmp/upload.json" -w '%{http_code}' -X POST "$API_BASE/api/v1/packages" \
      "${AUTH[@]}" -F "package=@$zip_path" -F "scenario=$scenario")
    if [[ "$code" != "201" ]]; then
      echo "[verify] $slug@$version 上传失败 HTTP $code: $(cat "$tmp/upload.json")" >&2; fail=1; rm -rf "$tmp"; continue
    fi
    attempts=$(curl -fsSk -X POST "$API_BASE/api/v1/packages/$slug/versions/$version/trial-run" "${AUTH[@]}" -H 'Content-Type: application/json' -d '{}' \
      | python3 -c 'import sys,json; print(json.load(sys.stdin)["attemptId"])')
    echo "[verify] $slug@$version 试运行 attempt=$attempts，等待完成度 100%"
    deadline=$(( $(date +%s) + TRIAL_TIMEOUT_SECONDS ))
    passed=0
    while [[ $(date +%s) -lt $deadline ]]; do
      body=$(curl -fsSk "$API_BASE/api/v1/packages/$slug/versions/$version/trial" "${AUTH[@]}")
      state=$(echo "$body" | python3 -c 'import sys,json; d=json.load(sys.stdin); a=d.get("attempt") or {}; print(f"{a.get(\"status\",\"\")}|{a.get(\"completion\",0)}|{bool(d.get(\"trialPassedAt\"))}")')
      st=${state%%|*}; rest=${state#*|}; comp=${rest%%|*}; tp=${rest##*|}
      if [[ "$tp" == "True" ]] || ([[ "$st" == "completed" ]] && python3 -c "import sys; sys.exit(0 if float('$comp')>=100 else 1)"); then
        passed=1; break
      fi
      if [[ "$st" == "failed" || "$st" == "cancelled" || "$st" == "expired" ]]; then
        echo "[verify] $slug@$version 试运行终止于状态 $st（完成度 $comp）" >&2; break
      fi
      sleep 5
    done
    if [[ $passed -ne 1 ]]; then
      echo "[verify] $slug@$version 未通过试运行门禁" >&2; fail=1; rm -rf "$tmp"; continue
    fi
    # 公测起上传版本需管理员审核后才能发布；脚本以管理员身份执行，试运行通过后直接审核
    curl -fsSk -o /dev/null -X POST "$API_BASE/api/v1/admin/packages/$slug/versions/$version/approve" "${AUTH[@]}" -H 'Content-Type: application/json' -d '{}'
    code=$(curl -sSk -o "$tmp/publish.json" -w '%{http_code}' -X POST "$API_BASE/api/v1/packages/$slug/versions/$version/publish" "${AUTH[@]}" -H 'Content-Type: application/json' -d '{}')
    if [[ "$code" != "200" ]]; then
      echo "[verify] $slug@$version 发布失败 HTTP $code: $(cat "$tmp/publish.json")" >&2; fail=1
    else
      echo "[verify] $slug@$version 试运行 100% 并已发布"
    fi
    rm -rf "$tmp"
  done
done

if [[ $fail -ne 0 ]]; then
  echo "[verify] 存在未通过门禁的实验包" >&2
  exit 1
fi
echo "[verify] 全部内置实验包通过试运行门禁"
