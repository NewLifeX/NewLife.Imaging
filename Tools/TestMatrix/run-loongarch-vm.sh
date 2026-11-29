#!/usr/bin/env bash
# 在 WSL 里用 QEMU 系统态虚拟机运行 NewLife.Imaging 的 LoongArch64 认证。
#
# 与 Tools/TestMatrix/run-loongarch.ps1 的分工：
#   - run-loongarch.ps1       面向“已有可 SSH 的 LoongArch 机器”（真机 / 自建 VM）
#   - run-loongarch-vm.sh     面向“本机 WSL 自建 VM”：注入载荷、启动 QEMU、取回结果
#
# 依赖（脚本会检查，缺失时给安装命令）：qemu-system-loongarch64 ≥ 9.0、
# qemu-efi-loongarch64 固件、Debian loong64 基础镜像、GRUB loongarch64-efi。
#
# 用法：
#   sudo bash run-loongarch-vm.sh --payload <认证程序目录> [--out <结果目录>] [--check]
#
# 说明：用户态 QEMU 无法运行 LoongArch .NET 运行时（R_LARCH_TLS_DESC6），
# 因此这里必须用系统态虚拟机；详见 Doc/功能与兼容性测试.md §2.7。

set -euo pipefail

WORK=${WORK:-/root/loo}
PAYLOAD=""
OUT=""
QEMU_BIN=""
IMAGE=""
ESP=""
VARS=""
FIRMWARE_DIR=""
MEMORY=4096
CPUS=4
TIMEOUT=1800
CHECK_ONLY=0
PREPARE_ONLY=0
KEEP_VARS=1

usage() {
    sed -n '2,20p' "$0" | sed 's/^# \{0,1\}//'
    cat <<'EOF'

参数：
  --payload <dir>     认证程序发布目录（必须含 Imaging.Certification.dll）
  --out <dir>         结果目录，默认 /tmp/loongarch-out-<时间戳>
  --work <dir>        工作目录，默认 /root/loo
  --qemu <file>       qemu-system-loongarch64 路径，默认自动探测
  --image <file>      根磁盘镜像，默认 <work>/loong-disk.img
  --esp <file>        EFI 系统分区镜像，默认 <work>/uefi/esp.img
  --vars <file>       UEFI 变量镜像，默认 <work>/uefi/vars.fd
  --firmware <dir>    QEMU_EFI.fd / QEMU_VARS.fd 所在目录
  --memory <MB>       内存，默认 4096
  --cpus <n>          虚拟 CPU 数，默认 4
  --timeout <sec>     QEMU 超时，默认 1800
  --check             只检查依赖并报告，不启动
  --prepare-only      只注入载荷，不启动
EOF
}

while [[ $# -gt 0 ]]; do
    case "$1" in
        --payload) PAYLOAD="$2"; shift 2 ;;
        --out) OUT="$2"; shift 2 ;;
        --work) WORK="$2"; shift 2 ;;
        --qemu) QEMU_BIN="$2"; shift 2 ;;
        --image) IMAGE="$2"; shift 2 ;;
        --esp) ESP="$2"; shift 2 ;;
        --vars) VARS="$2"; shift 2 ;;
        --firmware) FIRMWARE_DIR="$2"; shift 2 ;;
        --memory) MEMORY="$2"; shift 2 ;;
        --cpus) CPUS="$2"; shift 2 ;;
        --timeout) TIMEOUT="$2"; shift 2 ;;
        --check) CHECK_ONLY=1; shift ;;
        --prepare-only) PREPARE_ONLY=1; shift ;;
        -h|--help) usage; exit 0 ;;
        *) echo "未知参数：$1" >&2; usage; exit 2 ;;
    esac
done

IMAGE=${IMAGE:-$WORK/loong-disk.img}
ESP=${ESP:-$WORK/uefi/esp.img}
VARS=${VARS:-$WORK/uefi/vars.fd}
FIRMWARE_DIR=${FIRMWARE_DIR:-$WORK/uefi/edk2root/usr/share/qemu-efi-loongarch64}
OUT=${OUT:-/tmp/loongarch-out-$(date +%Y%m%d-%H%M%S)}

