#!/usr/bin/env bash
# 构建 dtp/minio:<MINIO_TAG> 镜像（公测：MinIO 官方镜像/二进制已下架，从 GitHub 固定 tag 源码编译）。
# 需在可访问 GitHub 与 Go 模块代理的构建机执行；依赖 go >= 1.24、docker。
# 用法：MINIO_TAG=RELEASE.2025-10-15T17-29-55Z deploy/scripts/build-minio-image.sh
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO_DIR="$(dirname "$(dirname "$SCRIPT_DIR")")"
MINIO_TAG="${MINIO_TAG:-RELEASE.2025-10-15T17-29-55Z}"
IMAGE="${MINIO_IMAGE:-dtp/minio:${MINIO_TAG}}"
WORK="${DTP_MINIO_BUILD_DIR:-/tmp/dtp-minio-build}/${MINIO_TAG}"
GOPROXY="${GOPROXY:-https://mirrors.aliyun.com/goproxy,https://goproxy.cn,direct}"
# 国内网络访问 sum.golang.org 易超时，默认关闭校验数据库（模块仍经受信代理下载）
GOSUMDB="${GOSUMDB:-off}"

command -v go >/dev/null || { echo "[build-minio] 缺少 go（apt-get install golang-go，需 >= 1.24）" >&2; exit 1; }
command -v docker >/dev/null || { echo "[build-minio] 缺少 docker" >&2; exit 1; }

mkdir -p "$WORK"
if [[ ! -x "$WORK/minio" ]]; then
  src_dir="$(find "$WORK" -maxdepth 1 -type d -name 'minio-minio-*' | head -1 || true)"
  if [[ -z "$src_dir" ]]; then
    echo "[build-minio] 下载 MinIO 源码 $MINIO_TAG"
    curl -fsSL -o "$WORK/minio.tar.gz" "https://api.github.com/repos/minio/minio/tarball/${MINIO_TAG}"
    tar -C "$WORK" -xzf "$WORK/minio.tar.gz"
    src_dir="$(find "$WORK" -maxdepth 1 -type d -name 'minio-minio-*' | head -1)"
  fi
  [[ -n "$src_dir" ]] || { echo "[build-minio] 源码解压失败" >&2; exit 1; }
  short="$(basename "$src_dir")"; short="${short#minio-minio-}"
  echo "[build-minio] 编译 MinIO（$short）"
  (cd "$src_dir" && GOPROXY="$GOPROXY" GOSUMDB="$GOSUMDB" GOTOOLCHAIN=local CGO_ENABLED=0 \
    go build -tags kqueue -trimpath \
      --ldflags "-s -w -X github.com/minio/minio/cmd.Version=${MINIO_TAG#RELEASE.} -X github.com/minio/minio/cmd.ReleaseTag=${MINIO_TAG} -X github.com/minio/minio/cmd.ShortCommitID=${short}" \
      -o "$WORK/minio" .)
fi

echo "[build-minio] 构建镜像 $IMAGE"
docker build -t "$IMAGE" -f "$REPO_DIR/deploy/images/Dockerfile.minio" "$WORK"
echo "[build-minio] 完成：$IMAGE"
