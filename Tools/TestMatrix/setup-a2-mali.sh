#!/usr/bin/env bash
# A2（RK3568 + Mali-G52）准备 OpenCL：解包 Rockchip libmali，不覆盖系统 Mesa。
# 用法：bash setup-a2-mali.sh [libmali.deb]
# 未提供 deb 时从 Rockchip 镜像仓库下载；内网无法访问 GitHub 时可先 scp 到 A2 再传入路径。
set -euo pipefail

DEB="${1:-${DEB:-/root/libmali.deb}}"
DEB_URL="${DEB_URL:-https://github.com/mixtile-rockchip/mixtile-ubuntu-rockchip/raw/main/packages/libmali/libmali-bifrost-g52-g24p0-x11-wayland-gbm_1.9-1_arm64.deb}"
MALI_ROOT="${MALI_ROOT:-/root/libmali-run}"

if [ ! -s "$DEB" ]; then
  echo "未找到 $DEB，尝试下载 libmali..."
  curl -fL --retry 3 -o "$DEB" "$DEB_URL"
fi

# libmali 的 GBM/Wayland 变体依赖这两个运行库。
apt-get install -y -qq libwayland-server0 libxcb-dri2-0 clinfo >/tmp/apt-mali-deps.log 2>&1 || {
  tail -20 /tmp/apt-mali-deps.log
  exit 1
}

rm -rf /root/libmali-pkg "$MALI_ROOT"
mkdir -p /root/libmali-pkg "$MALI_ROOT"
dpkg-deb -x "$DEB" /root/libmali-pkg
cp -a /root/libmali-pkg/usr/lib/aarch64-linux-gnu/. "$MALI_ROOT"/
ln -sf libmali.so.1 "$MALI_ROOT/libOpenCL.so.1"
ln -sf libmali.so.1 "$MALI_ROOT/libOpenCL.so"

echo "libmali 已部署到 $MALI_ROOT"
echo "验证：LD_LIBRARY_PATH=$MALI_ROOT clinfo -l"
if command -v clinfo >/dev/null; then
  LD_LIBRARY_PATH="$MALI_ROOT" clinfo -l
fi
