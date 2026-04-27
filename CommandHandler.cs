#nullable enable
using System;
using System.Collections.Generic;
using fxcore2;

namespace FxcmCli
{
    public class CommandHandler
    {
        private readonly SessionManager _sessionManager;
        private readonly List<string> _watchList;
        private readonly int _profileId;

        public CommandHandler(SessionManager sessionManager, List<string> watchList, int profileId = -1)
        {
            _sessionManager = sessionManager;
            _watchList = watchList;
            _profileId = profileId;
        }

        public void Run()
        {
            while (true)
            {
                Console.Write("\nfxcm> ");
                var input = Console.ReadLine();
                if (input == null) break;

                var parts = input.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length == 0) continue;

                var command = parts[0].ToLower();
                var args = parts.Length > 1 ? parts[1..] : Array.Empty<string>();

                try
                {
                    switch (command)
                    {
                        case "help":
                        case "h":
                            PrintHelp();
                            break;
                        case "accounts":
                        case "acc":
                            QueryAccounts();
                            break;
                        case "offers":
                        case "of":
                            QueryOffers(args);
                            break;
                        case "orders":
                        case "ord":
                            QueryOrders(args);
                            break;
                        case "trades":
                        case "tr":
                            QueryTrades(args);
                            break;
                        case "closed":
                        case "cl":
                            QueryClosedTrades(args);
                            break;

                        case "summary":
                        case "sum":
                            QuerySummary();
                            break;
                        case "getinfo":
                        case "gi":
                            GetInfo(args);
                            break;
                        case "buy":
                            CreateOrder(Constants.Buy, args);
                            break;
                        case "sell":
                            CreateOrder(Constants.Sell, args);
                            break;
                        case "close":
                            CloseCommand(args);
                            break;
                        case "modify":
                        case "mod":
                            ModifyTrade(args);
                            break;
                        case "trail":
                            SetTrailingStop(args);
                            break;
                        case "delete":
                        case "del":
                            DeleteOrder(args);
                            break;
                        case "edit":
                            EditOrder(args);
                            break;
                        case "sub":
                            SubscribeOffer(args);
                            break;
                        case "unsub":
                            UnsubscribeOffer(args);
                            break;
                        case "status":
                            PrintStatus();
                            break;
                        case "exit":
                        case "quit":
                        case "q":
                            return;
                        default:
                            Console.WriteLine($"unknown command: {command}. type 'help' for available commands.");
                            break;
                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"error: {ex.Message}");
                }
            }
        }

        // --- 查询命令（优先使用 TableManager，否则 fallback 到请求模式）---

        private void QueryAccounts()
        {
            if (_sessionManager.TableManager != null)
            {
                _sessionManager.TableManager.PrintAccounts();
            }
            else
            {
                _sessionManager.RefreshTable(O2GTableType.Accounts);
            }
        }

        private void QueryOffers(string[] args)
        {
            if (args.Length > 0 && !args[0].Equals("all", StringComparison.OrdinalIgnoreCase))
            {
                switch (args[0].ToLower())
                {
                    case "add":
                        WatchListAdd(args);
                        return;
                    case "remove":
                    case "rm":
                        WatchListRemove(args);
                        return;
                    case "clean":
                        WatchListClean();
                        return;
                    default:
                        break;
                }
            }

            var showAll = args.Length > 0 && args[0].Equals("all", StringComparison.OrdinalIgnoreCase);
            var filter = showAll ? null : _watchList;

            if (_sessionManager.TableManager != null)
            {
                _sessionManager.TableManager.PrintOffers(filter);
            }
            else
            {
                _sessionManager.RefreshTable(O2GTableType.Offers, filter);
            }
        }

        private void WatchListAdd(string[] args)
        {
            if (args.Length < 2)
            {
                Console.WriteLine("Usage: of add <instrument> [instrument2 ...]");
                return;
            }

            var changed = false;
            for (int i = 1; i < args.Length; i++)
            {
                var instr = args[i];
                if (_watchList.Exists(w => string.Equals(w, instr, StringComparison.OrdinalIgnoreCase)))
                {
                    Console.WriteLine($"  {instr} already in watchlist.");
                    continue;
                }
                _watchList.Add(instr);
                Console.WriteLine($"  + {instr}");
                changed = true;
            }

            if (changed) SaveWatchList();
        }

        private void WatchListRemove(string[] args)
        {
            if (args.Length < 2)
            {
                Console.WriteLine("Usage: of remove <instrument> [instrument2 ...]");
                return;
            }

            var changed = false;
            for (int i = 1; i < args.Length; i++)
            {
                var instr = args[i];
                var idx = _watchList.FindIndex(w => string.Equals(w, instr, StringComparison.OrdinalIgnoreCase));
                if (idx < 0)
                {
                    Console.WriteLine($"  {instr} not in watchlist.");
                    continue;
                }
                _watchList.RemoveAt(idx);
                Console.WriteLine($"  - {instr}");
                changed = true;
            }

            if (changed) SaveWatchList();
        }

        private void WatchListClean()
        {
            if (_watchList.Count == 0)
            {
                Console.WriteLine("  Watchlist is already empty.");
                return;
            }

            Console.WriteLine($"  Removing {_watchList.Count} item(s) from watchlist.");
            _watchList.Clear();
            SaveWatchList();
        }

        private void SaveWatchList()
        {
            if (_profileId < 0)
            {
                Console.WriteLine("  (Watchlist change not persisted: no profileId available)");
                return;
            }

            var settings = ProfileManager.LoadSettings();
            var profile = ProfileManager.FindProfile(settings, _profileId);
            if (profile == null)
            {
                Console.WriteLine("  (Watchlist change not persisted: profile not found)");
                return;
            }

            profile.WatchList = new List<string>(_watchList);
            ProfileManager.SaveSettings(settings);
        }

