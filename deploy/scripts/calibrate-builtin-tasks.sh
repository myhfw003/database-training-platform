#!/usr/bin/env bash
# 内置实验包端到端闭环校准（按场景）：以管理员身份对已发布内置任务逐个创建尝试，走完整用户闭环：
#   创建 → 就绪 → 故障注入生效（初始完成度 < 100）→ 免费方向提示可用 → 自动执行参考解答 →
#   完成度 100% / completed → 复盘接口可读 → 沙箱容器与网络清理干净。
# 不修改任务包；需要平台已运行且内置包已导入/发布。
# 环境变量：API_BASE（默认 https://127.0.0.1）、ADMIN_USER、ADMIN_PASSWORD、
#   ONLY_SLUGS（逗号分隔，只校准指定 slug）、READY_TIMEOUT_SECONDS（默认 240）、SOLVE_TIMEOUT_SECONDS（默认 240）、
#   CLEANUP_TIMEOUT_SECONDS（默认 90）、SKIP_CLEANUP_CHECK=1 跳过 docker 清理检查、INSECURE（默认 1，curl -k）
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO_DIR="$(dirname "$(dirname "$SCRIPT_DIR")")"
TASKS_DIR="$REPO_DIR/tasks"
API_BASE="${API_BASE:-https://127.0.0.1}"
ADMIN_USER="${ADMIN_USER:-admin}"
ADMIN_PASSWORD="${ADMIN_PASSWORD:?请设置 ADMIN_PASSWORD（管理员账号密码）}"
READY_TIMEOUT_SECONDS="${READY_TIMEOUT_SECONDS:-240}"
SOLVE_TIMEOUT_SECONDS="${SOLVE_TIMEOUT_SECONDS:-240}"
CLEANUP_TIMEOUT_SECONDS="${CLEANUP_TIMEOUT_SECONDS:-90}"
ONLY_SLUGS="${ONLY_SLUGS:-}"
SKIP_CLEANUP_CHECK="${SKIP_CLEANUP_CHECK:-0}"
CURL=(curl -fsS --max-time 60)
[[ "${INSECURE:-1}" == "1" ]] && CURL+=(-k)

login_token() {
  curl -sS --max-time 30 ${INSECURE_CURL:+-k} -X POST "$API_BASE/api/v1/auth/login" -H 'Content-Type: application/json' \
    -d "{\"username\":\"$ADMIN_USER\",\"password\":\"$ADMIN_PASSWORD\"}" \
    | python3 -c 'import sys,json; print(json.load(sys.stdin)["accessToken"])'
}
INSECURE_CURL=""
[[ "${INSECURE:-1}" == "1" ]] && INSECURE_CURL="-k"
TOKEN="$(login_token)"
AUTH=(-H "Authorization: Bearer $TOKEN")

# 访问令牌有效期 30 分钟；全量校准耗时可能超过，遇到 401 自动重新登录并重试一次
api_call() {
  local method="$1" path="$2" body="${3:-}"
  [[ -z "$body" ]] && body='{}'
  local code
  if [[ "$method" == "GET" ]]; then
    code="$(curl -sS --max-time 60 ${INSECURE_CURL} -o /dev/stdout -w '\n%{http_code}' "${AUTH[@]}" "$API_BASE$path")" || true
  else
    code="$(curl -sS --max-time 60 ${INSECURE_CURL} -X "$method" "${AUTH[@]}" -H 'Content-Type: application/json' -d "$body" -w '\n%{http_code}' "$API_BASE$path")" || true
  fi
  local http="${code##*$'\n'}" payload="${code%$'\n'*}"
  if [[ "$http" == "401" ]]; then
    TOKEN="$(login_token)"
    AUTH=(-H "Authorization: Bearer $TOKEN")
    if [[ "$method" == "GET" ]]; then
      code="$(curl -sS --max-time 60 ${INSECURE_CURL} -o /dev/stdout -w '\n%{http_code}' "${AUTH[@]}" "$API_BASE$path")" || true
    else
      code="$(curl -sS --max-time 60 ${INSECURE_CURL} -X "$method" "${AUTH[@]}" -H 'Content-Type: application/json' -d "$body" -w '\n%{http_code}' "$API_BASE$path")" || true
    fi
    http="${code##*$'\n'}"
    payload="${code%$'\n'*}"
  fi
  printf '%s' "$payload"
  [[ "$http" =~ ^[0-9]+$ && "$http" -ge 200 && "$http" -lt 300 ]] || return 22
}
api_get() { api_call GET "$1"; }
api_post() { api_call POST "$1" "${2:-}"; }

