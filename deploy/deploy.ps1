#Requires -Version 7
<# One-click deploy: publish linux-x64, upload, install systemd service on server. #>
param(
    [string]$Server = 'ovm2.edmr.top',
    [string]$ServerUser = 'ubuntu',
    [int]$SshPort = 22,
    [string]$SshKey = 'C:\Users\rockw\keys\zhihonwa.pem',
    [string]$AppDir = '/opt/fxcmweb',
    [string]$Domain = '',
    [switch]$NoCaddy,
    [int]$FxcmWebPort = 8080
)
$ErrorActionPreference = 'Stop'
if (-not $Domain) { $Domain = $Server }
$withCaddy = if ($NoCaddy) { '0' } else { '1' }

$Root = Split-Path $PSScriptRoot -Parent
$Out = Join-Path $Root '.deploy-out'
Remove-Item -Recurse -Force $Out -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force "$Out/pkg" | Out-Null

$common = @()
if ($SshKey) { $common += @('-i', $SshKey) }
$common += @('-P', "$SshPort", '-o', 'StrictHostKeyChecking=accept-new')
$sshArgs = @(); if ($SshKey) { $sshArgs += @('-i', $SshKey) }
$sshArgs += @('-p', "$SshPort", '-o', 'StrictHostKeyChecking=accept-new')

Write-Host "==> [1/5] publish fxcmcli (linux-x64)"
dotnet publish "$Root/fxcmcli.csproj" -c Release -r linux-x64 --self-contained -o "$Out/pkg/cli"
if ($LASTEXITCODE -ne 0) { throw 'publish fxcmcli failed' }

Write-Host "==> [2/5] publish FxcmCli.Web (linux-x64)"
dotnet publish "$Root/FxcmCli.Web/FxcmCli.Web.csproj" -c Release -r linux-x64 --self-contained -o "$Out/pkg/web"
if ($LASTEXITCODE -ne 0) { throw 'publish web failed' }

Write-Host "==> [3/5] pack bundle"
tar -czf "$Out/fxcmweb-bundle.tar.gz" -C "$Out/pkg" .
Get-Item "$Out/fxcmweb-bundle.tar.gz" | ForEach-Object { '{0}  {1:N1} MB' -f $_.Name, ($_.Length / 1MB) }

Write-Host "==> [4/5] upload to $ServerUser@$Server"
scp @common "$Out/fxcmweb-bundle.tar.gz" "${ServerUser}@${Server}:/tmp/"
if ($LASTEXITCODE -ne 0) { throw 'scp bundle failed' }
scp @common "$Root/deploy/install-fxcmweb.sh" "${ServerUser}@${Server}:/tmp/"
if ($LASTEXITCODE -ne 0) { throw 'scp installer failed' }

Write-Host "==> [5/5] remote install (sudo)"
$remote = "sudo APP_DIR='$AppDir' DOMAIN='$Domain' WITH_CADDY='$withCaddy' FXCMWEB_PORT='$FxcmWebPort' bash /tmp/install-fxcmweb.sh /tmp/fxcmweb-bundle.tar.gz"
ssh @sshArgs "${ServerUser}@${Server}" $remote
if ($LASTEXITCODE -ne 0) { throw 'remote install failed' }

$keyPart = if ($SshKey) { "-i $SshKey " } else { '' }
Write-Host @"

========================================================
 部署完成
 访问地址: https://$Domain
 初始密码查询:
   ssh ${keyPart}${ServerUser}@${Server} "journalctl -u fxcmweb --output=cat | grep '初始密码'"
 登录后请立即在页面右上角修改密码。
 常用运维:
   ssh ${keyPart}${ServerUser}@${Server} systemctl status fxcmweb
   ssh ${keyPart}${ServerUser}@${Server} journalctl -u fxcmweb -f
 增量更新: powershell -File deploy/deploy.ps1
========================================================
"@