problems=0
report() {
    local state=$1 message=$2
    printf '%-6s %s\n' "$state" "$message"
    [[ $state == "[缺失]" ]] && problems=$((problems + 1)) || true
}

version_ge() {
    # version_ge 8.2.2 9.0 → 1
    printf '%s\n%s\n' "$2" "$1" | sort -V -C
}

# 1. QEMU：LoongArch virt 机器只有 9.0+ 才支持 if=pflash 固件启动
if [[ -z $QEMU_BIN ]]; then
    for candidate in "$WORK/../qemu-10.0.4/build/qemu-system-loongarch64" /root/qemu-10.0.4/build/qemu-system-loongarch64; do
        if [[ -x $candidate ]]; then QEMU_BIN=$candidate; break; fi
    done
fi
if [[ -z $QEMU_BIN ]] && command -v qemu-system-loongarch64 >/dev/null 2>&1; then
    QEMU_BIN=$(command -v qemu-system-loongarch64)
fi

if [[ -n $QEMU_BIN && -x $QEMU_BIN ]]; then
    qemu_version=$("$QEMU_BIN" --version | head -n1 | awk '{print $4}')
    if version_ge "$qemu_version" 9.0; then
        report "[就绪]" "QEMU $qemu_version：$QEMU_BIN"
    else
        report "[缺失]" "QEMU $qemu_version 不支持 LoongArch pflash 启动（需 ≥ 9.0）：apt install qemu-system-misc 只给 8.2，需源码编译 10.x"
    fi
else
    report "[缺失]" "qemu-system-loongarch64 未找到；源码编译 QEMU ≥ 9.0 或指定 --qemu"
fi

# 2. UEFI 固件
if [[ -f $FIRMWARE_DIR/QEMU_EFI.fd && -f $FIRMWARE_DIR/QEMU_VARS.fd ]]; then
    report "[就绪]" "UEFI 固件：$FIRMWARE_DIR"
else
    report "[缺失]" "固件缺失；下载 qemu-efi-loongarch64 并解包到 $FIRMWARE_DIR"
fi

if [[ -f $VARS ]]; then
    report "[就绪]" "UEFI 变量：$VARS"
else
    report "[缺失]" "UEFI 变量缺失；cp $FIRMWARE_DIR/QEMU_VARS.fd $VARS"
fi

# 3. 引导镜像与根磁盘
if [[ -f $ESP ]]; then
    report "[就绪]" "EFI 系统分区：$ESP"
else
    report "[缺失]" "ESP 缺失；需用 GRUB loongarch64-efi 打包 BOOTLOONGARCH64.EFI + grub.cfg + 内核/initrd"
fi

if [[ -f $IMAGE ]]; then
    report "[就绪]" "根磁盘：$IMAGE ($(du -h --apparent-size "$IMAGE" | cut -f1) 名义 / $(du -h "$IMAGE" | cut -f1) 实际)"
else
    report "[缺失]" "根磁盘缺失；见 Doc/功能与兼容性测试.md §2.7 的基础镜像构建步骤"
fi

if [[ $problems -gt 0 ]]; then
    echo
    echo "共 $problems 项依赖缺失，按上面提示补齐后重跑；--check 只做检查。"
    [[ $CHECK_ONLY -eq 1 ]] && exit 1
    exit 1
fi

if [[ $CHECK_ONLY -eq 1 ]]; then
    echo
    echo "依赖齐备。"
    exit 0
fi

# 4. 注入载荷
if [[ -z $PAYLOAD ]]; then
    echo "--payload 必填：先 dotnet publish Tools/TestMatrix/Imaging.Certification -f net8.0" >&2
    exit 2
fi
if [[ ! -f $PAYLOAD/Imaging.Certification.dll ]]; then
    echo "载荷里没有 Imaging.Certification.dll：$PAYLOAD" >&2
    exit 2
fi