        private void QueryOrders(string[] args)
        {
            var instrument = args.Length > 0 ? args[0] : null;

            if (_sessionManager.TableManager != null)
            {
                _sessionManager.TableManager.PrintOrders(instrument);
            }
            else
            {
                _sessionManager.ResponseHandler.OrderInstrumentFilter = instrument;
                _sessionManager.RefreshTable(O2GTableType.Orders);
                _sessionManager.ResponseHandler.OrderInstrumentFilter = null;
            }
        }

        private void QueryTrades(string[] args)
        {
            var instrument = args.Length > 0 ? args[0] : null;

            if (_sessionManager.TableManager != null)
            {
                _sessionManager.TableManager.PrintTrades(instrument);
            }
            else
            {
                _sessionManager.RefreshTable(O2GTableType.Trades, tradeInstrument: instrument);
            }
        }

        private void QueryClosedTrades(string[] args)
        {
            var instrument = args.Length > 0 ? args[0] : null;
            var num = 0;
            if (args.Length > 1) int.TryParse(args[1], out num);
            // 如果第一个参数是数字，则视为 num 而非 instrument
            if (args.Length == 1 && int.TryParse(args[0], out num))
            {
                instrument = null;
            }

            if (_sessionManager.TableManager != null)
            {
                _sessionManager.TableManager.PrintClosedTrades(instrument, num);
            }
            else
            {
                _sessionManager.ResponseHandler.ClosedTradeInstrumentFilter = instrument;
                _sessionManager.ResponseHandler.ClosedTradeLimit = num;
                _sessionManager.RefreshTable(O2GTableType.ClosedTrades);
                _sessionManager.ResponseHandler.ClosedTradeInstrumentFilter = null;
                _sessionManager.ResponseHandler.ClosedTradeLimit = 0;
            }
        }

        private void QuerySummary()
        {
            if (_sessionManager.TableManager != null)
            {
                _sessionManager.TableManager.PrintSummary();
            }
            else
            {
                // Summary 不支持 createRefreshTableRequest，从 Trades 自行计算
                _sessionManager.PrintSummaryFromTrades();
            }
        }

        private void GetInfo(string[] args)
        {
            if (args.Length < 1)
            {
                Console.WriteLine("uage: getinfo <tradeId|orderId>");
                return;
            }

            var id = args[0];

            if (_sessionManager.TableManager != null)
            {
                var tradesTable = (O2GTradesTable?)_sessionManager.TableManager.GetTable(O2GTableType.Trades);
                O2GTradeTableRow tradeRow;
                if (tradesTable != null && tradesTable.findRow(id, out tradeRow))
                {
                    var instrument = _sessionManager.TableManager.FindInstrument(tradeRow.OfferID) ?? tradeRow.OfferID;
                    var grossPL = CalcFloatingPL(tradeRow.OfferID, instrument, tradeRow.BuySell, tradeRow.Amount, tradeRow.OpenRate);
                    PrintTradeInfo(id, instrument, tradeRow.BuySell, tradeRow.Amount, tradeRow.OpenRate, tradeRow.OpenTime, grossPL);
                    return;
                }

                var ordersTable = (O2GOrdersTable?)_sessionManager.TableManager.GetTable(O2GTableType.Orders);
                O2GOrderTableRow orderRow;
                if (ordersTable != null && ordersTable.findRow(id, out orderRow))
                {
                    var instrument = _sessionManager.TableManager.FindInstrument(orderRow.OfferID) ?? orderRow.OfferID;
                    Console.WriteLine($"\n=== Order Info: {id} ===");
                    Console.WriteLine($"  Instrument  : {instrument}");
                    Console.WriteLine($"  Type        : {orderRow.Type}");
                    Console.WriteLine($"  Buy/Sell    : {orderRow.BuySell}");
                    Console.WriteLine($"  Amount      : {orderRow.Amount}");
                    Console.WriteLine($"  Rate        : {(orderRow.Rate > 0 ? orderRow.Rate.ToString("F5") : "market")}");
                    Console.WriteLine($"  stoploss    : {(orderRow.Stop > 0 ? orderRow.Stop.ToString("F5") : "none")}");
                    Console.WriteLine($"  takeprofit  : {(orderRow.Limit > 0 ? orderRow.Limit.ToString("F5") : "none")}");
                    Console.WriteLine($"  Status      : {orderRow.Status}");
                    return;
                }

                Console.WriteLine($"error: ID '{id}' not found in trades or orders.");
            }
            else
            {
                var tradeInfo = _sessionManager.FindTradeInfo(id);
                if (tradeInfo != null)
                {
                    var instrument = _sessionManager.FindInstrumentByOfferId(tradeInfo.OfferId) ?? tradeInfo.OfferId;
                    var grossPL = CalcFloatingPL(tradeInfo.OfferId, instrument, tradeInfo.BuySell, tradeInfo.Amount, tradeInfo.OpenRate);
                    PrintTradeInfo(id, instrument, tradeInfo.BuySell, tradeInfo.Amount, tradeInfo.OpenRate, tradeInfo.OpenTime, grossPL);
                    return;
                }

                Console.WriteLine($"error: ID '{id}' not found. (TableManager not available, limited info in fallback mode)");
            }
        }

