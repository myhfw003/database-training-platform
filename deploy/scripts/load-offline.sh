#!/usr/bin/env bash
# 在离线宿主机执行：导入镜像并校验 manifest（07 §2.3）
# 约定：离线包解压后，本脚本位于 deploy/scripts/，images.tar 与 manifest.json 位于 deploy/ 的上一级或 deploy/ 内
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
DEPLOY_DIR="$(dirname "$SCRIPT_DIR")"

IMAGES_TAR="${DTP_IMAGES_TAR:-}"
MANIFEST="${DTP_MANIFEST:-}"
if [[ -z "$IMAGES_TAR" ]]; then
  for candidate in "$DEPLOY_DIR/../images.tar" "$DEPLOY_DIR/images.tar" "$DEPLOY_DIR/offline/images.tar"; do
    if [[ -f "$candidate" ]]; then IMAGES_TAR="$candidate"; break; fi
  done
fi
if [[ -z "$MANIFEST" ]]; then
  for candidate in "$DEPLOY_DIR/../manifest.json" "$DEPLOY_DIR/manifest.json" "$DEPLOY_DIR/offline/manifest.json"; do
    if [[ -f "$candidate" ]]; then MANIFEST="$candidate"; break; fi
  done
fi

if [[ -z "$IMAGES_TAR" || ! -f "$IMAGES_TAR" ]]; then
  echo "[load] 找不到 images.tar，可用 DTP_IMAGES_TAR 指定" >&2
  exit 1
fi

echo "[load] docker load -i $IMAGES_TAR"
docker load -i "$IMAGES_TAR"

if [[ -n "$MANIFEST" && -f "$MANIFEST" ]]; then
  echo "[load] 校验 manifest：$MANIFEST"
  python3 - "$MANIFEST" <<'PY'
import json, subprocess, sys
manifest = json.load(open(sys.argv[1], encoding="utf-8"))
missing = []
for item in manifest.get("images", []):
    ref = item.get("ref", "")
    if not ref:
        continue
    r = subprocess.run(["docker", "image", "inspect", "--format", "{{.Id}}", ref],
                       capture_output=True, text=True)
    if r.returncode != 0:
        missing.append(ref)
    elif item.get("id") and item["id"] != r.stdout.strip():
        print(f"[load] 警告：{ref} 的镜像 Id 与 manifest 不一致（本地 {r.stdout.strip()[:19]}，manifest {item['id'][:19]}）")
if missing:
    print("[load] 缺失镜像：" + ", ".join(missing))
    sys.exit(1)
print(f"[load] manifest 校验通过（{len(manifest.get('images', []))} 个镜像）")
PY
else
  echo "[load] 未找到 manifest.json，跳过校验"
fi

echo "[load] 镜像导入完成"
