#!/usr/bin/env bash
# 内置实验包内容校准（公测 P1）：以管理员身份对已发布内置任务逐个创建尝试，自动执行参考解答（files/solution/answer.sql 或拓扑动作），
# 验证完成度能达到 100%。不修改任务包；需要平台已运行且内置包已导入/发布。
# 环境变量：API_BASE（默认 https://127.0.0.1，本地可设 http://127.0.0.1:18080）、ADMIN_USER、ADMIN_PASSWORD、
#   ONLY_SLUGS（逗号分隔，只校准指定 slug）、READY_TIMEOUT_SECONDS（默认 240）、SOLVE_TIMEOUT_SECONDS（默认 240）、INSECURE（默认 1，curl -k）
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO_DIR="$(dirname "$(dirname "$SCRIPT_DIR")")"
TASKS_DIR="$REPO_DIR/tasks"
API_BASE="${API_BASE:-https://127.0.0.1}"
ADMIN_USER="${ADMIN_USER:-admin}"
ADMIN_PASSWORD="${ADMIN_PASSWORD:?请设置 ADMIN_PASSWORD（管理员账号密码）}"
READY_TIMEOUT_SECONDS="${READY_TIMEOUT_SECONDS:-240}"
SOLVE_TIMEOUT_SECONDS="${SOLVE_TIMEOUT_SECONDS:-240}"
ONLY_SLUGS="${ONLY_SLUGS:-}"
CURL=(curl -fsS --max-time 60)
[[ "${INSECURE:-1}" == "1" ]] && CURL+=(-k)

TOKEN="$("${CURL[@]}" -X POST "$API_BASE/api/v1/auth/login" -H 'Content-Type: application/json' \
  -d "{\"username\":\"$ADMIN_USER\",\"password\":\"$ADMIN_PASSWORD\"}" | python3 -c 'import sys,json; print(json.load(sys.stdin)["accessToken"])')"
AUTH=(-H "Authorization: Bearer $TOKEN")

api_get() { "${CURL[@]}" "${AUTH[@]}" "$API_BASE$1"; }
api_post() {
  local body="${2:-}"
  [[ -z "$body" ]] && body='{}'
  "${CURL[@]}" -X POST "${AUTH[@]}" -H 'Content-Type: application/json' -d "$body" "$API_BASE$1"
}

get_attempt_state() {
  api_get "/api/v1/attempts/$1/progress" 2>/dev/null | python3 -c '
import sys,json
try:
    d=json.load(sys.stdin)
except Exception:
    print("|0|0"); raise SystemExit
st=str(d.get("status",""))
comp=d.get("completion",0)
cps=d.get("checkpoints",[])
print(f"{st}|{comp}|{len(cps)}")'
}

strategy_for() {
  local slug="$1"
  case "$slug" in
    backup-*) echo "terminal:backup-restore" ;;
    ops-disk-full) echo "terminal:disk-full" ;;
    rep-diverged-data|rep-skipped-tx) echo "rebuild" ;;
    rep-master-crash) echo "start:master" ;;
    ops-service-stopped) echo "start:primary" ;;
    rep-lag|rep-sql-thread-stopped) echo "sql:replica" ;;
    mig-*) echo "sql:target" ;;
    *) echo "sql:primary" ;;
  esac
}

solve_once() {
  local slug="$1" aid="$2" strategy="$3"
  case "$strategy" in
    sql:*)
      local role="${strategy#sql:}"
      local sql_file="$TASKS_DIR/$slug/1.0.0/files/solution/answer.sql"
      if [[ -f "$sql_file" ]]; then
        python3 - "$sql_file" "$role" <<'PY' | "${CURL[@]}" -X POST "${AUTH[@]}" -H 'Content-Type: application/json' -d @- "$API_BASE/api/v1/attempts/$aid/sql" >/dev/null || true
import json,sys
print(json.dumps({"role": sys.argv[2], "sql": open(sys.argv[1]).read()}))
PY
      fi
      ;;
    rebuild)
      api_post "/api/v1/attempts/$aid/rebuild-replica" '{}' >/dev/null || true
      ;;
    start:*)
      local role="${strategy#start:}"
      api_post "/api/v1/attempts/$aid/containers/$role/start" '{}' >/dev/null || true
      ;;
    terminal:*)
      # 通过终端 WebSocket 以容器内 shell 执行恢复命令（备份恢复 / 清理占满磁盘文件）
      local kind="${strategy#terminal:}"
      local role="primary"
      local term_cmd
      case "$kind" in
        backup-restore)
          term_cmd='mysql -uroot -p"$MYSQL_ROOT_PASSWORD" training < /workspace/backup/database.sql && echo __DTP_TERM_OK__ || echo __DTP_TERM_FAIL__'
          ;;
        disk-full)
          term_cmd='rm -f /var/lib/mysql-data/.dtp-diskfill.bin && echo __DTP_TERM_OK__ || echo __DTP_TERM_FAIL__'
          ;;
        *)
          echo "[calibrate] 未知终端策略：$kind" >&2; return 1 ;;
      esac
      local ticket_json ticket role_out ws_base
      ticket_json="$(api_post "/api/v1/attempts/$aid/terminal-ticket" "{\"role\":\"$role\"}")"
      ticket="$(printf '%s' "$ticket_json" | python3 -c 'import sys,json; print(json.load(sys.stdin).get("ticket",""))')"
      role_out="$(printf '%s' "$ticket_json" | python3 -c 'import sys,json; print(json.load(sys.stdin).get("role","primary"))')"
      if [[ -z "$ticket" ]]; then echo "[calibrate] 终端 ticket 获取失败" >&2; return 1; fi
      ws_base="${API_BASE/https:/wss:}"
      ws_base="${ws_base/http:/ws:}"
      DTP_WS_BASE="$ws_base" DTP_TICKET="$ticket" DTP_ROLE="$role_out" DTP_TERM_CMD="$term_cmd" \
        NODE_TLS_REJECT_UNAUTHORIZED=0 node - <<'JS' >/dev/null 2>&1 || true