scenario_for() {
  local slug="$1"
  case "$slug" in
    pg-*) slug="${slug#pg-}" ;;
  esac
  case "$slug" in
    backup-*) echo "backup" ;;
    er-*) echo "design" ;;
    mig-*) echo "migrate" ;;
    perf-*|ops-*) echo "perf" ;;
    rep-*) echo "replication" ;;
    sec-*) echo "security" ;;
    seed-*) echo "seed" ;;
    *) echo "unknown" ;;
  esac
}

get_attempt_state() {
  local out
  out="$(api_get "/api/v1/attempts/$1/progress" 2>/dev/null || true)"
  printf '%s' "$out" | python3 -c '
import sys,json
try:
    d=json.load(sys.stdin)
except Exception:
    print("||0||0|none"); raise SystemExit
st=str(d.get("status",""))
comp=d.get("completion",0)
cps=d.get("checkpoints",[])
done=sum(1 for c in cps if str(c.get("status","")).lower() in ("met","passed"))
hparams=[c for c in cps if isinstance(c.get("hintLevels"),dict) and c["hintLevels"].get("direction")]
first_hint=""
for c in hparams:
    cst="met" if str(c.get("status","")).lower() in ("met","passed") else "unmet"
    if cst=="unmet":
        first_hint=c.get("id",""); break
if not first_hint and hparams:
    first_hint=hparams[0].get("id","")
hp=d.get("hintPenalty",0)
print(f"{st}|{comp}|{len(cps)}|{done}|{first_hint}|{hp}")'
}

strategy_for() {
  local slug="$1"
  case "$slug" in
    pg-backup-*) echo "terminal:pg-backup-restore" ;;
    pg-ops-disk-full) echo "terminal:pg-disk-full" ;;
    pg-rep-diverged-data) echo "rebuild" ;;
    pg-rep-master-crash) echo "start:primary" ;;
    pg-rep-lag|pg-rep-sql-thread-stopped) echo "sql:standby" ;;
    pg-ops-service-stopped) echo "start:primary" ;;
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
        pg-backup-restore)
          term_cmd='PGPASSWORD="$POSTGRES_PASSWORD" psql -h 127.0.0.1 -U postgres -d training -c "DROP TABLE IF EXISTS orders;" >/dev/null && PGPASSWORD="$POSTGRES_PASSWORD" psql -h 127.0.0.1 -U postgres -d training -f /workspace/backup/database.sql >/dev/null && echo __DTP_TERM_OK__ || echo __DTP_TERM_FAIL__'
          ;;
        pg-disk-full)
          term_cmd='rm -f /var/lib/postgresql/data-layer/.dtp-diskfill.bin && echo __DTP_TERM_OK__ || echo __DTP_TERM_FAIL__'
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

