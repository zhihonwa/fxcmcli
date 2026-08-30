# fxcmcli

[![.NET 8](https://img.shields.io/badge/.NET-8.0-512BD4?logo=dotnet)](https://dotnet.microsoft.com/)
[![Platform](https://img.shields.io/badge/platform-Windows%20%7C%20Linux%20(x64)-0078D4)](https://github.com/zhihonwa/fxcmcli)
[![License: MIT](https://img.shields.io/badge/License-MIT-yellow.svg)](LICENSE)
[![Version](https://img.shields.io/badge/version-1.1.5-blue.svg)](https://github.com/zhihonwa/fxcmcli)

简易 FXCM 账户命令行客户端，可实现基本账户管理、交易、查询等功能。基于 C# (.NET 8) 和 FXCM ForexConnect API 构建。

## 功能特性

- **多账户 Profile 管理** — 添加、列表、删除账户配置，密码 DPAPI 加密存储
- **一键登录** — 通过 `profileId` 快速切换并登录不同账户
- **品种订阅** — MT4 Demo 账户需先 `sub` 订阅品种方可交易，状态一目了然
- **实时行情** — 订阅/取消订阅品种，实时报价推送
- **完整交易** — 市价单、限价单、止损单、止盈单、修改/删除/编辑订单
- **持仓管理** — 查看持仓详情（含 riskAmount、maxWinAmount、grossPL 等）
- **双模式查询** — TableManager 本地缓存（零延迟）+ Request/Response 回退模式

## 环境依赖

| 依赖 | 版本要求 |
|------|---------|
| .NET SDK | 8.0+ |
| 操作系统 | Windows x64 / Linux x64 |
| FXCM 账户 | Demo 或 Real |
| ForexConnect 运行库 | 已包含在 `libs/` 目录 |

## 安装

```bash
# 克隆仓库
git clone https://github.com/zhihonwa/fxcmcli.git
cd fxcmcli

# 还原依赖
dotnet restore

# 编译
dotnet build

# Release 编译
dotnet build -c Release
```

编译产物位于 `bin/Release/net8.0/win-x64/publish/fxcmcli.exe`。

## Linux 编译

### 1. 准备 Linux 原生库

从 [FXCM ForexConnect API for Linux](https://www.fxcm.com/) 下载 Linux 版本，或使用已有路径：

```bash
# 复制 Linux 库到项目（Windows 上执行 Git Bash）
./copy-linux-libs.sh /path/to/ForexConnectAPI-1.6.5-Linux-x86_64
```

这会将 `.so` 文件复制到 `libs/linux-x64/` 目录。

### 2. 编译 Linux 版本

```bash
# 方式一：使用构建脚本  
chmod +x build-linux.sh
./build-linux.sh

# 方式二：直接使用 dotnet publish
dotnet publish -c Release -r linux-x64 --self-contained true
```

编译产物位于 `bin/Release/net8.0/linux-x64/publish/`。

### 3. Linux 服务器部署

```bash
# 1. 将 publish 目录传输到服务器
scp -r bin/Release/net8.0/linux-x64/publish/ user@server:/opt/fxcmcli/

# 2. 在服务器上设置权限
chmod +x /opt/fxcmcli/fxcmcli

# 3. 设置库路径（确保能找到 .so 文件）
export LD_LIBRARY_PATH=/opt/fxcmcli:$LD_LIBRARY_PATH

# 4. 运行
cd /opt/fxcmcli
./fxcmcli
```

### 4. 持久化 LD_LIBRARY_PATH（可选）

```bash
# 添加到 ~/.bashrc 或 ~/.profile
echo 'export LD_LIBRARY_PATH=/opt/fxcmcli:$LD_LIBRARY_PATH' >> ~/.bashrc
source ~/.bashrc
```

> **注意**：Linux 版本使用 AES 加密存储密码（基于用户名+机器名生成密钥），而非 Windows DPAPI。同一 Linux 用户在同一机器上可正常解密。

## Web 版（浏览器访问）

`FxcmCli.Web` 将 CLI 包装为 Web 服务：在 Linux 服务器上常驻运行，PC/手机通过浏览器使用。包含两种操作界面：

- **仪表盘**（Phase 2）：图形化行情/持仓/挂单/汇总表格、点击下单面板（市价/限价/止损单 + SL/TP）、一键平仓/保本/改单；报价经 WebSocket 实时推送并闪烁提示
- **终端**：与本地 CLI 完全一致的 xterm.js 交互终端 + 移动端快捷命令栏

### 常驻实时会话（优于 CLI 的关键能力）

仪表盘「连接」后，FXCM 会话在**服务进程内**常驻：

- 浏览器关闭/断网不影响连接，`trail` 追踪逻辑持续有效
- 同一 Profile 全局仅一条 FXCM 连接（多设备打开页面共享）
- FXCM 不允许同账号并发登录：实时会话存在时打开该 Profile 的终端会被拦截并提示

### 架构

```
浏览器 ──HTTPS/WSS──> Caddy(443/TLS) ──> FxcmCli.Web(:8080, systemd)
   │ 仪表盘: REST /api/live/* + WS /ws/live/*（进程内 SessionManager，共享源码链接编译）
   │ 终端:   WS /ws/term/{id} → 子进程 fxcmcli login <id>
                                       │ fxcore2 + .so (LD_LIBRARY_PATH=/opt/fxcmweb/cli)
                                     FXCM
```

- 空闲超时（默认 30 分钟）自动回收**终端子进程**；实时会话不受此限制
- 认证：口令 + Cookie（SameSite=Strict），登录失败限速；所有 API/WS 均要求已认证

### 一键部署

前置条件：
- 本机安装 .NET 8 SDK 与 ssh/scp（Git Bash 自带）
- SSH 密钥 `C:\Users\rockw\keys\zhihonwa.pem` 可登录服务器（默认 `ubuntu@ovm2.edmr.top`，具备 sudo 权限）
- 服务器为 Ubuntu/Debian x86_64，云控制台安全组放行 TCP 80/443

```bash
# Git Bash 中执行；默认值已按当前环境配置好
cd fxcmcli
bash deploy/deploy.sh

# 如需覆盖默认值（密钥/用户/域名/端口等）：
SSH_KEY=C:/Users/rockw/keys/zhihonwa.pem SERVER_USER=ubuntu \
APP_DIR=/opt/fxcmweb DOMAIN=ovm2.edmr.top WITH_CADDY=1 bash deploy/deploy.sh
```

脚本自动完成：linux-x64 自包含发布（CLI + Web）→ 打包 scp 上传 → 远端 `sudo` 安装 systemd 服务（专用系统用户 `fxcm`）→ 安装并配置 Caddy（自动 HTTPS/Let's Encrypt）→ 启动并输出初始密码。

重复执行即增量升级（服务器上的 `appsettings.json` 与 `web/data/` 自动保留）。

> **提示**：若 Git Bash 报 `UNPROTECTED PRIVATE KEY` 错误，在 PowerShell 执行一次：
> `icacls C:\Users\rockw\keys\zhihonwa.pem /inheritance:r /grant:r "$env:USERNAME:R"`
> 然后重试。

### 首次使用

1. 浏览器打开 `https://ovm2.edmr.top`
2. 输入初始密码（部署输出中有；也可 `journalctl -u fxcmweb | grep '初始密码'` 查询）
3. 右上角 🔑 **立即修改密码**，并在服务器删除 `web/data/initial-password.txt`
4. 无 Profile 时点击「＋ 新建 Profile 向导」，直接在网页终端里按提示完成账号配置
5. 仪表盘选择 Profile → 「连接」→ 实时行情/持仓即出，点「＋ 新订单」交易
6. 终端 Tab 与 CLI 命令完全一致；底部快捷栏一键发送 `tr / of / acc / close all` 等

### Live API（结构化接口摘要）

| 端点 | 说明 |
|------|------|
| `GET /api/live/sessions` | 常驻会话列表及状态 |
| `POST /api/live/{id}/connect` · `DELETE /api/live/{id}` | 建立 / 断开常驻连接 |
| `GET /api/live/{id}/overview[?allOffers=1]` | 账户+行情+持仓+挂单+汇总 快照 |
| `GET /api/live/{id}/info/{tradeId}` | 单笔详情（含 riskAmount/maxWin） |
| `POST /api/live/{id}/order` | 下单 `{side,type,instrument,amount,rate?,stop?,limit?}` |
| `POST /api/live/{id}/close` | 平仓 `{target: tradeId\|orderId\|品种\|"all", amount?}` |
| `POST /api/live/{id}/modify` | 改 SL/TP `{tradeId,stop?,limit?}`（自动删旧建新） |
| `POST /api/live/{id}/breakeven[?target=]` | 保本（含点差） |
| `POST /api/live/{id}/orders/edit` · `DELETE /api/live/{id}/orders/{oid}` | 编辑/删除挂单 |
| `POST /api/live/{id}/subscribe` | 品种订阅切换 `{instrument,on}` |
| `WS /ws/live/{id}` | 推送 prices(1s)/accounts(3s)/trades(5s) |

### 配置（环境变量）

| 变量 | 默认 | 说明 |
|------|------|------|
| `FXCMCLI_BIN` | `<base>/../cli/fxcmcli` | fxcmcli 可执行文件路径 |
| `FXCMCLI_SETTINGS` | `<cli目录>/appsettings.json` | Profile 配置文件 |
| `FXCMWEB_PASSWORD` | （无） | 设置后覆盖存储的口令哈希 |
| `FXCMWEB_IDLE_MINUTES` | `30` | 会话空闲回收时间 |
| `FXCMWEB_DATA_DIR` | `<web>/data` | 口令哈希/密钥存放目录 |
| `ASPNETCORE_URLS` | systemd 中设为 127.0.0.1:8080 | 监听地址 |

### 本地开发/测试

```bash
dotnet build fxcmcli.sln -c Release
pwsh test/smoke.ps1     # 冒烟测试：认证/WS流/进程退出检测/交互回环
```

Windows 下本地调试：设置 `FXCMCLI_BIN` 指向 `pub-win/fxcmcli.exe` 后运行 Web 项目即可。

## Quick Start

> 还没有 Demo 账户？先去 [FXCM 注册](https://www.fxcm.com/uk/free-demo-account/) 一个。

### Step 1: 添加 Profile 并获取 ID

```bash
fxcmcli add profile mydemo
# 按提示输入账号、密码、类型（Demo/Real）

fxcmcli ls
# 记下 profileId，例如 7
```

### Step 2: 登录并订阅品种

> **MT4 Demo 账户的品种默认为 ViewOnly (V)，必须先订阅为 Tradable (T) 才能交易。**

```bash
fxcmcli login 7
```

```
fxcm> of                         # 查看品种状态（Status 列: T/V/D）
=== Offers ===
Instrument          Bid        Ask   Spread   MinAmt  MinMargin  Status
------------------------------------------------------------------
EUR/USD         1.17270    1.17282      1.2     1000       0.09  V
GBP/USD         1.35406    1.35421      1.5     1000       0.07  V

fxcm> sub EUR/USD               # 订阅为 Tradable
Subscribed EUR/USD for trading.

fxcm> sub GBP/USD
Subscribed GBP/USD for trading.

fxcm> of                         # 确认状态变为 T
=== Offers ===
Instrument          Bid        Ask   Spread   MinAmt  MinMargin  Status
------------------------------------------------------------------
EUR/USD         1.17270    1.17282      1.2     1000       0.09  T
GBP/USD         1.35406    1.35421      1.5     1000       0.07  T

fxcm> q                         # 退出
```

### Step 3: 更新 WatchList（可选）

在交互会话中用 `of add` 命令管理 watchlist，无需手工编辑配置文件：

```
fxcm> of add EUR/USD GBP/USD    # 添加到 watchlist
fxcm> of                        # 查看 watchlist 中的品种
fxcm> of remove USD/CHF         # 从 watchlist 移除
fxcm> of clean                  # 清空 watchlist
```

变更自动持久化到 `appsettings.json`。

### Step 4: 正式登录并交易

```bash
fxcmcli login 7
```

```
fxcm> h                         # 查看所有命令
fxcm> acc                       # 查看账户
fxcm> buy EUR/USD 1000          # 买入
fxcm> tr                        # 查看持仓
fxcm> close all                 # 全部平仓
fxcm> q
```

## 交互式命令

登录成功后进入 `fxcm>` 交互式会话，支持以下命令：

### 查询

| 命令 | 别名 | 说明 |
|------|------|------|
| `accounts` | `acc` | 查看账户信息（余额、净值、已用保证金、盈亏） |
| `offers` | `of` | 查看 watchlist 中的报价（Status: T=Tradable, V=ViewOnly, D=Disable） |
| `of all` | | 查看所有品种报价 |
| `of add <instr> [...]` | | 添加品种到 watchlist（自动持久化） |
| `of remove <instr> [...]` | | 从 watchlist 移除品种（自动持久化） |
| `of clean` | | 清空 watchlist（自动持久化） |
| `orders [instr]` | `ord` | 查看挂单（可按品种过滤） |
| `trades [instr]` | `tr` | 查看持仓（可按品种过滤） |
| `closed [instr] [num]` | `cl` | 查看已平仓交易 |
| `getinfo <id>` | `gi` | 查看交易/订单详细信息 |
| `summary` | `sum` | 按品种汇总持仓 |

### 品种订阅

> MT4 Demo 账户的品种默认状态为 V (ViewOnly)，需先订阅才能交易。

| 命令 | 说明 |
|------|------|
| `sub <instr>` | 订阅品种，将其状态从 V/D 改为 T (Tradable) |
| `unsub <instr>` | 取消订阅，将状态从 T 改为 V (ViewOnly) |

订阅后，`of` 命令的 Status 列会从 `V` 变为 `T`，此时即可正常交易。

### 交易

| 命令 | 说明 |
|------|------|
| `buy [limit\|stop] <instr> <amount> [rate] [stop] [limit]` | 买入开仓 |
| `sell [limit\|stop] <instr> <amount> [rate] [stop] [limit]` | 卖出开仓 |
| `close [<id\|instr\|all> [amount]]` | 平仓/平全部位 |
| `modify <tradeId> stop=<X> [limit=<X>]` | 修改止损/止盈 |
| `delete <orderId>` | 删除挂单 |
| `edit <orderId> [rate=X] [stop=X] [limit=X] [amount=X]` | 编辑挂单 |

### 其他

| 命令 | 说明 |
|------|------|
| `status` | 查看会话状态 |
| `help` / `h` | 显示帮助 |
| `exit` / `quit` / `q` | 退出程序 |

### 示例会话

```
fxcm> tr
=== Trades ===
TradeID      Instrument   BuySell   Amount         PL   OpenRate OpenTime
------------------------------------------------------------------------
224378779    GBP/USD      B        3000      -4.47    1.35365 04/26 00:24:42

fxcm> gi 224378779
=== Trade Info: 224378779 ===
  Instrument  : GBP/USD
  Buy/Sell    : B
  Amount      : 3000
  riskAmount  : 10.95
  maxWinAmount: 28.95
  grossPL     : -4.47
  opentime    : 2026-04-26 00:24:42
  openrate    : 1.35365
  stoploss    : 1.35000 (#541586712)
  takeprofit  : 1.36300 (#541586714)

fxcm> modify 224378779 stop=1.345 limit=1.36
Deleting existing order 541586712...
Deleting existing order 541586714...
Setting stoploss for trade 224378779: stop=1.345...
Stoploss set.
Setting takeprofit for trade 224378779: limit=1.36...
Takeprofit set.

fxcm> buy EUR/USD 1000
Placing market order: Buy EUR/USD Amount=1000...
Order placed. TradeID=224379001

fxcm> close 224379001
Closing trade 224379001...
Trade closed.
```

### 品种名称

接受 `<instr>` 的命令同时支持品种名和 OfferID：

```
fxcm> buy EUR/USD 1000
fxcm> buy 1 1000
```

## 顶层命令

| 命令 | 说明 |
|------|------|
| `fxcmcli add profile <name>` | 创建账户配置（交互式输入账号/密码/类型） |
| `fxcmcli ls` | 列出所有配置 |
| `fxcmcli remove profile` | 交互式删除配置（需确认） |
| `fxcmcli login <profileId>` | 登录并进入交互会话 |
| `fxcmcli v` | 显示版本信息 |
| `fxcmcli help` / `fxcmcli h` | 显示帮助（含 Quick Start） |

## 配置文件

`appsettings.json` 存储账户 Profile 和 WatchList：

```json
{
  "profiles": [
    {
      "profileId": 0,
      "profileName": "mydemo",
      "accNum": "YOUR_ACCOUNT",
      "encPassword": "DPAPI_ENCRYPTED_STRING",
      "accountType": "Demo",
      "platform": "TS2",
      "connectionUrl": "http://www.fxcorporate.com/Hosts.jsp",
      "watchList": [ "USD/JPY", "USD/CHF", "EUR/USD", "GBP/USD" ]
    }
  ]
}
```

> **安全提示**：密码使用 Windows DPAPI（`ProtectedData`）按当前用户加密，仅在同一 Windows 用户账户下可解密。`appsettings.json` 包含敏感信息，已在 `.gitignore` 中排除。

## 项目结构

```
fxcmcli/
├── Program.cs              入口点，CLI 命令分发
├── FxcmConfig.cs           配置类（appsettings.json + 命令行参数）
├── ProfileManager.cs       多 Profile 管理（DPAPI/AES 加密、CRUD）
├── SessionManager.cs       会话管理（登录/登出/TableManager/交易查找）
├── ResponseHandler.cs      响应处理（7 种表类型 + 实时推送）
├── TableManager.cs         本地表缓存（TableRow 迭代 + 品种查找）
├── CommandHandler.cs       交互式命令处理（30+ 命令）
├── appsettings.json        运行时配置（Profile + WatchList）
├── fxcmcli.csproj          项目配置（.NET 8 + fxcore2 + 跨平台支持）
├── fxcore2.dll             FXCM ForexConnect 托管互操作程序集
├── build-linux.sh          Linux 构建脚本
├── copy-linux-libs.sh      Linux 库复制脚本
└── libs/                   原生运行时依赖
    ├── ForexConnectShim.dll
    ├── pricehistorymgr_netcore.dll
    ├── quotesmgr2_netcore.dll
    ├── native/             Windows C++ 运行时 DLL（60+ 文件）
    └── linux-x64/          Linux C++ 运行时 .so（需复制）
```

## 架构设计

- **双模式查询** — TableManager 本地缓存（零延迟），自动回退至 Request/Response 模式
- **品种名解析** — 支持 `EUR/USD` 格式，通过 TableManager 自动映射为 OfferID
- **品种订阅检测** — 交易前自动检测 `SubscriptionStatus`，未订阅品种提示 `sub` 命令
- **异步请求/响应** — `SendRequestAndWait` 通过 `EventWaitHandle` 按 requestId 匹配响应
- **关联订单查找** — `FindLinkedOrders` 通过 `TradeID` 关联查找 stop/limit 订单，双模式支持
- **安全修改** — `modify` 命令自动删除已有 stop/limit 订单后再创建，避免冲突
- **跨平台加密** — Windows 使用 DPAPI，Linux 使用 AES（基于用户名+机器名生成密钥）

## 贡献指南

1. Fork 本仓库
2. 创建功能分支：`git checkout -b feature/my-feature`
3. 提交更改：`git commit -m 'Add my feature'`
4. 推送分支：`git push origin feature/my-feature`
5. 提交 Pull Request

## 许可证

本项目基于 [MIT License](LICENSE) 开源。

FXCM ForexConnect API 的使用受 FXCM 服务条款约束，请参阅 FXCM 官方说明。
