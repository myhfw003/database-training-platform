#!/usr/bin/env bash
# 生成并启用内网 CA 签发的 HTTPS 证书（公测 P1，替代自签证书以消除浏览器“不受信任”警告）。
# 用法：
#   sudo ./deploy/scripts/setup-internal-tls.sh [--force] [host 或 IP ...]
# 示例：
#   ./deploy/scripts/setup-internal-tls.sh 172.16.90.247 dtp.local
# 说明：
#   - CA 私钥与 CA 证书保存在宿主机 $DTP_TLS_DIR（默认 /data/dtp/tls，仅 root/运维可读 ca.key）。
#   - 服务器证书 SAN 包含命令行传入的主机/IP、.env 的 DTP_TLS_DOMAIN、localhost、127.0.0.1。
#   - 服务器证书写入 compose 卷 dtp_nginx-certs（nginx 的 /etc/nginx/certs），随后重启 nginx。
#   - 客户端信任：把 $DTP_TLS_DIR/ca.crt 安装到使用者的系统/浏览器受信任根证书即可（见脚本输出）。
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
DEPLOY_DIR="$(dirname "$SCRIPT_DIR")"
cd "$DEPLOY_DIR"

TLS_DIR="${DTP_TLS_DIR:-/data/dtp/tls}"
CA_DAYS="${DTP_TLS_CA_DAYS:-3650}"
LEAF_DAYS="${DTP_TLS_LEAF_DAYS:-825}"
FORCE=0
HOSTS=()
for arg in "$@"; do
  case "$arg" in
    --force) FORCE=1 ;;
    -h|--help) sed -n '2,12p' "$0"; exit 0 ;;
    *) HOSTS+=("$arg") ;;
  esac
done

if [[ -f .env ]]; then
  set -a
  # shellcheck disable=SC1091
  source .env
  set +a
fi
[[ -n "${DTP_TLS_DOMAIN:-}" ]] && HOSTS+=("$DTP_TLS_DOMAIN")
[[ ${#HOSTS[@]} -eq 0 ]] && HOSTS=("dtp.local")

mkdir -p "$TLS_DIR"
chmod 700 "$TLS_DIR"

is_ip() { printf '%s' "$1" | grep -Eq '^([0-9]{1,3}\.){3}[0-9]{1,3}$|:'; }

OWNER="${SUDO_USER:-$(id -un)}"
if [[ "$FORCE" == "1" || ! -s "$TLS_DIR/ca.crt" || ! -s "$TLS_DIR/ca.key" ]]; then
  echo "[tls] 生成内网 CA（$CA_DAYS 天）：$TLS_DIR/ca.crt"
  openssl genrsa -out "$TLS_DIR/ca.key" 4096 >/dev/null 2>&1
  openssl req -x509 -new -nodes -key "$TLS_DIR/ca.key" -sha256 -days "$CA_DAYS" \
    -subj "/O=DatabaseTrainingPlatform/CN=DTP Internal CA" \
    -addext "basicConstraints=critical,CA:TRUE,pathlen:0" \
    -addext "keyUsage=critical,keyCertSign,cRLSign" \
    -out "$TLS_DIR/ca.crt" >/dev/null 2>&1
  chmod 600 "$TLS_DIR/ca.key"
  chmod 644 "$TLS_DIR/ca.crt"
fi

# 构造 SAN（去重，IP 用 IP:，域名用 DNS:）
SAN_PARTS=()
add_san() {
  local h="$1" entry
  [[ -z "$h" ]] && return 0
  if is_ip "$h"; then entry="IP:$h"; else entry="DNS:$h"; fi
  for existing in "${SAN_PARTS[@]:-}"; do
    [[ "$existing" == "$entry" ]] && return 0
  done
  SAN_PARTS+=("$entry")
}
for h in "${HOSTS[@]}" localhost 127.0.0.1; do add_san "$h"; done
SAN="$(IFS=,; echo "${SAN_PARTS[*]}")"

echo "[tls] 生成服务器证书（$LEAF_DAYS 天）SAN=$SAN"
openssl genrsa -out "$TLS_DIR/server.key" 2048 >/dev/null 2>&1
openssl req -new -key "$TLS_DIR/server.key" -subj "/O=DatabaseTrainingPlatform/CN=${HOSTS[0]}" -out "$TLS_DIR/server.csr" >/dev/null 2>&1
cat > "$TLS_DIR/server.ext" <<EXT
basicConstraints=critical,CA:FALSE
keyUsage=critical,digitalSignature,keyEncipherment
extendedKeyUsage=serverAuth
subjectAltName=$SAN
EXT
openssl x509 -req -in "$TLS_DIR/server.csr" -CA "$TLS_DIR/ca.crt" -CAkey "$TLS_DIR/ca.key" -CAcreateserial \
  -out "$TLS_DIR/server.crt" -days "$LEAF_DAYS" -sha256 -extfile "$TLS_DIR/server.ext" >/dev/null 2>&1
cat "$TLS_DIR/server.crt" "$TLS_DIR/ca.crt" > "$TLS_DIR/fullchain.pem"
chmod 600 "$TLS_DIR/server.key"
chmod 644 "$TLS_DIR/server.crt" "$TLS_DIR/fullchain.pem" "$TLS_DIR/ca.crt"
rm -f "$TLS_DIR/server.csr" "$TLS_DIR/server.ext"

# 写入 compose 卷（项目名 dtp → 卷 dtp_nginx-certs）
VOL="${DTP_NGINX_CERTS_VOLUME:-dtp_nginx-certs}"
if ! docker volume inspect "$VOL" >/dev/null 2>&1; then
  echo "[tls] 未找到卷 $VOL：请先执行 docker compose up -d 创建；也可手动把 $TLS_DIR/fullchain.pem 与 privkey.pem 挂载到 nginx /etc/nginx/certs" >&2
  exit 1
fi
docker run --rm -i -v "$VOL:/certs" alpine:3.20 sh -c 'cat > /certs/fullchain.pem' < "$TLS_DIR/fullchain.pem"
docker run --rm -i -v "$VOL:/certs" alpine:3.20 sh -c 'cat > /certs/privkey.pem' < "$TLS_DIR/server.key"

if docker compose ps --status running --format '{{.Service}}' 2>/dev/null | grep -q '^nginx$'; then
  docker compose restart nginx >/dev/null 2>&1 || true
  sleep 3
fi

echo "[tls] 完成。已安装到 nginx 卷 $VOL 并重启 nginx。"
echo "[tls] CA 证书（分发给使用者并导入受信任根证书）：$TLS_DIR/ca.crt"
echo "[tls] 客户端信任示例："
echo "      Windows：双击 ca.crt → 安装证书 → 本地计算机 → 受信任的根证书颁发机构（或用 certutil -addstore Root ca.crt）"
echo "      macOS：  sudo security add-trusted-cert -d -r trustRoot -k /Library/Keychains/System.keychain ca.crt"
echo "      Linux：  sudo cp ca.crt /usr/local/share/ca-certificates/dtp-internal-ca.crt && sudo update-ca-certificates"
echo "[tls] 验证：curl --cacert $TLS_DIR/ca.crt https://${HOSTS[0]}/api/v1/info"