const url = `${process.env.DTP_WS_BASE}/terminal/ws?ticket=${encodeURIComponent(process.env.DTP_TICKET)}&role=${encodeURIComponent(process.env.DTP_ROLE)}`;
const ws = new WebSocket(url);
let out = '';
let done = false;
const finish = () => { if (done) return; done = true; try { ws.close(); } catch {} };
const timer = setTimeout(finish, 45000);
ws.onmessage = (ev) => {
  out += String(ev.data);
  if (out.includes('__DTP_TERM_OK__') || out.includes('__DTP_TERM_FAIL__')) {
    clearTimeout(timer);
    finish();
  }
};
ws.onopen = () => {
  ws.send(process.env.DTP_TERM_CMD + '\n');
  setTimeout(finish, 30000);
};
ws.onerror = () => { clearTimeout(timer); finish(); };
ws.onclose = () => { clearTimeout(timer); };
JS
      ;;
    wait) ;;
    manual) ;;
  esac
}

is_selected() {
  local slug="$1"
  [[ -z "$ONLY_SLUGS" ]] && return 0
  [[ ",$ONLY_SLUGS," == *",$slug,"* ]]
}

pass=0; fail=0; manual=0; failed_slugs=()
for task_dir in "$TASKS_DIR"/*; do
  slug="$(basename "$task_dir")"
  is_selected "$slug" || continue
  strategy="$(strategy_for "$slug")"
  if [[ "$strategy" == "manual" ]]; then
    echo "[calibrate] $slug: 需终端/容器内人工操作，跳过自动校准（MANUAL）"
    manual=$((manual+1)); continue
  fi
  echo "[calibrate] $slug: 创建尝试（策略 $strategy）"
  aid="$(api_post "/api/v1/attempts" "{\"taskSlug\":\"$slug\"}" | python3 -c 'import sys,json; print(json.load(sys.stdin).get("attemptId",""))')"
  if [[ -z "$aid" ]]; then
    echo "[calibrate] $slug: 创建尝试失败" >&2; fail=$((fail+1)); failed_slugs+=("$slug"); continue
  fi
  state=""; deadline=$(( $(date +%s) + READY_TIMEOUT_SECONDS ))
  while [[ $(date +%s) -lt $deadline ]]; do
    state="$(get_attempt_state "$aid")"; st="${state%%|*}"
    case "$st" in
      ready|active) break ;;
      failed|expired|cancelled) break ;;
    esac
    sleep 3
  done
  st="${state%%|*}"
  if [[ "$st" != "ready" && "$st" != "active" ]]; then
    echo "[calibrate] $slug: 尝试未就绪（状态 $st）" >&2; fail=$((fail+1)); failed_slugs+=("$slug")
    api_post "/api/v1/attempts/$aid/end" '{}' >/dev/null 2>&1 || true; continue
  fi
  solved=0; deadline=$(( $(date +%s) + SOLVE_TIMEOUT_SECONDS ))
  next_solve=0
  while [[ $(date +%s) -lt $deadline ]]; do
    state="$(get_attempt_state "$aid")"; st="${state%%|*}"; rest="${state#*|}"; comp="${rest%%|*}"
    if [[ "$st" == "completed" ]] || python3 -c "import sys; sys.exit(0 if float('$comp' or 0)>=100 else 1)"; then
      solved=1; break
    fi
    if [[ "$st" == "failed" || "$st" == "cancelled" || "$st" == "expired" ]]; then break; fi
    now=$(date +%s)
    if [[ $now -ge $next_solve ]]; then
      solve_once "$slug" "$aid" "$strategy"
      api_post "/api/v1/attempts/$aid/check" '{}' >/dev/null || true
      next_solve=$(( now + 20 ))
    fi
    sleep 3
  done
  if [[ $solved -eq 1 ]]; then
    echo "[calibrate] $slug: PASS 完成度 100%（attempt $aid）"; pass=$((pass+1))
  else
    echo "[calibrate] $slug: FAIL 未达到 100%（最后状态 ${st} 完成度 ${comp:-?}，attempt $aid）" >&2
    fail=$((fail+1)); failed_slugs+=("$slug")
  fi
  api_post "/api/v1/attempts/$aid/end" '{}' >/dev/null 2>&1 || true
  sleep 2
done

echo "[calibrate] 结果：PASS=$pass FAIL=$fail MANUAL=$manual"
if [[ $fail -ne 0 ]]; then
  echo "[calibrate] 未通过：${failed_slugs[*]}" >&2
  exit 1
fi
