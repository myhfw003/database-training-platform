#!/usr/bin/env bash
# 无 Docker/无 root 的本机联调辅助：把 PostgreSQL 17 的 deb 解包到用户目录并以普通用户运行（仅开发机使用）
# 用法：deploy/scripts/dev-local-postgres.sh {setup|start|stop|status|psql [args...]}
# 依赖：apt-get download（走本机已配置的 apt 源，如清华/阿里镜像）、dpkg-deb、dotnet SDK
set -euo pipefail

BASE="${DTP_LOCAL_PG_DIR:-$HOME/dtp-pg}"
PORT="${DTP_LOCAL_PG_PORT:-55432}"
ROOT="$BASE/root"
export LD_LIBRARY_PATH="$ROOT/usr/lib/x86_64-linux-gnu:${LD_LIBRARY_PATH:-}"
export PATH="$ROOT/usr/lib/postgresql/17/bin:$PATH"
DATA="$BASE/data"

case "${1:-}" in
  setup)
    mkdir -p "$BASE/debs" "$ROOT"
    (cd "$BASE/debs" && apt-get download postgresql-17 postgresql-client-17 libpq5)
    for f in "$BASE"/debs/*.deb; do dpkg-deb -x "$f" "$ROOT"; done
    initdb -D "$DATA" -U dtp --encoding=UTF8 --locale=C.UTF-8 --auth=trust
    echo "已初始化；使用 $0 start 启动，端口 $PORT，超级用户 dtp"
    ;;
  start)
    pg_ctl -D "$DATA" -l "$BASE/pg.log" -o "-p $PORT -h 127.0.0.1 -k /tmp" start
    createdb -h 127.0.0.1 -p "$PORT" -U dtp dtp 2>/dev/null || true
    ;;
  stop) pg_ctl -D "$DATA" stop -m fast ;;
  status) pg_ctl -D "$DATA" status ;;
  psql) shift; psql -h 127.0.0.1 -p "$PORT" -U dtp "$@" ;;
  *) echo "用法: $0 {setup|start|stop|status|psql [args...]}"; exit 1 ;;
esac
