#!/usr/bin/env bash
set -euo pipefail

BUNDLE="${1:?usage: install-fxcmweb.sh <bundle.tar.gz>}"
APP_DIR="${APP_DIR:-/opt/fxcmweb}"
DOMAIN="${DOMAIN:-$(hostname -f)}"
WITH_CADDY="${WITH_CADDY:-1}"
SERVICE_USER="fxcm"
PORT="${FXCMWEB_PORT:-8080}"

if [ "$(id -u)" -ne 0 ]; then echo "must run as root"; exit 1; fi

echo "==> extract to $APP_DIR"
mkdir -p "$APP_DIR"

PRESERVE=""
for f in "cli/appsettings.json"; do
  if [ -f "$APP_DIR/$f" ]; then
    cp "$APP_DIR/$f" "/tmp/fxcmweb-preserve-$(basename "$f")"
    PRESERVE="$PRESERVE $f"
  fi
done

tar -xzf "$BUNDLE" -C "$APP_DIR"
chmod +x "$APP_DIR/cli/fxcmcli" "$APP_DIR/web/FxcmCli.Web"

for f in $PRESERVE; do
  cp "/tmp/fxcmweb-preserve-$(basename "$f")" "$APP_DIR/$f"
  echo "    preserved existing $f"
done

echo "==> create service user $SERVICE_USER"
id -u "$SERVICE_USER" >/dev/null 2>&1 || useradd -r -s /usr/sbin/nologin -d "$APP_DIR" "$SERVICE_USER"

mkdir -p "$APP_DIR/web/data"
chown -R "$SERVICE_USER:$SERVICE_USER" "$APP_DIR"
chmod 700 "$APP_DIR/web/data"

echo "==> install systemd unit"
cat >/etc/systemd/system/fxcmweb.service <<EOF
[Unit]
Description=fxcmcli Web Wrapper
After=network-online.target
Wants=network-online.target

[Service]
User=$SERVICE_USER
Group=$SERVICE_USER
WorkingDirectory=$APP_DIR/web
Environment=HOME=$APP_DIR/web
Environment=LD_LIBRARY_PATH=$APP_DIR/cli
Environment=FXCMCLI_BIN=$APP_DIR/cli/fxcmcli
Environment=ASPNETCORE_URLS=http://127.0.0.1:$PORT
ExecStart=$APP_DIR/web/FxcmCli.Web
Restart=always
RestartSec=3
NoNewPrivileges=true
ProtectSystem=strict
ReadWritePaths=$APP_DIR
PrivateTmp=true

[Install]
WantedBy=multi-user.target
EOF

systemctl daemon-reload
systemctl enable fxcmweb >/dev/null 2>&1
systemctl restart fxcmweb

for i in $(seq 1 20); do
  if curl -sf "http://127.0.0.1:$PORT/healthz" >/dev/null 2>&1; then break; fi
  sleep 1
done

INITIAL_PASS="$(journalctl -u fxcmweb --no-pager --output=cat | grep -oP '初始密码: \K\S+' | tail -1 || true)"

if [ "$WITH_CADDY" = "1" ]; then
  echo "==> setup caddy reverse proxy for $DOMAIN"
  if ! command -v caddy >/dev/null 2>&1; then
    apt-get update -qq
    apt-get install -y -qq debian-keyring debian-archive-keyring apt-transport-https curl >/dev/null
    curl -1sLf 'https://dl.cloudsmith.io/public/caddy/stable/gpg.key' | gpg --batch --yes --dearmor -o /usr/share/keyrings/caddy-stable-archive-keyring.gpg 2>/dev/null
    curl -1sLf 'https://dl.cloudsmith.io/public/caddy/stable/debian.deb.txt' | tee /etc/apt/sources.list.d/caddy-stable.list >/dev/null
    apt-get update -qq
    apt-get install -y -qq caddy >/dev/null
  fi
  mkdir -p /etc/caddy
  cat >/etc/caddy/Caddyfile <<EOF
$DOMAIN {
	encode gzip
	reverse_proxy 127.0.0.1:$PORT
}
EOF
  systemctl enable caddy >/dev/null 2>&1 || true
  systemctl reload caddy 2>/dev/null || systemctl restart caddy
fi

systemctl --no-pager -l status fxcmweb | head -12 || true

cat <<EOF

========================================================
 fxcmweb 安装完成: https://$DOMAIN
 服务目录: $APP_DIR (cli=$APP_DIR/cli web=$APP_DIR/web)
${INITIAL_PASS:+ 初始密码: $INITIAL_PASS}
 登录后请立即修改密码并删除:
   rm -f $APP_DIR/web/data/initial-password.txt
 日志查看: journalctl -u fxcmweb -f
========================================================
EOF
