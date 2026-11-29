#!/usr/bin/env bash
# A2（6.8 GB 根分区）安装最小 .NET SDK 10 + 运行时 8。
# 全量 dotnet-install.sh 会因磁盘不足失败；这里只解压 host/sdk/packs/shared。
set -euo pipefail

SDK_VERSION="${SDK_VERSION:-10.0.404}"
ARCH="${ARCH:-arm64}"
DOTNET_DIR="${DOTNET_DIR:-/root/.dotnet}"
TARBALL="${TARBALL:-/root/sdkpkg/sdk.tar.gz}"
URL="https://builds.dotnet.microsoft.com/dotnet/Sdk/${SDK_VERSION}/dotnet-sdk-${SDK_VERSION}-linux-${ARCH}.tar.gz"

mkdir -p "$(dirname "$TARBALL")"
if [ ! -s "$TARBALL" ]; then
  curl -fL --retry 3 -o "$TARBALL" "$URL"
fi

rm -rf "$DOTNET_DIR"
mkdir -p "$DOTNET_DIR"
tar -xzf "$TARBALL" -C "$DOTNET_DIR" --wildcards \
  "./dotnet" \
  "./host/*" \
  "./shared/Microsoft.NETCore.App/10.*" \
  "./sdk/${SDK_VERSION}/*" \
  "./packs/Microsoft.NETCore.App.Ref/*" \
  "./packs/Microsoft.NETCore.App.Host.linux-${ARCH}/*" \
  "./packs/Microsoft.AspNetCore.App.Ref/*"
chmod +x "$DOTNET_DIR/dotnet"

# 系统已有 arm64 runtime 8 时直接复制，避免再下载一份。
if [ -d "/usr/share/dotnet/shared/Microsoft.NETCore.App/8.0.33" ]; then
  mkdir -p "$DOTNET_DIR/shared/Microsoft.NETCore.App"
  cp -a /usr/share/dotnet/shared/Microsoft.NETCore.App/8.0.33 "$DOTNET_DIR/shared/Microsoft.NETCore.App/"
fi

"$DOTNET_DIR/dotnet" --list-sdks
"$DOTNET_DIR/dotnet" --list-runtimes
du -sh "$DOTNET_DIR"
