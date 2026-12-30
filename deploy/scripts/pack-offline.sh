#!/usr/bin/env bash
# 在可访问外网的构建机执行：构建平台镜像、拉取依赖镜像、生成离线包（07 §2.3）
# 用法：deploy/scripts/pack-offline.sh [输出目录，默认 deploy/offline]
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
DEPLOY_DIR="$(dirname "$SCRIPT_DIR")"
REPO_DIR="$(dirname "$DEPLOY_DIR")"
OUT_DIR="${1:-$DEPLOY_DIR/offline}"

cd "$DEPLOY_DIR"
if [[ ! -f .env ]]; then
  echo "[pack] 缺少 deploy/.env，请先 cp .env.example .env 并填写（至少 DTP_TAG 与 MINIO_TAG）" >&2
  exit 1
fi
set -a
# shellcheck disable=SC1091
source .env
set +a

: "${DTP_TAG:?DTP_TAG 未设置}"
: "${MINIO_TAG:?MINIO_TAG 未设置}"
POSTGRES_IMAGE="${POSTGRES_IMAGE:-postgres:16}"

PLATFORM_IMAGES=("dtp-api:${DTP_TAG}" "dtp-worker:${DTP_TAG}" "dtp-nginx:${DTP_TAG}")
DEP_IMAGES=("${POSTGRES_IMAGE}" "dtp/minio:${MINIO_TAG}")
# 沙箱镜像（M2 起需要）：存在 SANDBOX_IMAGES 时一并打包，空格分隔
if [[ -n "${SANDBOX_IMAGES:-}" ]]; then
  # shellcheck disable=SC2206
  DEP_IMAGES+=(${SANDBOX_IMAGES})
fi

mkdir -p "$OUT_DIR"
echo "[pack] 构建平台镜像（tag=${DTP_TAG}）"
docker build -f images/Dockerfile.api -t "dtp-api:${DTP_TAG}" "$REPO_DIR"
docker build -f images/Dockerfile.worker -t "dtp-worker:${DTP_TAG}" "$REPO_DIR"
docker build -f images/Dockerfile.nginx -t "dtp-nginx:${DTP_TAG}" --build-arg "NGINX_IMAGE=${NGINX_IMAGE:-nginx:1.28-alpine}" "$REPO_DIR"

echo "[pack] 拉取依赖镜像"
# MinIO 官方镜像已下架：本地无 dtp/minio:<MINIO_TAG> 时从固定 tag 源码构建（需 go >= 1.24）
if ! docker image inspect "dtp/minio:${MINIO_TAG}" >/dev/null 2>&1; then
  echo "[pack] 本地不存在 dtp/minio:${MINIO_TAG}，开始从源码构建"
  MINIO_TAG="$MINIO_TAG" "$SCRIPT_DIR/build-minio-image.sh"
fi
for img in "${DEP_IMAGES[@]}"; do
  if [[ "${FORCE_PULL:-0}" == "1" ]] || ! docker image inspect "$img" >/dev/null 2>&1; then
    docker pull "$img"
  else
    echo "[pack] 本地已存在镜像，跳过拉取：$img（FORCE_PULL=1 可强制拉取）"
  fi
done

ALL_IMAGES=("${PLATFORM_IMAGES[@]}" "${DEP_IMAGES[@]}")
echo "[pack] 导出镜像到 offline/images.tar"
docker save -o "$OUT_DIR/images.tar" "${ALL_IMAGES[@]}"

echo "[pack] 复制 deploy 配置与任务包"
rm -rf "$OUT_DIR/deploy" "$OUT_DIR/tasks"
mkdir -p "$OUT_DIR/deploy"
cp -a docker-compose.yml .env.example whitelist.txt images nginx scripts "$OUT_DIR/deploy/"
cp -a "$REPO_DIR/tasks" "$OUT_DIR/tasks"
if [[ -d "$REPO_DIR/docs" ]]; then
  cp -a "$REPO_DIR/docs" "$OUT_DIR/docs"
fi

echo "[pack] 生成 manifest.json"
{
  echo "{"
  echo "  \"date\": \"$(date -u '+%FT%TZ')\","
  echo "  \"dtpTag\": \"${DTP_TAG}\","
  echo "  \"images\": ["
  n=${#ALL_IMAGES[@]}
  i=0
  for img in "${ALL_IMAGES[@]}"; do
    i=$((i + 1))
    id="$(docker image inspect --format '{{.Id}}' "$img")"
    sha="$(docker image inspect --format '{{json .RepoDigests}}' "$img" | tr -d '[]"' | cut -d, -f1)"
    comma=","
    [[ $i -eq $n ]] && comma=""
    echo "    {\"ref\": \"${img}\", \"id\": \"${id}\", \"repoDigest\": \"${sha}\"}${comma}"
  done
  echo "  ]"
  echo "}"
} > "$OUT_DIR/manifest.json"

echo "[pack] 压缩离线包"
ARCHIVE_NAME="dtp-offline-$(date +%F).tar.gz"
tar -C "$OUT_DIR" -czf "$DEPLOY_DIR/$ARCHIVE_NAME" images.tar manifest.json deploy tasks docs 2>/dev/null \
  || tar -C "$OUT_DIR" -czf "$DEPLOY_DIR/$ARCHIVE_NAME" images.tar manifest.json deploy tasks
echo "[pack] 完成：$DEPLOY_DIR/$ARCHIVE_NAME"
