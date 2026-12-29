#!/usr/bin/env bash
# 宿主机初始化（公测 P0 前置，需 root：sudo ./deploy/scripts/setup-host.sh）
# 1) 提升 fs.aio-max-nr（多 MySQL 实例并发时的内核 AIO 上下文上限）
# 2) 配置 Docker daemon：overlay2 + 足够地址池（默认 15 个 /16 网段约 15 个并发沙箱网络即耗尽）
# 3) 将 Docker data-root 放到带 project quota 的 XFS loop 设备（--storage-opt size 沙箱磁盘配额的前提）
set -euo pipefail

if [[ "${EUID:-$(id -u)}" -ne 0 ]]; then
  echo "[setup-host] 请使用 sudo 运行" >&2
  exit 1
fi

IMG="${DTP_DOCKER_IMG:-/var/lib/dtp-docker.img}"
SIZE="${DTP_DOCKER_SIZE:-120G}"
DATA_ROOT="${DTP_DOCKER_DATA_ROOT:-/var/lib/docker}"
BACKUP_SUFFIX=".bak.$(date +%Y%m%d%H%M%S)"

echo "[setup-host] 1/3 写入 /etc/sysctl.d/99-dtp.conf（fs.aio-max-nr=1048576）"
cat > /etc/sysctl.d/99-dtp.conf <<'SYSCTL'
# DTP：并发 MySQL 沙箱实例较多时需要更大的内核 AIO 上限（默认 65536）
fs.aio-max-nr = 1048576
SYSCTL
sysctl -q --system

echo "[setup-host] 2/3 合并 /etc/docker/daemon.json（containerd-snapshotter=false、default-address-pools 172.24.0.0/14 size 24）"
mkdir -p /etc/docker
python3 - <<'PY'
import json, os
p = "/etc/docker/daemon.json"
try:
    d = json.load(open(p)) if os.path.exists(p) and os.path.getsize(p) > 0 else {}
except Exception:
    raise SystemExit(f"无法解析 {p}，请手动检查后重试")
d.setdefault("features", {})["containerd-snapshotter"] = False
d["default-address-pools"] = [{"base": "172.24.0.0/14", "size": 24}]
with open(p, "w") as f:
    json.dump(d, f, indent=2)
    f.write("\n")
print(open(p).read())
PY

echo "[setup-host] 3/3 检查 Docker data-root 是否为 XFS + pquota"
fstype="$(stat -f -c %T "$DATA_ROOT" 2>/dev/null || echo unknown)"
mount_line="$(findmnt -no FSTYPE,OPTIONS --target "$DATA_ROOT" 2>/dev/null || true)"
if [[ "$fstype" == "xfs" ]] && grep -Eq "prjquota|pquota" <<<"$mount_line"; then
  echo "[setup-host] data-root $DATA_ROOT 已是 XFS+pquota：$mount_line，跳过"
else
  if [[ -e "$IMG" && ! -s "$IMG" ]]; then
    truncate -s 0 "$IMG"
  fi
  if [[ ! -f "$IMG" ]]; then
    echo "[setup-host] 创建 $SIZE 稀疏镜像 $IMG 并格式化为 XFS"
    truncate -s "$SIZE" "$IMG"
    mkfs.xfs -q -f "$IMG"
  fi
  echo "[setup-host] 停止 Docker 并迁移 data-root（旧数据移到 ${DATA_ROOT}${BACKUP_SUFFIX}，镜像需重新拉取/构建）"
  systemctl stop docker docker.socket 2>/dev/null || true
  if [[ -d "$DATA_ROOT" && -n "$(ls -A "$DATA_ROOT" 2>/dev/null || true)" ]]; then
    mv "$DATA_ROOT" "${DATA_ROOT}${BACKUP_SUFFIX}"
  fi
  mkdir -p "$DATA_ROOT"
  mount -o loop,pquota "$IMG" "$DATA_ROOT"
  if ! grep -q " $DATA_ROOT xfs " /etc/fstab; then
    echo "$IMG $DATA_ROOT xfs loop,pquota 0 0" >> /etc/fstab
  fi
  systemctl start docker
  echo "[setup-host] data-root 已迁移；旧数据备份在 ${DATA_ROOT}${BACKUP_SUFFIX}（确认无需后删除）"
fi

echo "[setup-host] 完成。验证：docker info | grep -E 'Storage Driver|Docker Root Dir'；"
echo "              docker run --rm --storage-opt size=32m alpine:3.20 sh -c 'dd if=/dev/zero of=/tmp/x bs=1M count=64' 应报 No space left on device"
