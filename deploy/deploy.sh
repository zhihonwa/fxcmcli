#!/usr/bin/env bash
set -euo pipefail

SERVER="${SERVER:-ovm2.edmr.top}"
SERVER_USER="${SERVER_USER:-ubuntu}"
SSH_PORT="${SSH_PORT:-22}"
SSH_KEY="${SSH_KEY:-C:/Users/rockw/keys/zhihonwa.pem}"
APP_DIR="${APP_DIR:-/opt/fxcmweb}"
DOMAIN="${DOMAIN:-$SERVER}"
WITH_CADDY="${WITH_CADDY:-1}"
FXCMWEB_PORT="${FXCMWEB_PORT:-8080}"

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
OUT="$ROOT/.deploy-out"

SSH_OPTS=(-o StrictHostKeyChecking=accept-new)
SCP_OPTS=()
[ "$SSH_PORT" != "22" ] && { SSH_OPTS+=(-p "$SSH_PORT"); SCP_OPTS+=(-P "$SSH_PORT"); }
[ -n "$SSH_KEY" ] && { SSH_OPTS+=(-i "$SSH_KEY"); SCP_OPTS+=(-i "$SSH_KEY"); }

echo "==> [1/5] publish fxcmcli (linux-x64, self-contained)"
dotnet publish "$ROOT/fxcmcli.csproj" -c Release -r linux-x64 --self-contained -o "$OUT/pkg/cli"

echo "==> [2/5] publish FxcmCli.Web (linux-x64, self-contained)"
dotnet publish "$ROOT/FxcmCli.Web/FxcmCli.Web.csproj" -c Release -r linux-x64 --self-contained -o "$OUT/pkg/web"

echo "==> [3/5] pack bundle"
tar -czf "$OUT/fxcmweb-bundle.tar.gz" -C "$OUT/pkg" .
ls -lh "$OUT/fxcmweb-bundle.tar.gz"

echo "==> [4/5] upload to $SERVER_USER@$SERVER"
scp "${SCP_OPTS[@]}" "$OUT/fxcmweb-bundle.tar.gz" "${SERVER_USER}@${SERVER}:/tmp/"
scp "${SCP_OPTS[@]}" "$ROOT/deploy/install-fxcmweb.sh" "${SERVER_USER}@${SERVER}:/tmp/"

echo "==> [5/5] remote install (sudo)"
ssh "${SSH_OPTS[@]}" "${SERVER_USER}@${SERVER}" \
  "sudo APP_DIR='$APP_DIR' DOMAIN='$DOMAIN' WITH_CADDY='$WITH_CADDY' FXCMWEB_PORT='$FXCMWEB_PORT' bash /tmp/install-fxcmweb.sh /tmp/fxcmweb-bundle.tar.gz"

cat <<EOF

========================================================
 部署完成
 访问地址: https://$DOMAIN
 初始密码: ssh 到服务器执行
     ssh ${SSH_KEY:+-i $SSH_KEY }${SERVER_USER}@${SERVER} "journalctl -u fxcmweb --output=cat | grep '初始密码'"
 登录后请立即在页面右上角修改密码。
 常用运维:
     ssh ${SSH_KEY:+-i $SSH_KEY }${SERVER_USER}@${SERVER} systemctl status fxcmweb
     ssh ${SSH_KEY:+-i $SSH_KEY }${SERVER_USER}@${SERVER} journalctl -u fxcmweb -f
     bash deploy/deploy.sh   (重复执行即增量更新)
========================================================
EOF