# 清理管理员遗留的进行中尝试（上次中断残留），避免 attempt_in_progress
cleanup_active_attempts() {
  local list
  list="$(api_get "/api/v1/attempts?limit=50" 2>/dev/null || true)"
  [[ -z "$list" ]] && return 0
  local ids
  ids="$(printf '%s' "$list" | python3 -c '
import sys,json
try: rows=json.load(sys.stdin)
except Exception: rows=[]
for r in rows:
    if r.get("status") in ("queued","ready","active"):
        print(r.get("id"))
')"
  for id in $ids; do
    echo "[calibrate] 清理遗留尝试 $id"
    api_post "/api/v1/attempts/$id/end" '{}' >/dev/null 2>&1 || true
  done
  # provisioning 的等就绪后再结束
  local prov
  prov="$(printf '%s' "$list" | python3 -c '
import sys,json
try: rows=json.load(sys.stdin)
except Exception: rows=[]
for r in rows:
    if r.get("status")=="provisioning": print(r.get("id"))
')"
  for id in $prov; do
    for _ in $(seq 1 30); do
      st="$(get_attempt_state "$id" | cut -d'|' -f1)"
      case "$st" in ready|active) api_post "/api/v1/attempts/$id/end" '{}' >/dev/null 2>&1 || true; break ;; failed|cancelled|expired|completed) break ;; esac
      sleep 3
    done
  done
}

hint_probe() {
  local aid="$1" cp="$2"
  [[ -z "$cp" ]] && { echo "none"; return 0; }
  { api_post "/api/v1/attempts/$aid/hints/$cp?level=direction" '{}' 2>/dev/null || true; } | python3 -c '
import sys,json
try: d=json.load(sys.stdin)
except Exception: print("ERR"); raise SystemExit
ok = bool(d.get("hint")) and d.get("penaltyApplied") is False
print("OK" if ok else "ERR:"+json.dumps(d,ensure_ascii=False)[:120])'
}

check_cleanup() {
  local aid="$1"
  [[ "$SKIP_CLEANUP_CHECK" == "1" ]] && { echo "skipped"; return 0; }
  command -v docker >/dev/null 2>&1 || { echo "no-docker"; return 0; }
  local deadline=$(( $(date +%s) + CLEANUP_TIMEOUT_SECONDS ))
  while [[ $(date +%s) -lt $deadline ]]; do
    local c n
    c="$(docker ps -a --filter "name=dtp-a${aid}-" -q 2>/dev/null | wc -l)"
    n="$(docker network ls --filter "name=dtp-net-a${aid}" -q 2>/dev/null | wc -l)"
    if [[ "$c" -eq 0 && "$n" -eq 0 ]]; then echo "clean"; return 0; fi
    sleep 2
  done
  echo "leaked(c=$(docker ps -a --filter "name=dtp-a${aid}-" -q 2>/dev/null | wc -l),n=$(docker network ls --filter "name=dtp-net-a${aid}" -q 2>/dev/null | wc -l))"
  return 0
}

is_selected() {
  local slug="$1"
  [[ -z "$ONLY_SLUGS" ]] && return 0
  [[ ",$ONLY_SLUGS," == *",$slug,"* ]]
}

cleanup_active_attempts

