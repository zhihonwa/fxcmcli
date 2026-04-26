# fxcmcli

FXCM ForexConnect API CLI client built with C# (.NET 8).

A command-line interface for connecting to FXCM trading servers, querying account/market data, placing orders, and managing positions.

## Prerequisites

- .NET 8 SDK
- FXCM trading account (Demo or Real)
- FXCM ForexConnect native libraries (included in `libs/`)

## Configuration

Edit `appsettings.json` with your FXCM credentials:

```json
{
  "Login": "YOUR_ACCOUNT",
  "Password": "YOUR_PASSWORD",
  "ConnectionUrl": "http://www.fxcorporate.com/Hosts.jsp",
  "ConnectionType": "Demo"
}
```

Alternatively, pass credentials via command-line arguments:

```
fxcmcli --login D123456789 --password mypass --type Demo
```

### CLI Options

| Option | Short | Description |
|--------|-------|-------------|
| `--login` | `-l` | FXCM account login |
| `--password` | `-p` | FXCM account password |
| `--url` | `-u` | Connection URL |
| `--type` | `-t` | Connection type: `Demo` or `Real` |
| `--help` | `-h` | Show help |

## Build

```
dotnet build
```

## Run

```
dotnet run -- --login YOUR_ACCOUNT --password YOUR_PASSWORD
```

## Commands

### Query

| Command | Alias | Description |
|---------|-------|-------------|
| `accounts` | `acc` | List account info (Balance, Equity, UsedMargin, PL) |
| `offers` | `of` | List current quotes (Bid, Ask, High, Low) |
| `orders` | `ord` | List pending orders (with Stop/Limit) |
| `trades` | `tr` | List open positions (with GrossPL, UsedMargin) |
| `closed` | `cl` | List closed trades |
| `messages` | `msg` | List messages |
| `summary` | `sum` | List position summary by instrument |
| `find <table> <col> <val>` | | Search table rows by column value |

### Trading

| Command | Description |
|---------|-------------|
| `buy <instr> <amount> [rate]` | Open buy position (market or limit entry) |
| `sell <instr> <amount> [rate]` | Open sell position (market or limit entry) |
| `stopentry <instr> <amt> <rate> [Buy\|Sell]` | Create stop entry order |
| `els <instr> <amt> <rate> <stop> [limit]` | Create ELS (Entry+Limit+Stop) order |
| `close <tradeId> <amount>` | Close a position |
| `delete <orderId>` | Delete a pending order |
| `edit <orderId> [rate=X] [stop=X] [limit=X] [amount=X]` | Edit a pending order |
| `trail <orderId> <trailStep>` | Set trailing stop (0 to disable) |
| `netclose <instr> <amt> [Buy\|Sell]` | Net quantity close |
| `netstoplimit <instr> <B\|S> <rate> [stop] [limit]` | Net quantity stop/limit order |
| `joinoco <id1> <id2> [id3...]` | Join orders into OCO group |
| `joinoto <id1> <id2> [id3...]` | Join orders into OTO group |
| `removegroup <orderId>` | Remove order from contingency group |

### Subscription

| Command | Description |
|---------|-------------|
| `subscribe <instr>` | Enable trading for an instrument |
| `unsubscribe <instr>` | Set instrument to view-only |
| `live [off]` | Toggle real-time quote display |

### Data & Info

| Command | Description |
|---------|-------------|
| `history <instr> [tf] [bars]` | Request historical price data |
| `permissions [instr]` | Show trading permissions and settings |
| `commission <instr> <B\|S> <amt> [rate]` | Calculate commission |
| `rollover <instr>` | Show rollover/swap rates |
| `report <accountId> [fmt] [lang]` | Get account report URL |
| `confirm <messageId>` | Confirm/acknowledge a message |
| `status` | Show session status |

### Other

| Command | Description |
|---------|-------------|
| `help` | Show help message |
| `exit` | Exit the application |

### Instrument Names

Commands that accept `<instr>` support both OfferID and instrument name format:

```
fxcm> buy EUR/USD 1000
fxcm> buy 1 1000
```

### Timeframes

For the `history` command: `m1`, `m5`, `m15`, `m30`, `H1`, `H2`, `H4`, `H6`, `H8`, `D1`, `W1`, `MN`

## Project Structure

```
fxcmcli/
├── Program.cs              Entry point
├── FxcmConfig.cs           Configuration (appsettings.json + CLI args)
├── SessionManager.cs       Session management (login/logout/TableManager)
├── ResponseHandler.cs      Response handler (7 table types + live updates)
├── TableManager.cs         Local table cache (TableRow iteration + lookup)
├── CommandHandler.cs       CLI command handler (30+ commands)
├── appsettings.json        Login credentials config
├── fxcmcli.csproj          Project config (.NET 8 + fxcore2)
├── fxcore2.dll             FXCM ForexConnect managed interop assembly
└── libs/                   Native runtime dependencies
    ├── ForexConnectShim.dll
    ├── pricehistorymgr_netcore.dll
    ├── quotesmgr2_netcore.dll
    └── native/             C++ runtime DLLs (60+ files)
```

## Architecture

- **Dual-mode queries**: TableManager local cache (zero latency) with fallback to request/response mode
- **Instrument name resolution**: Supports `EUR/USD` format, auto-resolves to OfferID via TableManager
- **Async request/response**: `SendRequestAndWait` matches responses by requestId with `EventWaitHandle`
- **Live update control**: `LiveQuotesEnabled` toggle for `onTablesUpdates` output
- **Commission/Rollover**: Uses correct row types (`O2GOfferTableRow`/`O2GAccountTableRow` for Commission, `O2GOfferRow`/`O2GAccountRow` for Rollover)

## License

This project uses the FXCM ForexConnect API. Refer to FXCM's terms of service for usage restrictions.
