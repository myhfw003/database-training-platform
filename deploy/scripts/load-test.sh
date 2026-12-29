#!/usr/bin/env bash
# 50 并发冒烟压测（01 §3.1 N-01–N-07，08 M8）。需在真实部署环境执行并记录结果到 tmp/load-test-*.log。
# 依赖：wrk（读接口压测）与 jq/python3；本脚本只做读接口并发冒烟，N-01/N-05/N-06 需配合管理员与测试账号手工/后续扩展验证。
set -euo pipefail

API_BASE="${API_BASE:-https://127.0.0.1}" # 公测起强制 HTTPS；自签证书下如 wrk 校验失败请先换成 CA 证书或临时指定 http://127.0.0.1
DURATION="${DURATION:-30s}"
# 可选：登录后取得的 access token（目录接口需要登录；未设置时以匿名请求压测，返回 401）
DTP_TOKEN="${DTP_TOKEN:-}"
AUTH_ARGS=()
[[ -n "$DTP_TOKEN" ]] && AUTH_ARGS=(-H "Authorization: Bearer $DTP_TOKEN")
THREADS="${THREADS:-50}"
CONNECTIONS="${CONNECTIONS:-50}"
OUT_DIR="${OUT_DIR:-/tmp}"
OUT_FILE="$OUT_DIR/load-test-$(date +%Y%m%d-%H%M%S).log"

{
  echo "== load-test $(date -Is) API_BASE=$API_BASE wrk threads=$THREADS connections=$CONNECTIONS duration=$DURATION =="
  if ! command -v wrk >/dev/null 2>&1; then
    echo "未安装 wrk，请先安装（apt install wrk）后重试" >&2
    echo "降级方案：ab -n 5000 -c 50 $API_BASE/api/v1/scenarios"
    exit 2
  fi
  echo "-- N-04 页面首屏/读接口（/api/v1/scenarios /api/v1/tasks /api/v1/cases）--"
  for path in /api/v1/scenarios /api/v1/tasks /api/v1/cases /api/v1/info; do
    echo "### GET $path"
    wrk -t"$THREADS" -c"$CONNECTIONS" -d"$DURATION" --latency "${AUTH_ARGS[@]}" "$API_BASE$path"
  done
  echo "-- N-01/N-02/N-03/N-05/N-06/N-07 需登录账号后在真实沙箱环境验证，记录人工观测值到本文件 --"
  cat <<'CHECKLIST'
[ ] N-01 50 人同时开始同一 single 实验，全部就绪时间 ≤ 6 分钟
[ ] N-02 终端输入回显延迟 P95 ≤ 200 ms
[ ] N-03 SQL 工作台 ≤ 500 行结果 P95 ≤ 1.5 秒
[ ] N-04 页面首屏 ≤ 2 秒（本脚本读接口 P95 作为参考）
[ ] N-05 生成 100 万行模拟数据 ≤ 5 分钟
[ ] N-06 50 个活跃尝试单次判定 P95 ≤ 3 秒，完成度更新延迟 ≤ 3 秒
[ ] N-07 同一尝试判定合并，排队只保留最新一次
CHECKLIST
} | tee "$OUT_FILE"

echo "结果已写入 $OUT_FILE"