pass=0; fail=0; manual=0; failed_slugs=()
declare -A SC_PASS SC_FAIL
for task_dir in "$TASKS_DIR"/*; do
  [[ -d "$task_dir" ]] || continue
  slug="$(basename "$task_dir")"
  [[ -f "$task_dir/1.0.0/task.yaml" ]] || continue
  is_selected "$slug" || continue
  scenario="$(scenario_for "$slug")"
  strategy="$(strategy_for "$slug")"
  if [[ "$strategy" == "manual" ]]; then
    echo "[calibrate] $slug: 需终端/容器内人工操作，跳过自动校准（MANUAL）"
    manual=$((manual+1)); continue
  fi
  echo "[calibrate] $slug: 创建尝试（场景 $scenario，策略 $strategy）"
  aid="$(api_post "/api/v1/attempts" "{\"taskSlug\":\"$slug\"}" | python3 -c 'import sys,json; print(json.load(sys.stdin).get("attemptId",""))')"
  if [[ -z "$aid" ]]; then
    echo "[calibrate] $slug: 创建尝试失败" >&2; fail=$((fail+1)); failed_slugs+=("$slug"); SC_FAIL[$scenario]=$(( ${SC_FAIL[$scenario]:-0} + 1 )); continue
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
    echo "[calibrate] $slug: 尝试未就绪（状态 $st）" >&2; fail=$((fail+1)); failed_slugs+=("$slug"); SC_FAIL[$scenario]=$(( ${SC_FAIL[$scenario]:-0} + 1 ))
    api_post "/api/v1/attempts/$aid/end" '{}' >/dev/null 2>&1 || true; continue
  fi

  # 初始检查点 + 故障注入生效校验（必须先触发一次判定，再读完成度）
  api_post "/api/v1/attempts/$aid/check" '{}' >/dev/null 2>&1 || true
  sleep 6
  state="$(get_attempt_state "$aid")"
  IFS='|' read -r st0 comp0 cps0 done0 hint_cp penalty0 <<< "$state"
  fault_ok="yes"
  if python3 -c "import sys; sys.exit(0 if float('${comp0:-0}' or 0) >= 100 else 1)"; then
    fault_ok="no(初始已完成 ${comp0}%)"
  fi
  hint_res="$(hint_probe "$aid" "$hint_cp")"

  solved=0; deadline=$(( $(date +%s) + SOLVE_TIMEOUT_SECONDS ))
  next_solve=0; st="$st0"; comp="$comp0"
  while [[ $(date +%s) -lt $deadline ]]; do
    state="$(get_attempt_state "$aid")"; st="${state%%|*}"; rest="${state#*|}"; comp="${rest%%|*}"
    if [[ "$st" == "completed" ]] || python3 -c "import sys; sys.exit(0 if float('${comp:-0}' or 0)>=100 else 1)"; then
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

  review_res="none"
  if [[ $solved -eq 1 ]]; then
    review_res="$({ api_get "/api/v1/attempts/$aid/review" 2>/dev/null || true; } | python3 -c '
import sys,json
try: d=json.load(sys.stdin)
except Exception: print("ERR"); raise SystemExit
rv=d.get("review") or {}
body=(rv.get("summary") or "")+(rv.get("reference") or "")
print("OK" if body.strip() else "EMPTY")' 2>/dev/null || echo "ERR")"
  else
    # 未通过：先结束尝试释放沙箱，再做清理检查
    api_post "/api/v1/attempts/$aid/end" '{}' >/dev/null 2>&1 || true
  fi
  cleanup_res="$(check_cleanup "$aid")"

  if [[ $solved -eq 1 && "$fault_ok" == "yes" && "$hint_res" == "OK" && "$review_res" == "OK" && ( "$cleanup_res" == "clean" || "$cleanup_res" == "skipped" || "$cleanup_res" == "no-docker" ) ]]; then
    echo "[calibrate] $slug: PASS 完成度 100%（attempt $aid，故障注入生效，方向提示可用，复盘可读，清理 $cleanup_res）"
    pass=$((pass+1)); SC_PASS[$scenario]=$(( ${SC_PASS[$scenario]:-0} + 1 ))
  else
    echo "[calibrate] $slug: FAIL（attempt $aid，最终状态 ${st} 完成度 ${comp:-?}，故障注入 $fault_ok，方向提示 $hint_res，复盘 $review_res，清理 $cleanup_res）" >&2
    fail=$((fail+1)); failed_slugs+=("$slug"); SC_FAIL[$scenario]=$(( ${SC_FAIL[$scenario]:-0} + 1 ))
  fi
  api_post "/api/v1/attempts/$aid/end" '{}' >/dev/null 2>&1 || true
  sleep 2
done

echo "[calibrate] 分场景汇总："
for sc in backup design migrate perf replication security seed; do
  p="${SC_PASS[$sc]:-0}"; f="${SC_FAIL[$sc]:-0}"
  [[ $((p+f)) -eq 0 ]] && continue
  echo "  $sc: PASS=$p FAIL=$f"
done
echo "[calibrate] 结果：PASS=$pass FAIL=$fail MANUAL=$manual"
if [[ $fail -ne 0 ]]; then
  echo "[calibrate] 未通过：${failed_slugs[*]}" >&2
  exit 1
fi
