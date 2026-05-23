#!/bin/bash
# fxcmcli Linux 构建脚本

set -e

echo "=== fxcmcli Linux Build Script ==="
echo ""

# 检查 .NET SDK
if ! command -v dotnet &> /dev/null; then
    echo "Error: .NET SDK not found. Please install .NET 8 SDK."
    echo "  Ubuntu/Debian: sudo apt-get install dotnet-sdk-8.0"
    echo "  CentOS/RHEL: sudo dnf install dotnet-sdk-8.0"
    exit 1
fi

echo "Using .NET SDK:"
dotnet --version
echo ""

# 构建 Linux x64
echo "Building for linux-x64..."
dotnet publish fxcmcli.csproj \
    -c Release \
    -r linux-x64 \
    --self-contained true \
    -p:PublishSingleFile=false \
    -p:IncludeNativeLibsForSelfExtract=true

echo ""
echo "Build complete! Output: bin/Release/net8.0/linux-x64/publish/"
echo ""
echo "To deploy to a Linux server:"
echo "  1. Copy the publish/ directory to the server"
echo "  2. Set LD_LIBRARY_PATH to include the directory with .so files"
echo "  3. Run: chmod +x fxcmcli && ./fxcmcli"
