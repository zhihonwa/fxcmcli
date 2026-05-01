# fxcmcli

[![.NET 8](https://img.shields.io/badge/.NET-8.0-512BD4?logo=dotnet)](https://dotnet.microsoft.com/)
[![Platform](https://img.shields.io/badge/platform-Windows%20x64%20%7C%20Linux%20x64-blue)](https://github.com/zhihonwa/fxcmcli)
[![License: MIT](https://img.shields.io/badge/License-MIT-yellow.svg)](LICENSE)
[![Version](https://img.shields.io/badge/version-1.1.0-blue.svg)](https://github.com/zhihonwa/fxcmcli)

简易 FXCM 账户命令行客户端，可实现基本账户管理、交易、查询等功能。基于 C# (.NET 8) 和 FXCM ForexConnect API 构建。支持 **Windows x64** 和 **Linux x64**。

## 功能特性

- **跨平台** — 同时支持 Windows x64 和 Linux x64（Ubuntu 20.04+）
- **多账户 Profile 管理** — 添加、列表、删除账户配置，密码加密存储（Windows: DPAPI, Linux: AES-256-GCM）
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
| 操作系统 | Windows x64 或 Linux x64 (glibc 2.31+, Ubuntu 20.04+) |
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

编译产物位于 `bin/Release/net8.0/fxcmcli.exe`。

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
├── ProfileManager.cs       多 Profile 管理（DPAPI 加密、CRUD）
├── SessionManager.cs       会话管理（登录/登出/TableManager/交易查找）
├── ResponseHandler.cs      响应处理（7 种表类型 + 实时推送）
├── TableManager.cs         本地表缓存（TableRow 迭代 + 品种查找）
├── CommandHandler.cs       交互式命令处理（30+ 命令）
├── appsettings.json        运行时配置（Profile + WatchList）
├── fxcmcli.csproj          项目配置（.NET 8 + fxcore2 + DPAPI）
├── fxcore2.dll             FXCM ForexConnect 托管互操作程序集
└── libs/                   原生运行时依赖
    ├── ForexConnectShim.dll
    ├── pricehistorymgr_netcore.dll
    ├── quotesmgr2_netcore.dll
    └── native/             C++ 运行时 DLL（60+ 文件）
```

## 架构设计

- **双模式查询** — TableManager 本地缓存（零延迟），自动回退至 Request/Response 模式
- **品种名解析** — 支持 `EUR/USD` 格式，通过 TableManager 自动映射为 OfferID
- **品种订阅检测** — 交易前自动检测 `SubscriptionStatus`，未订阅品种提示 `sub` 命令
- **异步请求/响应** — `SendRequestAndWait` 通过 `EventWaitHandle` 按 requestId 匹配响应
- **关联订单查找** — `FindLinkedOrders` 通过 `TradeID` 关联查找 stop/limit 订单，双模式支持
- **安全修改** — `modify` 命令自动删除已有 stop/limit 订单后再创建，避免冲突
- **DPAPI 加密** — Profile 密码使用 Windows `ProtectedData` 加密，绑定当前用户

## 贡献指南

1. Fork 本仓库
2. 创建功能分支：`git checkout -b feature/my-feature`
3. 提交更改：`git commit -m 'Add my feature'`
4. 推送分支：`git push origin feature/my-feature`
5. 提交 Pull Request

## 许可证

本项目基于 [MIT License](LICENSE) 开源。

FXCM ForexConnect API 的使用受 FXCM 服务条款约束，请参阅 FXCM 官方说明。
