#!/bin/bash
# 复制 Linux ForexConnect API 库到项目 libs/linux-x64/ 目录
# 用法: ./copy-linux-libs.sh /path/to/ForexConnectAPI-1.6.5-Linux-x86_64

LINUX_API_PATH="${1:-D:/MyApps/ForexConnectAPI-1.6.5-Linux-x86_64}"
TARGET_DIR="libs/linux-x64"

if [ ! -d "$LINUX_API_PATH" ]; then
    echo "Error: ForexConnect Linux API path not found: $LINUX_API_PATH"
    exit 1
fi

echo "Copying Linux ForexConnect API libraries..."
echo "Source: $LINUX_API_PATH"
echo "Target: $TARGET_DIR"

# 创建目标目录
mkdir -p "$TARGET_DIR"

# 复制 .NET 托管 DLLs 到 libs/
cp -v "$LINUX_API_PATH/lib/net/netcore/fxcore2.dll" libs/
cp -v "$LINUX_API_PATH/lib/net/netcore/pricehistorymgr_netcore.dll" libs/
cp -v "$LINUX_API_PATH/lib/net/netcore/quotesmgr2_netcore.dll" libs/

# 复制 Linux 原生 .so 库到 libs/linux-x64/
cp -v "$LINUX_API_PATH/lib/net/netcore/"*.so "$TARGET_DIR/"
cp -v "$LINUX_API_PATH/lib/"*.so "$TARGET_DIR/"
cp -v "$LINUX_API_PATH/lib/"*.so.* "$TARGET_DIR/" 2>/dev/null || true

echo ""
echo "Done! Linux libraries copied to $TARGET_DIR/"
ls -la "$TARGET_DIR/" | head -20