        private void PrintTradeInfo(string id, string instrument, string buySell, int amount, double openRate, DateTime openTime, double grossPL)
        {
            double stopRate = 0, limitRate = 0;
            string? stopOrderId = null, limitOrderId = null;
            var linkedOrders = _sessionManager.FindLinkedOrders(id);
            foreach (var ord in linkedOrders)
            {
                if (ord.Type == "S" || ord.Type == "SE") { stopRate = ord.Rate; stopOrderId = ord.OrderId; }
                else if (ord.Type == "L" || ord.Type == "LE") { limitRate = ord.Rate; limitOrderId = ord.OrderId; }
            }
            Console.WriteLine($"\n=== Trade Info: {id} ===");
            Console.WriteLine($"  Instrument  : {instrument}");
            Console.WriteLine($"  Buy/Sell    : {buySell}");
            Console.WriteLine($"  Amount      : {amount}");
            Console.WriteLine($"  riskAmount  : {(stopRate > 0 ? (amount * Math.Abs(openRate - stopRate)).ToString("F2") : "none")}");
            Console.WriteLine($"  maxWinAmount: {(limitRate > 0 ? (amount * Math.Abs(limitRate - openRate)).ToString("F2") : "none")}");
            Console.WriteLine($"  grossPL     : {grossPL:F2}");
            Console.WriteLine($"  opentime    : {openTime:yyyy-MM-dd HH:mm:ss}");
            Console.WriteLine($"  openrate    : {openRate:F5}");
            Console.WriteLine($"  stoploss    : {(stopRate > 0 ? stopRate.ToString("F5") : "none")}{(stopOrderId != null ? $" (#{stopOrderId})" : "")}");
            Console.WriteLine($"  takeprofit  : {(limitRate > 0 ? limitRate.ToString("F5") : "none")}{(limitOrderId != null ? $" (#{limitOrderId})" : "")}");
        }

        // --- 交易命令 ---

        private void CreateOrder(string buySell, string[] args)
        {
            if (args.Length < 2)
            {
                Console.WriteLine($"usage: {buySell.ToLower()} [limit|stop] <instr> <amount> [rate] [stop] [limit]");
                Console.WriteLine();
                Console.WriteLine("examples:");
                Console.WriteLine($"  {buySell.ToLower()} EUR/USD 1              Market order");
                Console.WriteLine($"  {buySell.ToLower()} limit EUR/USD 1 1.1500  Limit entry at 1.15");
                Console.WriteLine($"  {buySell.ToLower()} limit EUR/USD 1 1.1500 1.1400  Limit entry with stop");
                Console.WriteLine($"  {buySell.ToLower()} limit EUR/USD 1 1.1500 1.1400 1.1600  Limit entry with stop & limit");
                Console.WriteLine($"  {buySell.ToLower()} stop EUR/USD 1 1.1800   Stop entry at 1.18");
                Console.WriteLine($"  {buySell.ToLower()} stop EUR/USD 1 1.1800 1.1700  Stop entry with stop");
                Console.WriteLine($"  {buySell.ToLower()} stop EUR/USD 1 1.1800 1.1700 1.1900  Stop entry with stop & limit");
                return;
            }

            // 解析子命令：limit / stop
            var orderType = Constants.Orders.MarketOpen;
            int argOffset = 0;
            if (args[0].Equals("limit", StringComparison.OrdinalIgnoreCase))
            {
                orderType = Constants.Orders.LimitEntry;
                argOffset = 1;
            }
            else if (args[0].Equals("stop", StringComparison.OrdinalIgnoreCase))
            {
                orderType = Constants.Orders.StopEntry;
                argOffset = 1;
            }

            if (args.Length < 2 + argOffset)
            {
                Console.WriteLine("error: missing instrument and amount.");
                return;
            }

            var instrArg = args[argOffset];
            var amountArg = args[argOffset + 1];

            // 支持通过品种名称查找 OfferID
            var offerId = ResolveOfferId(instrArg);
            if (offerId == null) return;

            if (!IsOfferTradable(offerId, instrArg)) return;

            if (!int.TryParse(amountArg, out int amount))
            {
                Console.WriteLine("error: Amount must be an integer.");
                return;
            }

            // 自动将 amount 乘以 BaseUnitSize（如果输入值太小）
            var baseUnitSize = _sessionManager.GetBaseUnitSize(offerId);
            if (baseUnitSize > 0 && amount > 0 && amount < baseUnitSize)
            {
                amount *= baseUnitSize;
            }

            var factory = _sessionManager.Session.getRequestFactory();
            if (factory == null)
            {
                Console.WriteLine("error: failed to get request factory.");
                return;
            }

            var valueMap = factory.createValueMap();
            valueMap.setString(O2GRequestParamsEnum.Command, Constants.Commands.CreateOrder);
            valueMap.setString(O2GRequestParamsEnum.OrderType, orderType);
            valueMap.setString(O2GRequestParamsEnum.OfferID, offerId);
            valueMap.setString(O2GRequestParamsEnum.BuySell, buySell);
            valueMap.setInt(O2GRequestParamsEnum.Amount, amount);

            // 设置 AccountID
            var accountId = GetFirstAccountId();
            if (accountId != null)
            {
                valueMap.setString(O2GRequestParamsEnum.AccountID, accountId);
            }

            // 解析 rate, stop, limit 参数
            int rateIdx = argOffset + 2;
            if (orderType == Constants.Orders.MarketOpen)
            {
                // Market order：设置当前市场价
                var (bid, ask) = _sessionManager.GetOfferPrice(offerId);
                if (bid > 0 && ask > 0)
                {
                    var marketPrice = buySell == Constants.Buy ? ask : bid;
                    valueMap.setDouble(O2GRequestParamsEnum.Rate, marketPrice);
                }
            }
            else
            {
                // Limit/Stop entry：rate 是必需的
                if (args.Length <= rateIdx || !double.TryParse(args[rateIdx], out double rate))
                {
                    Console.WriteLine("error: Rate is required for limit/stop orders.");
                    return;
                }
                valueMap.setDouble(O2GRequestParamsEnum.Rate, rate);

                // 可选的 stop
                if (args.Length > rateIdx + 1 && double.TryParse(args[rateIdx + 1], out double stopRate))
                {
                    valueMap.setDouble(O2GRequestParamsEnum.RateStop, stopRate);
                }

                // 可选的 limit
                if (args.Length > rateIdx + 2 && double.TryParse(args[rateIdx + 2], out double limitRate))
                {
                    valueMap.setDouble(O2GRequestParamsEnum.RateLimit, limitRate);
                }
            }

            var request = factory.createOrderRequest(valueMap);
            if (request == null)
            {
                Console.WriteLine($"error: failed to create order. {factory.getLastError()}");
                return;
            }

            var typeDesc = orderType == Constants.Orders.MarketOpen ? "market" :
                           orderType == Constants.Orders.LimitEntry ? "limit" : "stop";
            Console.WriteLine($"Sending {buySell} {typeDesc} order: {instrArg} Amount={amount}...");
            var response = _sessionManager.ResponseHandler.SendRequestAndWait(request);
            if (response != null)
            {
                Console.WriteLine("order request completed.");
            }
        }

        private void CloseCommand(string[] args)
        {
            if (args.Length < 1)
            {
                Console.WriteLine("usage: close <tradeId|orderId> [amount]");
                Console.WriteLine("       close <instr>       close all trades and orders for instrument");
                Console.WriteLine("       close all          close all trades and orders");
                return;
            }

            // close all — 关闭所有
            if (args[0].Equals("all", StringComparison.OrdinalIgnoreCase))
            {
                CloseAllTradesAndOrders(null);
                return;
            }

            // close <instr> — 判断是否为 instrument（不是纯数字ID）
            if (!int.TryParse(args[0], out _))
            {
                // 可能是 instrument 名称
                CloseAllTradesAndOrders(args[0]);
                return;
            }

            // close <tradeId|orderId> [amount] — 关闭/删除单笔
            var id = args[0];
            var amount = 0;
            if (args.Length >= 2 && !int.TryParse(args[1], out amount))
            {
                Console.WriteLine("error: Amount must be an integer.");
                return;
            }

            // 先尝试作为 trade 处理
            var tradeInfo = _sessionManager.FindTradeInfo(id);
            if (tradeInfo != null)
            {
                // 是 trade，执行平仓
                if (amount == 0) amount = tradeInfo.Amount;
                CloseSingleTrade(id, tradeInfo, amount);
                return;
            }

            // 不是 trade，尝试作为 pending order 删除
            DeleteSingleOrder(id);
        }

        private void CloseSingleTrade(string tradeId, TradeInfo tradeInfo, int amount)
        {
            var factory = _sessionManager.Session.getRequestFactory();
            if (factory == null)
            {
                Console.WriteLine("error: failed to get request factory.");
                return;
            }

            var valueMap = factory.createValueMap();
            valueMap.setString(O2GRequestParamsEnum.Command, Constants.Commands.CreateOrder);
            valueMap.setString(O2GRequestParamsEnum.OrderType, Constants.Orders.TrueMarketClose);
            valueMap.setString(O2GRequestParamsEnum.TradeID, tradeId);
            valueMap.setString(O2GRequestParamsEnum.OfferID, tradeInfo.OfferId);
            var closeBuySell = tradeInfo.BuySell == Constants.Buy ? Constants.Sell : Constants.Buy;
            valueMap.setString(O2GRequestParamsEnum.BuySell, closeBuySell);
            valueMap.setInt(O2GRequestParamsEnum.Amount, amount);
            var (bid, ask) = _sessionManager.GetOfferPrice(tradeInfo.OfferId);
            if (bid > 0 && ask > 0)
            {
                var closeRate = closeBuySell == Constants.Buy ? ask : bid;
                valueMap.setDouble(O2GRequestParamsEnum.Rate, closeRate);
            }

            var accountId = GetFirstAccountId();
            if (accountId != null) valueMap.setString(O2GRequestParamsEnum.AccountID, accountId);

            var request = factory.createOrderRequest(valueMap);
            if (request == null)
            {
                Console.WriteLine($"error: failed to create close order. {factory.getLastError()}");
                return;
            }

            Console.WriteLine($"closing trade {tradeId}...");
            var response = _sessionManager.ResponseHandler.SendRequestAndWait(request);
            if (response != null)
            {
                Console.WriteLine($"closed trade {tradeId}");
            }
        }

        private void DeleteSingleOrder(string orderId)
        {
            var factory = _sessionManager.Session.getRequestFactory();
            if (factory == null)
            {
                Console.WriteLine("error: failed to get request factory.");
                return;
            }

            var valueMap = factory.createValueMap();
            valueMap.setString(O2GRequestParamsEnum.Command, Constants.Commands.DeleteOrder);
            valueMap.setString(O2GRequestParamsEnum.OrderID, orderId);

            var accountId = GetFirstAccountId();
            if (accountId != null) valueMap.setString(O2GRequestParamsEnum.AccountID, accountId);

            var request = factory.createOrderRequest(valueMap);
            if (request == null)
            {
                Console.WriteLine($"error: failed to create delete request. {factory.getLastError()}");
                return;
            }

            Console.WriteLine($"deleting order {orderId}...");
            var response = _sessionManager.ResponseHandler.SendRequestAndWait(request);
            if (response != null)
            {
                Console.WriteLine($"deleted order {orderId}");
            }
        }

        private void CloseAllTradesAndOrders(string? instrument)
        {
            var factory = _sessionManager.Session.getRequestFactory();
            if (factory == null)
            {
                Console.WriteLine("error: failed to get request factory.");
                return;
            }

            var accountId = GetFirstAccountId();

            // 关闭所有 open trades
            var trades = _sessionManager.GetAllTrades(instrument);
            if (trades.Count > 0)
            {
                Console.WriteLine($"closing {trades.Count} trade(s)...");
                foreach (var trade in trades)
                {
                    var valueMap = factory.createValueMap();
                    valueMap.setString(O2GRequestParamsEnum.Command, Constants.Commands.CreateOrder);
                    valueMap.setString(O2GRequestParamsEnum.OrderType, Constants.Orders.TrueMarketClose);
                    valueMap.setString(O2GRequestParamsEnum.TradeID, trade.TradeId);
                    valueMap.setString(O2GRequestParamsEnum.OfferID, trade.OfferId);
                    var closeBuySell = trade.BuySell == Constants.Buy ? Constants.Sell : Constants.Buy;
                    valueMap.setString(O2GRequestParamsEnum.BuySell, closeBuySell);
                    valueMap.setInt(O2GRequestParamsEnum.Amount, trade.Amount);
                    var (bid, ask) = _sessionManager.GetOfferPrice(trade.OfferId);
                    if (bid > 0 && ask > 0)
                    {
                        var closeRate = closeBuySell == Constants.Buy ? ask : bid;
                        valueMap.setDouble(O2GRequestParamsEnum.Rate, closeRate);
                    }
                    if (accountId != null) valueMap.setString(O2GRequestParamsEnum.AccountID, accountId);

                    var request = factory.createOrderRequest(valueMap);
                    if (request == null)
                    {
                        Console.WriteLine($"error closing trade {trade.TradeId}: {factory.getLastError()}");
                        continue;
                    }

                    var response = _sessionManager.ResponseHandler.SendRequestAndWait(request);
                    if (response != null)
                    {
                        Console.WriteLine($"closed trade {trade.TradeId}");
                    }
                }
            }
            else
            {
                Console.WriteLine(instrument != null ? $"no open trades for {instrument}." : "no open trades.");
            }

            // 删除所有 pending orders
            var orderIds = _sessionManager.GetAllOrderIds(instrument);
            if (orderIds.Count > 0)
            {
                Console.WriteLine($"deleting {orderIds.Count} order(s)...");
                foreach (var orderId in orderIds)
                {
                    var valueMap = factory.createValueMap();
                    valueMap.setString(O2GRequestParamsEnum.Command, Constants.Commands.DeleteOrder);
                    valueMap.setString(O2GRequestParamsEnum.OrderID, orderId);
                    if (accountId != null) valueMap.setString(O2GRequestParamsEnum.AccountID, accountId);

                    var request = factory.createOrderRequest(valueMap);
                    if (request == null)
                    {
                        Console.WriteLine($"error deleting order {orderId}: {factory.getLastError()}");
                        continue;
                    }

                    var response = _sessionManager.ResponseHandler.SendRequestAndWait(request);
                    if (response != null)
                    {
                        Console.WriteLine($"deleted order {orderId}");
                    }
                }
            }
            else
            {
                Console.WriteLine(instrument != null ? $"no pending orders for {instrument}." : "no pending orders.");
            }
        }

        private void DeleteOrder(string[] args)
        {
            if (args.Length < 1)
            {
                Console.WriteLine("usage: delete <orderId>");
                return;
            }

            var orderId = args[0];

            var factory = _sessionManager.Session.getRequestFactory();
            if (factory == null)
            {
                Console.WriteLine("error: failed to get request factory.");
                return;
            }

            var valueMap = factory.createValueMap();
            valueMap.setString(O2GRequestParamsEnum.Command, Constants.Commands.DeleteOrder);
            valueMap.setString(O2GRequestParamsEnum.OrderID, orderId);

            var accountId = GetFirstAccountId();
            if (accountId != null)
            {
                valueMap.setString(O2GRequestParamsEnum.AccountID, accountId);
            }

            var request = factory.createOrderRequest(valueMap);
            if (request == null)
            {
                Console.WriteLine($"error: failed to create delete request. {factory.getLastError()}");
                return;
            }

            Console.WriteLine($"deleting order: {orderId}...");
            var response = _sessionManager.ResponseHandler.SendRequestAndWait(request);
            if (response != null)
            {
                Console.WriteLine("delete order request completed.");
            }
        }

        private void EditOrder(string[] args)
        {
            if (args.Length < 1)
            {
                Console.WriteLine("usage: edit <orderId> [rate=<value>] [stop=<value>] [limit=<value>] [amount=<value>]");
                return;
            }

            var orderId = args[0];

            var factory = _sessionManager.Session.getRequestFactory();
            if (factory == null)
            {
                Console.WriteLine("error: failed to get request factory.");
                return;
            }

            var valueMap = factory.createValueMap();
            valueMap.setString(O2GRequestParamsEnum.Command, Constants.Commands.EditOrder);
            valueMap.setString(O2GRequestParamsEnum.OrderID, orderId);

            // 解析可选参数
            for (int i = 1; i < args.Length; i++)
            {
                var kv = args[i].Split('=', 2);
                if (kv.Length != 2) continue;

                switch (kv[0].ToLower())
                {
                    case "rate":
                        if (double.TryParse(kv[1], out double rate))
                            valueMap.setDouble(O2GRequestParamsEnum.Rate, rate);
                        break;
                    case "stop":
                        if (double.TryParse(kv[1], out double stop))
                            valueMap.setDouble(O2GRequestParamsEnum.RateStop, stop);
                        break;
                    case "limit":
                        if (double.TryParse(kv[1], out double limit))
                            valueMap.setDouble(O2GRequestParamsEnum.RateLimit, limit);
                        break;
                    case "amount":
                        if (int.TryParse(kv[1], out int amount))
                            valueMap.setInt(O2GRequestParamsEnum.Amount, amount);
                        break;
                }
            }

            var request = factory.createOrderRequest(valueMap);
            if (request == null)
            {
                Console.WriteLine($"error: failed to create edit request. {factory.getLastError()}");
                return;
            }

            Console.WriteLine($"editing order: {orderId}...");
            var response = _sessionManager.ResponseHandler.SendRequestAndWait(request);
            if (response != null)
            {
                Console.WriteLine("edit order request completed.");
            }
        }

        // --- 订阅命令 ---

        private void SubscribeOffer(string[] args)
        {
            if (args.Length < 1)
            {
                Console.WriteLine("Usage: sub <instrument|offerId>");
                Console.WriteLine("  Subscribe an instrument for trading (change status from V/D to T)");
                return;
            }

            var offerId = ResolveOfferId(args[0]);
            if (offerId == null) return;

            var factory = _sessionManager.Session.getRequestFactory();
            if (factory == null) { Console.WriteLine("Error: Failed to get request factory."); return; }

            var valueMap = factory.createValueMap();
            valueMap.setString(O2GRequestParamsEnum.Command, Constants.Commands.SetSubscriptionStatus);
            valueMap.setString(O2GRequestParamsEnum.OfferID, offerId);
            valueMap.setString(O2GRequestParamsEnum.SubscriptionStatus, Constants.SubscriptionStatuses.Tradable);

            var request = factory.createOrderRequest(valueMap);
            if (request == null) { Console.WriteLine($"Error: Failed to create subscribe request. {factory.getLastError()}"); return; }

            Console.WriteLine($"Subscribing {args[0]} (OfferID={offerId})...");
            var response = _sessionManager.ResponseHandler.SendRequestAndWait(request);
            if (response != null) Console.WriteLine($"Subscribed {args[0]} for trading.");
        }

        private void UnsubscribeOffer(string[] args)
        {
            if (args.Length < 1)
            {
                Console.WriteLine("Usage: unsub <instrument|offerId>");
                Console.WriteLine("  Unsubscribe an instrument (change status from T to V)");
                return;
            }

            var offerId = ResolveOfferId(args[0]);
            if (offerId == null) return;

            var factory = _sessionManager.Session.getRequestFactory();
            if (factory == null) { Console.WriteLine("Error: Failed to get request factory."); return; }

            var valueMap = factory.createValueMap();
            valueMap.setString(O2GRequestParamsEnum.Command, Constants.Commands.SetSubscriptionStatus);
            valueMap.setString(O2GRequestParamsEnum.OfferID, offerId);
            valueMap.setString(O2GRequestParamsEnum.SubscriptionStatus, Constants.SubscriptionStatuses.ViewOnly);

            var request = factory.createOrderRequest(valueMap);
            if (request == null) { Console.WriteLine($"Error: Failed to create unsubscribe request. {factory.getLastError()}"); return; }

            Console.WriteLine($"Unsubscribing {args[0]} (OfferID={offerId})...");
            var response = _sessionManager.ResponseHandler.SendRequestAndWait(request);
            if (response != null) Console.WriteLine($"Unsubscribed {args[0]}.");
        }

        // --- 状态命令 ---

        private void PrintStatus()
        {
            var session = _sessionManager.Session;
            Console.WriteLine("\n=== Status ===");
            Console.WriteLine($"  Session status : {session.getSessionStatus()}");
            Console.WriteLine($"  User name      : {session.getUserName()}");
            Console.WriteLine($"  User kind      : {session.getUserKind()}");
            Console.WriteLine($"  Server time    : {session.getServerTime():yyyy-MM-dd HH:mm:ss}");
            Console.WriteLine($"  Connection URL : {_sessionManager.ConnectionUrl}");
            Console.WriteLine($"  Connection type: {_sessionManager.ConnectionType}");
            Console.WriteLine($"  TableManager   : {(_sessionManager.TableManager != null ? "Active" : "Not available")}");

            // 显示 Trading Session Descriptors
            var descriptors = session.getTradingSessionDescriptors();
            if (descriptors != null && descriptors.Count > 0)
            {
                for (int i = 0; i < descriptors.Count; i++)
                {
                    var d = descriptors[i];
                    Console.WriteLine($"  Session [{i}]   : Id={d.Id}, Name={d.Name}, Desc={d.Description}");
                }
            }
        }

        // --- 高级交易命令 ---

        private void ModifyTrade(string[] args)
        {
            if (args.Length < 2)
            {
                Console.WriteLine("usage: modify <tradeId> stop=<price> [limit=<price>]");
                Console.WriteLine("       modify <tradeId> limit=<price> [stop=<price>]");
                Console.WriteLine("  Sets stoploss and/or takeprofit for an open trade");
                Console.WriteLine();
                Console.WriteLine("examples:");
                Console.WriteLine("  modify 224364767 stop=1.1750           Set stoploss at 1.1750");
                Console.WriteLine("  modify 224364767 stop=1.1750 limit=1.1650  Set both stop and limit");
                return;
            }

            var tradeId = args[0];

            // 解析 stop 和 limit 参数
            double? stopPrice = null;
            double? limitPrice = null;

            for (int i = 1; i < args.Length; i++)
            {
                var kv = args[i].Split('=', 2);
                if (kv.Length != 2) continue;

                switch (kv[0].ToLower())
                {
                    case "stop":
                        if (double.TryParse(kv[1], out double sp))
                            stopPrice = sp;
                        break;
                    case "limit":
                        if (double.TryParse(kv[1], out double lp))
                            limitPrice = lp;
                        break;
                }
            }

            if (stopPrice == null && limitPrice == null)
            {
                Console.WriteLine("error: must specify at least stop=<price> or limit=<price>.");
                return;
            }

            // 查找该 trade 的 OfferID 和 BuySell
            var tradeInfo = _sessionManager.FindTradeInfo(tradeId);
            if (tradeInfo == null)
            {
                Console.WriteLine($"error: trade '{tradeId}' not found.");
                return;
            }

            var factory = _sessionManager.Session.getRequestFactory();
            if (factory == null) { Console.WriteLine("error: failed to get request factory."); return; }

            var accountId = GetFirstAccountId();

            // 查找并删除已有的关联 stop/limit 订单
            var linkedOrders = _sessionManager.FindLinkedOrders(tradeId);
            foreach (var ord in linkedOrders)
            {
                if ((stopPrice != null && (ord.Type == "S" || ord.Type == "SE")) ||
                    (limitPrice != null && (ord.Type == "L" || ord.Type == "LE")))
                {
                    Console.WriteLine($"deleting existing order {ord.OrderId}...");
                    var delValueMap = factory.createValueMap();
                    delValueMap.setString(O2GRequestParamsEnum.Command, Constants.Commands.DeleteOrder);
                    delValueMap.setString(O2GRequestParamsEnum.OrderID, ord.OrderId);
                    if (accountId != null) delValueMap.setString(O2GRequestParamsEnum.AccountID, accountId);
                    var delRequest = factory.createOrderRequest(delValueMap);
                    if (delRequest != null)
                    {
                        _sessionManager.ResponseHandler.SendRequestAndWait(delRequest);
                    }
                }
            }

            // 设置止损：创建 Stop 订单关联到 trade
            // 止损方向与持仓方向相反
            var closeBuySell = tradeInfo.BuySell == Constants.Buy ? Constants.Sell : Constants.Buy;
            if (stopPrice != null)
            {
                var valueMap = factory.createValueMap();
                valueMap.setString(O2GRequestParamsEnum.Command, Constants.Commands.CreateOrder);
                valueMap.setString(O2GRequestParamsEnum.OrderType, Constants.Orders.Stop);
                valueMap.setString(O2GRequestParamsEnum.TradeID, tradeId);
                valueMap.setString(O2GRequestParamsEnum.OfferID, tradeInfo.OfferId);
                valueMap.setString(O2GRequestParamsEnum.BuySell, closeBuySell);
                valueMap.setInt(O2GRequestParamsEnum.Amount, tradeInfo.Amount);
                valueMap.setDouble(O2GRequestParamsEnum.Rate, stopPrice.Value);
                if (accountId != null) valueMap.setString(O2GRequestParamsEnum.AccountID, accountId);

                var request = factory.createOrderRequest(valueMap);
                if (request == null) { Console.WriteLine($"error creating stop order: {factory.getLastError()}"); return; }

                Console.WriteLine($"setting stoploss for trade {tradeId}: stop={stopPrice.Value}...");
                var response = _sessionManager.ResponseHandler.SendRequestAndWait(request);
                if (response != null) Console.WriteLine("stoploss set.");
            }

            // 设置止盈：创建 Limit 订单关联到 trade
            if (limitPrice != null)
            {
                var valueMap = factory.createValueMap();
                valueMap.setString(O2GRequestParamsEnum.Command, Constants.Commands.CreateOrder);
                valueMap.setString(O2GRequestParamsEnum.OrderType, Constants.Orders.Limit);
                valueMap.setString(O2GRequestParamsEnum.TradeID, tradeId);
                valueMap.setString(O2GRequestParamsEnum.OfferID, tradeInfo.OfferId);
                valueMap.setString(O2GRequestParamsEnum.BuySell, closeBuySell);
                valueMap.setInt(O2GRequestParamsEnum.Amount, tradeInfo.Amount);
                valueMap.setDouble(O2GRequestParamsEnum.Rate, limitPrice.Value);
                if (accountId != null) valueMap.setString(O2GRequestParamsEnum.AccountID, accountId);

                var request = factory.createOrderRequest(valueMap);
                if (request == null) { Console.WriteLine($"error creating limit order: {factory.getLastError()}"); return; }

                Console.WriteLine($"setting takeprofit for trade {tradeId}: limit={limitPrice.Value}...");
                var response = _sessionManager.ResponseHandler.SendRequestAndWait(request);
                if (response != null) Console.WriteLine("takeprofit set.");
            }
        }

        private void SetTrailingStop(string[] args)
        {
            if (args.Length < 2)
            {
                Console.WriteLine("usage: trail <orderId> <trailStep>");
                Console.WriteLine("  trailStep : number of pips for trailing distance (0 to disable)");
                return;
            }

            var orderId = args[0];
            if (!int.TryParse(args[1], out int trailStep))
            {
                Console.WriteLine("error: trailStep must be an integer.");
                return;
            }

            var factory = _sessionManager.Session.getRequestFactory();
            if (factory == null) { Console.WriteLine("error: failed to get request factory."); return; }

            var valueMap = factory.createValueMap();
            valueMap.setString(O2GRequestParamsEnum.Command, Constants.Commands.EditOrder);
            valueMap.setString(O2GRequestParamsEnum.OrderID, orderId);
            valueMap.setInt(O2GRequestParamsEnum.TrailStep, trailStep);

            var request = factory.createOrderRequest(valueMap);
            if (request == null) { Console.WriteLine($"error: {factory.getLastError()}"); return; }

            Console.WriteLine($"setting trailing stop: OrderID={orderId}, TrailStep={trailStep}...");
            var response = _sessionManager.ResponseHandler.SendRequestAndWait(request);
            if (response != null) Console.WriteLine("trailing stop request completed.");
        }

        // --- 历史数据命令 ---


        // --- 辅助方法 ---

        private bool IsOfferTradable(string offerId, string instrArg)
        {
            if (_sessionManager.TableManager != null)
            {
                var table = _sessionManager.TableManager.GetTable(O2GTableType.Offers);
                if (table != null)
                {
                    var offersTable = (O2GOffersTable)table;
                    O2GOfferTableRow row;
                    if (offersTable.findRow(offerId, out row))
                    {
                        if (row.SubscriptionStatus != Constants.SubscriptionStatuses.Tradable)
                        {
                            Console.WriteLine($"Error: {instrArg} is not subscribed for trading (status={row.SubscriptionStatus}).");
                            Console.WriteLine($"  Use 'sub {instrArg}' to subscribe, then try again.");
                            return false;
                        }
                    }
                }
            }
            return true;
        }

        /// <summary>
        /// 解析 OfferID：支持品种名称（EUR/USD、EURUSD）或直接 OfferID
        /// </summary>
        private string? ResolveOfferId(string input)
        {
            // 尝试从 SessionManager 按品种名称查找
            var offerId = _sessionManager.FindOfferId(input);
            if (offerId != null)
            {
                return offerId;
            }

            // 纯数字视为 OfferID
            if (int.TryParse(input, out _))
            {
                return input;
            }

            // 列出可用品种帮助诊断
            var instruments = _sessionManager.ListInstruments();
            if (instruments.Count > 0)
            {
                Console.WriteLine($"error: Instrument '{input}' not found. Available instruments:");
                foreach (var instr in instruments)
                {
                    Console.WriteLine($"  {instr}");
                }
            }
            else
            {
                Console.WriteLine($"error: Instrument '{input}' not found. Use 'offers' to list available instruments.");
            }
            return null;
        }

        private double CalcFloatingPL(string offerId, string instrument, string buySell, int amount, double openRate)
        {
            var (bid, ask) = _sessionManager.GetOfferPriceLive(offerId);
            if (bid <= 0 || ask <= 0) return 0;

            double currentPrice = buySell == "B" ? bid : ask;
            double diff = buySell == "B" ? currentPrice - openRate : openRate - currentPrice;

            double plInQuoteCurrency = diff * amount;

            if (!InstrumentResolver.IsQuoteCurrencyUsd(instrument))
            {
                return plInQuoteCurrency / currentPrice;
            }
            return plInQuoteCurrency;
        }

        /// <summary>
        /// 获取第一个账户的 AccountID
        /// </summary>
        private string? GetFirstAccountId()
        {
            // 优先使用 SessionManager 缓存的 AccountID
            if (!string.IsNullOrEmpty(_sessionManager.AccountId))
            {
                return _sessionManager.AccountId;
            }

            if (_sessionManager.TableManager == null) return null;

            var table = _sessionManager.Session.getTableManager().getTable(O2GTableType.Accounts);
            if (table == null) return null;

            var accountsTable = (O2GAccountsTable)table;
            var iterator = new O2GTableIterator();
            O2GAccountTableRow row;
            if (accountsTable.getNextRow(iterator, out row))
            {
                return row.AccountID;
            }
            return null;
        }

        private void PrintHelp()
        {
            Console.WriteLine("this is a lightweight cli for fxcm accounts");
            Console.WriteLine();
            Console.WriteLine("Query Commands:");
            Console.WriteLine("  accounts, acc             -list account information");
            Console.WriteLine("  offers, of                -list offers in watchlist");
            Console.WriteLine("  of all                    -list all offers");
            Console.WriteLine("  of add <instr> [...]      -add instrument(s) to watchlist");
            Console.WriteLine("  of remove <instr> [...]   -remove instrument(s) from watchlist");
            Console.WriteLine("  of clean                  -clear watchlist");
            Console.WriteLine("  orders, ord [instr]       -list pending orders (filter by instrument)");
            Console.WriteLine("  trades, tr [instr]        -list open trades/positions (filter by instrument)");
            Console.WriteLine("  closed, cl [instr] [num]  -list closed trades (filter by instrument, limit count)");
            Console.WriteLine("  getinfo, gi <id>          -show details for a trade/order");
            Console.WriteLine("  summary, sum              -list position summary by instrument");

            Console.WriteLine();
            Console.WriteLine("Trading Commands:");
            Console.WriteLine("  buy [limit|stop] <instr> <amount> [rate] [stop] [limit]   -open buy order");
            Console.WriteLine("  sell [limit|stop] <instr> <amount> [rate] [stop] [limit]  -open sell order");
            Console.WriteLine("  close [<tradeId|orderId> [amount]|<instr>|all]            -close trade/order");
            Console.WriteLine("  modify <tradeId> stop=<X> [limit=<X>]                     -modify a trade");
            Console.WriteLine("  delete <orderId>                                          -delete an order");
            Console.WriteLine("  edit <orderId> [rate=X] [stop=X] [limit=X] [amount=X]     -edit an order");
            Console.WriteLine("  trail <orderId> <trailStep,0 to disable>                  -set trailing stop");
            Console.WriteLine();
            Console.WriteLine("Subscription Commands:");
            Console.WriteLine("  sub <instrument>                                         -subscribe for trading (V/D -> T)");
            Console.WriteLine("  unsub <instrument>                                       -unsubscribe (T -> V)");
            Console.WriteLine();
            Console.WriteLine("Other Commands:");
            Console.WriteLine("  status                                                   -show session status");
            Console.WriteLine("  help, h                                                  -show this help message");
            Console.WriteLine("  exit, quit, q                                            -exit this application");

        }
    }
}
