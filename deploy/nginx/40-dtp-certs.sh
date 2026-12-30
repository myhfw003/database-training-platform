#!/bin/sh
# 若未挂载证书，则自动生成自签证书（仅供公测/内网验收；正式环境请挂载 CA 签发证书到 /etc/nginx/certs）
set -eu
CERT_DIR="${DTP_TLS_CERT_DIR:-/etc/nginx/certs}"
DOMAIN="${DTP_TLS_DOMAIN:-dtp.local}"
# 局域网用 IP 访问（如 DTP_TLS_DOMAIN=192.168.1.10）时按 IP SAN 生成，避免证书主机名不匹配
if printf '%s' "$DOMAIN" | grep -Eq '^[0-9]+\.[0-9]+\.[0-9]+\.[0-9]+$'; then
  DOMAIN_SAN="IP:$DOMAIN"
else
  DOMAIN_SAN="DNS:$DOMAIN"
fi
if [ ! -s "$CERT_DIR/fullchain.pem" ] || [ ! -s "$CERT_DIR/privkey.pem" ]; then
  mkdir -p "$CERT_DIR"
  openssl req -x509 -nodes -newkey rsa:2048 -days 365 \
    -keyout "$CERT_DIR/privkey.pem" -out "$CERT_DIR/fullchain.pem" \
    -subj "/CN=$DOMAIN" \
    -addext "subjectAltName=$DOMAIN_SAN,DNS:localhost,IP:127.0.0.1" >/dev/null 2>&1
  chmod 600 "$CERT_DIR/privkey.pem"
  echo "dtp-nginx: generated self-signed TLS certificate for $DOMAIN in $CERT_DIR"
fi