MOUNT=/mnt/loong-image
mkdir -p "$MOUNT"
echo "==> 注入载荷到 $IMAGE"
mount -o loop,rw "$IMAGE" "$MOUNT"
trap 'mountpoint -q "$MOUNT" && umount "$MOUNT" || true' EXIT
rm -rf "$MOUNT/root/test-matrix/imaging"
mkdir -p "$MOUNT/root/test-matrix/imaging"
cp -a "$PAYLOAD/." "$MOUNT/root/test-matrix/imaging/"
cat > "$MOUNT/root/run-cert.sh" <<'CERT'
export DOTNET_NOLOGO=1
export DOTNET_ROLL_FORWARD=Major
cd /root/test-matrix/imaging
/opt/dotnet/dotnet Imaging.Certification.dll info > /root/cert-info.txt 2>&1
/opt/dotnet/dotnet Imaging.Certification.dll selftest > /root/cert-selftest.txt 2>&1
echo "SELFTEST_EXIT=$?" >> /root/cert-selftest.txt
/opt/dotnet/dotnet Imaging.Certification.dll manifest --out /root/cert-manifest.json > /root/cert-manifest.txt 2>&1
echo "MANIFEST_EXIT=$?" >> /root/cert-manifest.txt
sync
systemctl poweroff
CERT
chmod +x "$MOUNT/root/run-cert.sh"
mkdir -p "$MOUNT/etc/systemd/system/multi-user.target.wants"
cat > "$MOUNT/etc/systemd/system/imaging-cert.service" <<'UNIT'
[Unit]
Description=Imaging certification
After=multi-user.target

[Service]
Type=oneshot
ExecStart=/bin/bash /root/run-cert.sh

[Install]
WantedBy=multi-user.target
UNIT
ln -sf /etc/systemd/system/imaging-cert.service "$MOUNT/etc/systemd/system/multi-user.target.wants/imaging-cert.service"
sync
umount "$MOUNT"
trap - EXIT
echo "==> 载荷已注入"

if [[ $PREPARE_ONLY -eq 1 ]]; then
    echo "==> --prepare-only：跳过启动"
    exit 0
fi

# 5. 启动虚拟机；一次性服务跑完自行关机
RUN_VARS=$VARS
if [[ $KEEP_VARS -eq 1 ]]; then
    RUN_VARS=${VARS%.fd}-run.fd
    cp -f "$VARS" "$RUN_VARS"
fi

LOG=$OUT/serial.log
mkdir -p "$OUT"
echo "==> 启动 QEMU（${CPUS} vCPU / ${MEMORY} MB），串口日志 $LOG"
set +e
timeout "$TIMEOUT" "$QEMU_BIN" \
    -m "$MEMORY" -smp "$CPUS" \
    -drive if=pflash,format=raw,unit=0,readonly=on,file="$FIRMWARE_DIR/QEMU_EFI.fd" \
    -drive if=pflash,format=raw,unit=1,file="$RUN_VARS" \
    -drive file="$ESP",format=raw,if=virtio \
    -drive file="$IMAGE",format=raw,if=virtio \
    -nographic -no-reboot > "$LOG" 2>&1
rc=$?
set -e
echo "==> QEMU 退出码 $rc（0 表示正常关机）"

# 6. 取回结果
echo "==> 收集结果到 $OUT"
mount -o loop,ro "$IMAGE" "$MOUNT"
for file in cert-info.txt cert-selftest.txt cert-manifest.json cert-manifest.txt; do
    [[ -f $MOUNT/root/$file ]] && cp "$MOUNT/root/$file" "$OUT/${file#cert-}"
done
umount "$MOUNT"

if [[ -f $OUT/selftest.txt ]] && grep -q 'SELFTEST_EXIT=0' "$OUT/selftest.txt" &&
   [[ -f $OUT/manifest.json ]] && grep -q 'MANIFEST_EXIT=0' "$OUT/manifest.txt"; then
    echo "==> 认证通过：selftest 与 manifest 均成功"
else
    echo "==> 认证失败：检查 $LOG" >&2
    exit 1
fi
