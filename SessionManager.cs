#nullable enable
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using fxcore2;

namespace FxcmCli
{
    public class TradeInfo
    {
        public string TradeId { get; set; } = "";
        public string OfferId { get; set; } = "";
        public string BuySell { get; set; } = "";
        public string OpenOrderID { get; set; } = "";
        public int Amount { get; set; }
        public double OpenRate { get; set; }
        public DateTime OpenTime { get; set; }
        public double GrossPL { get; set; }
        public double Stop { get; set; }
        public double Limit { get; set; }
    }

    public class LinkedOrderInfo
    {
        public string OrderId { get; set; } = "";
        public string Type { get; set; } = "";
        public double Rate { get; set; }
    }

    public static class InstrumentResolver
    {
        public static List<string> GetCandidates(string instrument)
        {
            var candidates = new List<string> { instrument };
            if (!instrument.Contains('/'))
            {
                for (int i = 3; i <= 4 && i < instrument.Length; i++)
                {
                    candidates.Add(instrument.Substring(0, i) + "/" + instrument.Substring(i));
                }
            }
            return candidates;
        }

        public static bool IsQuoteCurrencyUsd(string instrument)
        {
            var slashIdx = instrument.IndexOf('/');
            if (slashIdx >= 0 && slashIdx + 1 < instrument.Length)
            {
                var quoteCurrency = instrument.Substring(slashIdx + 1).Trim();
                return quoteCurrency.Equals("USD", StringComparison.OrdinalIgnoreCase);
            }
            return false;
        }
    }

    public class SessionManager : IO2GSessionStatus, IDisposable
    {
        private readonly O2GSession _session;
        private readonly EventWaitHandle _syncEvent = new(false, EventResetMode.AutoReset);
        private readonly ResponseHandler _responseHandler;
        private bool _loggedIn;

        private readonly Dictionary<string, string> _instrumentMap = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> _offerIdToInstrumentMap = new();
        private readonly ConcurrentDictionary<string, (double Bid, double Ask)> _offerPriceCache = new();

        private string? _accountId;

        public O2GSession Session => _session;
        public ResponseHandler ResponseHandler => _responseHandler;
        public TableManager? TableManager { get; private set; }
        public string? AccountId => _accountId;
        public bool IsLoggedIn => _loggedIn;
        public string? ConnectionUrl { get; private set; }
        public string? ConnectionType { get; private set; }

        public SessionManager()
        {
            _session = O2GTransport.createSession();
            _responseHandler = new ResponseHandler(_session);

            _session.subscribeSessionStatus(this);
            _session.subscribeResponse(_responseHandler);
        }

        public bool Login(FxcmConfig config)
        {
            var displayName = !string.IsNullOrEmpty(config.ProfileName) ? config.ProfileName : config.ConnectionType;
            Console.WriteLine($"connecting to {displayName}...");
            ConnectionUrl = config.ConnectionUrl;
            ConnectionType = config.ConnectionType;
            _responseHandler.SuppressCommandResponse = true;
            _responseHandler.SuppressTableOutput = true;
            _session.useTableManager(O2GTableManagerMode.Yes, null);
            _session.login(config.Login, config.Password, config.ConnectionUrl, config.ConnectionType);

            _syncEvent.WaitOne();

            if (!_loggedIn)
            {
                Console.WriteLine("login failed.");
                _responseHandler.SuppressCommandResponse = false;
                _responseHandler.SuppressTableOutput = false;
                return false;
            }

            var tm = _session.getTableManager();
            if (tm != null)
            {
                var status = tm.getStatus();
                while (status == O2GTableManagerStatus.TablesLoading)
                {
                    Thread.Sleep(50);
                    status = tm.getStatus();
                }
                if (status == O2GTableManagerStatus.TablesLoaded)
                {
                    TableManager = new TableManager(_session);
                    TableManager.SetTableManager(tm);
                }
            }

            LoadInstrumentMap();

            var offerIdToInstrument = new Dictionary<string, string>();
            foreach (var kv in _instrumentMap)
            {
                offerIdToInstrument[kv.Value] = kv.Key;
            }
            _responseHandler.InstrumentLookup = offerIdToInstrument;
            _responseHandler.OfferPriceLookup = GetOfferPrice;
            _responseHandler.OfferPriceCache = _offerPriceCache;
            _responseHandler.AccountBaseUnitSize = GetBaseUnitSize(null);

            _responseHandler.SuppressCommandResponse = false;
            _responseHandler.SuppressTableOutput = false;
            return true;
        }

        public void Logout()
        {
            if (!_loggedIn) return;

            Console.WriteLine("logging out...");
            _session.logout();
            _syncEvent.WaitOne(5000);
            Console.WriteLine("bye.");
        }

        public void Dispose()
        {
            _session.unsubscribeSessionStatus(this);
            _session.unsubscribeResponse(_responseHandler);
            TableManager?.Dispose();
            _session.Dispose();
        }

        /// <summary>
        /// 刷新指定表格数据（仅在无 TableManager 时使用）
        /// </summary>
        public void RefreshTable(O2GTableType tableType, List<string>? watchList = null, string? tradeInstrument = null)
        {
            var factory = _session.getRequestFactory();
            if (factory == null)
            {
                Console.WriteLine("error: failed to get request factory.");
                return;
            }

            // 某些表类型需要 AccountID 才能刷新
            var request = CreateRefreshRequest(factory, tableType);

            if (request == null)
            {
                Console.WriteLine($"error: failed to create refresh request for {tableType}.");
                return;
            }

            _responseHandler.OfferFilter = watchList;
            _responseHandler.TradeInstrumentFilter = tradeInstrument;
            var response = _responseHandler.SendRequestAndWait(request);
            _responseHandler.OfferFilter = null;
            _responseHandler.TradeInstrumentFilter = null;
            if (response == null)
            {
                Console.WriteLine($"no response received for {tableType} refresh.");
            }
        }

        /// <summary>
        /// 从 Offers 响应中加载品种名→OfferID 映射
        /// </summary>
        private void LoadInstrumentMap()
        {
            if (TableManager != null)
            {
                var table = TableManager.GetTable(O2GTableType.Accounts);
                if (table != null)
                {
                    var accountsTable = (O2GAccountsTable)table;
                    var iterator = new O2GTableIterator();
                    O2GAccountTableRow row;
                    if (accountsTable.getNextRow(iterator, out row))
                    {
                        _accountId = row.AccountID;
                    }
                }

                var offersTable = TableManager.GetTable(O2GTableType.Offers);
                if (offersTable != null)
                {
                    var offers = (O2GOffersTable)offersTable;
                    var iter = new O2GTableIterator();
                    O2GOfferTableRow offerRow;
                    while (offers.getNextRow(iter, out offerRow))
                    {
                        _instrumentMap[offerRow.Instrument] = offerRow.OfferID;
                        _offerIdToInstrumentMap[offerRow.OfferID] = offerRow.Instrument;
                        _offerPriceCache[offerRow.OfferID] = (offerRow.Bid, offerRow.Ask);
                    }
                }
                return;
            }

            // Fallback：通过请求获取 Offers 表和 Accounts 表
            var factory = _session.getRequestFactory();
            if (factory == null) return;

            // 获取 Offers
            var offerRequest = factory.createRefreshTableRequest(O2GTableType.Offers);
            if (offerRequest != null)
            {
                var offerResponse = _responseHandler.SendRequestAndWait(offerRequest);
                if (offerResponse != null)
                {
                    var readerFactory = _session.getResponseReaderFactory();
                    if (readerFactory != null)
                    {
                        var reader = readerFactory.createOffersTableReader(offerResponse);
                        for (int i = 0; i < reader.Count; i++)
                        {
                            var row = reader.getRow(i);
                            _instrumentMap[row.Instrument] = row.OfferID;
                            _offerIdToInstrumentMap[row.OfferID] = row.Instrument;
                            _offerPriceCache[row.OfferID] = (row.Bid, row.Ask);
                        }
                    }
                }
            }

            // 获取 Accounts
            var acctRequest = factory.createRefreshTableRequest(O2GTableType.Accounts);
            if (acctRequest != null)
            {
                var acctResponse = _responseHandler.SendRequestAndWait(acctRequest);
                if (acctResponse != null)
                {
                    var readerFactory = _session.getResponseReaderFactory();
                    if (readerFactory != null)
                    {
                        var reader = readerFactory.createAccountsTableReader(acctResponse);
                        if (reader.Count > 0)
                        {
                            _accountId = reader.getRow(0).AccountID;
                        }
                    }
                }
            }
        }

        /// <summary>
        /// 查找品种的 OfferID（支持 EUR/USD、EURUSD 格式）
        /// </summary>
        public string? FindOfferId(string instrument)
        {
            if (_instrumentMap.TryGetValue(instrument, out var offerId))
            {
                return offerId;
            }

            if (TableManager != null)
            {
                var id = TableManager.FindOfferId(instrument);
                if (id != null) return id;
            }

            if (!instrument.Contains('/'))
            {
                foreach (var candidate in InstrumentResolver.GetCandidates(instrument).Skip(1))
                {
                    if (_instrumentMap.TryGetValue(candidate, out offerId))
                    {
                        return offerId;
                    }
                }
            }

            return null;
        }

        /// <summary>
        /// 列出所有可用品种名
        /// </summary>
        public List<string> ListInstruments()
        {
            var result = new List<string>(_instrumentMap.Keys);
            if (result.Count == 0 && TableManager != null)
            {
                result = TableManager.ListInstruments();
            }
            return result;
        }

        /// <summary>
        /// 通过 OfferID 反向查找品种名
        /// </summary>
        public string? FindInstrumentByOfferId(string offerId)
        {
            if (_offerIdToInstrumentMap.TryGetValue(offerId, out var instrument))
            {
                return instrument;
            }
            if (TableManager != null)
            {
                return TableManager.FindInstrument(offerId);
            }
            return null;
        }

        /// <summary>
        /// 获取指定品种的当前 Bid/Ask 价格
        /// </summary>
        public (double Bid, double Ask) GetOfferPrice(string offerId)
        {
            // 优先使用缓存
            if (_offerPriceCache.TryGetValue(offerId, out var cached))
            {
                return cached;
            }

            // 从 TableManager 获取
            if (TableManager != null)
            {
                var table = TableManager.GetTable(O2GTableType.Offers);
                if (table != null)
                {
                    var offersTable = (O2GOffersTable)table;
                    O2GOfferTableRow row;
                    if (offersTable.findRow(offerId, out row))
                    {
                        return (row.Bid, row.Ask);
                    }
                }
            }

            // Fallback：从缓存的品种映射中无价格信息，需要请求
            return GetOfferPriceFromRequest(offerId);
        }

        /// <summary>
        /// 实时获取最新报价（始终通过请求，不使用缓存）
        /// </summary>
        public (double Bid, double Ask) GetOfferPriceLive(string offerId)
        {
            // 优先从 TableManager 获取（实时数据）
            if (TableManager != null)
            {
                var table = TableManager.GetTable(O2GTableType.Offers);
                if (table != null)
                {
                    var offersTable = (O2GOffersTable)table;
                    O2GOfferTableRow row;
                    if (offersTable.findRow(offerId, out row))
                    {
                        return (row.Bid, row.Ask);
                    }
                }
            }

            // 通过请求获取最新报价
            return GetOfferPriceFromRequest(offerId);
        }

        /// <summary>
        /// 从实时报价缓存获取（由 onTablesUpdates 持续更新）
        /// </summary>
        public (double Bid, double Ask) GetOfferPriceFromCache(string offerId)
        {
            if (_offerPriceCache.TryGetValue(offerId, out var cached))
            {
                return cached;
            }
            return (0, 0);
        }

        private (double Bid, double Ask) GetOfferPriceFromRequest(string offerId)
        {
            var factory = _session.getRequestFactory();
            if (factory == null) return (0, 0);

            var request = factory.createRefreshTableRequest(O2GTableType.Offers);
            if (request == null) return (0, 0);

            _responseHandler.SuppressTableOutput = true;
            var response = _responseHandler.SendRequestAndWait(request);
            _responseHandler.SuppressTableOutput = false;
            if (response == null) return (0, 0);

            var readerFactory = _session.getResponseReaderFactory();
            if (readerFactory == null) return (0, 0);

            var reader = readerFactory.createOffersTableReader(response);
            for (int i = 0; i < reader.Count; i++)
            {
                var row = reader.getRow(i);
                if (row.OfferID == offerId)
                {
                    return (row.Bid, row.Ask);
                }
            }

            return (0, 0);
        }

        /// <summary>
        /// 获取账户的 BaseUnitSize
        /// </summary>
        public int GetBaseUnitSize(string? offerId)
        {
            // 从 TableManager 获取
            if (TableManager != null)
            {
                var table = TableManager.GetTable(O2GTableType.Accounts);
                if (table != null)
                {
                    var accountsTable = (O2GAccountsTable)table;
                    var iterator = new O2GTableIterator();
                    O2GAccountTableRow row;
                    if (accountsTable.getNextRow(iterator, out row))
                    {
                        return row.BaseUnitSize;
                    }
                }
            }

            // Fallback：从缓存的 AccountID 对应的信息获取
            // 通过请求获取
            var factory = _session.getRequestFactory();
            if (factory == null) return 0;

            var request = factory.createRefreshTableRequest(O2GTableType.Accounts);
            if (request == null) return 0;

            _responseHandler.SuppressTableOutput = true;
            var response = _responseHandler.SendRequestAndWait(request);
            _responseHandler.SuppressTableOutput = false;
            if (response == null) return 0;

            var readerFactory = _session.getResponseReaderFactory();
            if (readerFactory == null) return 0;

            var reader = readerFactory.createAccountsTableReader(response);
            if (reader.Count > 0)
            {
                return reader.getRow(0).BaseUnitSize;
            }

            return 0;
        }

        /// <summary>
        /// 查找指定 TradeID 的 OfferID 和 BuySell
        /// </summary>
        public TradeInfo? FindTradeInfo(string tradeId)
        {
            // 从 TableManager 获取
            if (TableManager != null)
            {
                var table = TableManager.GetTable(O2GTableType.Trades);
                if (table != null)
                {
                    var tradesTable = (O2GTradesTable)table;
                    var iterator = new O2GTableIterator();
                    O2GTradeTableRow row;
                    while (tradesTable.getNextRow(iterator, out row))
                    {
                        if (row.TradeID == tradeId)
                        {
                            return new TradeInfo { TradeId = tradeId, OfferId = row.OfferID, BuySell = row.BuySell, OpenOrderID = row.OpenOrderID, Amount = row.Amount, OpenRate = row.OpenRate, OpenTime = row.OpenTime, GrossPL = row.GrossPL, Stop = row.Stop, Limit = row.Limit };
                        }
                    }
                }
            }

            // Fallback：通过请求获取
            var factory = _session.getRequestFactory();
            if (factory == null) return null;

            var request = CreateRefreshRequest(factory, O2GTableType.Trades);
            if (request == null) return null;

            _responseHandler.SuppressTableOutput = true;
            var response = _responseHandler.SendRequestAndWait(request);
            _responseHandler.SuppressTableOutput = false;
            if (response == null) return null;

            var readerFactory = _session.getResponseReaderFactory();
            if (readerFactory == null) return null;

            var reader = readerFactory.createTradesTableReader(response);
            for (int i = 0; i < reader.Count; i++)
            {
                var row = reader.getRow(i);
                if (row.TradeID == tradeId)
                {
                    return new TradeInfo { TradeId = tradeId, OfferId = row.OfferID, BuySell = row.BuySell, OpenOrderID = row.OpenOrderID, Amount = row.Amount, OpenRate = row.OpenRate, OpenTime = row.OpenTime };
                }
            }

            return null;
        }

        public List<LinkedOrderInfo> FindLinkedOrders(string tradeId)
        {
            var result = new List<LinkedOrderInfo>();

            if (TableManager != null)
            {
                var table = TableManager.GetTable(O2GTableType.Orders);
                if (table != null)
                {
                    var ordersTable = (O2GOrdersTable)table;
                    var iterator = new O2GTableIterator();
                    O2GOrderTableRow row;
                    while (ordersTable.getNextRow(iterator, out row))
                    {
                        if (row.TradeID == tradeId)
                        {
                            result.Add(new LinkedOrderInfo { OrderId = row.OrderID, Type = row.Type, Rate = row.Rate });
                        }
                    }
                    return result;
                }
            }

            var factory = _session.getRequestFactory();
            if (factory == null) return result;

            var request = CreateRefreshRequest(factory, O2GTableType.Orders);
            if (request == null) return result;

            _responseHandler.SuppressTableOutput = true;
            var response = _responseHandler.SendRequestAndWait(request);
            _responseHandler.SuppressTableOutput = false;
            if (response == null) return result;

            var readerFactory = _session.getResponseReaderFactory();
            if (readerFactory == null) return result;

            var reader = readerFactory.createOrdersTableReader(response);
            for (int i = 0; i < reader.Count; i++)
            {
                var row = reader.getRow(i);
                if (row.TradeID == tradeId)
                {
                    result.Add(new LinkedOrderInfo { OrderId = row.OrderID, Type = row.Type, Rate = row.Rate });
                }
            }
            return result;
        }

        /// <summary>
        /// 获取所有 open trades（可选按 instrument 过滤），支持 TableManager 和 fallback 模式
        /// </summary>
        public List<TradeInfo> GetAllTrades(string? instrument = null)
        {
            var result = new List<TradeInfo>();

            // 从 TableManager 获取
            if (TableManager != null)
            {
                var table = TableManager.GetTable(O2GTableType.Trades);
                if (table != null)
                {
                    var tradesTable = (O2GTradesTable)table;
                    var iterator = new O2GTableIterator();
                    O2GTradeTableRow row;
                    while (tradesTable.getNextRow(iterator, out row))
                    {
                        if (instrument != null && !string.Equals(row.Instrument, instrument, StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }
                        result.Add(new TradeInfo { TradeId = row.TradeID, OfferId = row.OfferID, BuySell = row.BuySell, OpenOrderID = row.OpenOrderID, Amount = row.Amount, OpenRate = row.OpenRate, Stop = row.Stop, Limit = row.Limit });
                    }
                    return result;
                }
            }

            // Fallback：通过请求获取
            var factory = _session.getRequestFactory();
            if (factory == null) return result;

            var request = CreateRefreshRequest(factory, O2GTableType.Trades);
            if (request == null) return result;

            _responseHandler.SuppressTableOutput = true;
            var response = _responseHandler.SendRequestAndWait(request);
            _responseHandler.SuppressTableOutput = false;
            if (response == null) return result;

            var readerFactory = _session.getResponseReaderFactory();
            if (readerFactory == null) return result;

            var reader = readerFactory.createTradesTableReader(response);
            for (int i = 0; i < reader.Count; i++)
            {
                var row = reader.getRow(i);
                var instr = ResolveInstrumentName(row.OfferID);
                if (instrument != null && !string.Equals(instr, instrument, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                result.Add(new TradeInfo { TradeId = row.TradeID, OfferId = row.OfferID, BuySell = row.BuySell, OpenOrderID = row.OpenOrderID, Amount = row.Amount, OpenRate = row.OpenRate });
            }
            return result;
        }

        /// <summary>
        /// 获取所有 pending orders（可选按 instrument 过滤），支持 TableManager 和 fallback 模式
        /// </summary>
        public List<string> GetAllOrderIds(string? instrument = null)
        {
            var result = new List<string>();

            // 从 TableManager 获取
            if (TableManager != null)
            {
                var table = TableManager.GetTable(O2GTableType.Orders);
                if (table != null)
                {
                    var ordersTable = (O2GOrdersTable)table;
                    var iterator = new O2GTableIterator();
                    O2GOrderTableRow row;
                    while (ordersTable.getNextRow(iterator, out row))
                    {
                        if (instrument != null)
                        {
                            var instr = TableManager.FindInstrument(row.OfferID) ?? row.OfferID;
                            if (!string.Equals(instr, instrument, StringComparison.OrdinalIgnoreCase))
                            {
                                continue;
                            }
                        }
                        result.Add(row.OrderID);
                    }
                    return result;
                }
            }

            // Fallback：通过请求获取
            var factory = _session.getRequestFactory();
            if (factory == null) return result;

            var request = CreateRefreshRequest(factory, O2GTableType.Orders);
            if (request == null) return result;

            _responseHandler.SuppressTableOutput = true;
            var response = _responseHandler.SendRequestAndWait(request);
            _responseHandler.SuppressTableOutput = false;
            if (response == null) return result;

            var readerFactory = _session.getResponseReaderFactory();
            if (readerFactory == null) return result;

            var reader = readerFactory.createOrdersTableReader(response);
            for (int i = 0; i < reader.Count; i++)
            {
                var row = reader.getRow(i);
                if (instrument != null)
                {
                    var instr = ResolveInstrumentName(row.OfferID);
                    if (!string.Equals(instr, instrument, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                }
                result.Add(row.OrderID);
            }
            return result;
        }

        /// <summary>
        /// 从 Trades 数据计算并打印 Summary（request/response 模式的 fallback）
        /// </summary>
        public void PrintSummaryFromTrades()
        {
            var factory = _session.getRequestFactory();
            if (factory == null) return;

            var request = CreateRefreshRequest(factory, O2GTableType.Trades);
            if (request == null) return;

            _responseHandler.SuppressTableOutput = true;
            var response = _responseHandler.SendRequestAndWait(request);
            _responseHandler.SuppressTableOutput = false;
            if (response == null) return;

            var readerFactory = _session.getResponseReaderFactory();
            if (readerFactory == null) return;

            var reader = readerFactory.createTradesTableReader(response);

            // 按 OfferID 汇总
            var summary = new Dictionary<string, (string Instrument, double Amount, double BuyAmt, double SellAmt, double PL)>();

            for (int i = 0; i < reader.Count; i++)
            {
                var row = reader.getRow(i);
                var offerId = row.OfferID;
                var instrument = ResolveInstrumentName(offerId);
                var (bid, ask) = GetOfferPrice(offerId);

                if (!summary.ContainsKey(offerId))
                {
                    summary[offerId] = (instrument, 0, 0, 0, 0);
                }

                var entry = summary[offerId];
                var amount = row.Amount;
                var buySell = row.BuySell;
                var openRate = row.OpenRate;

                double pl = 0;
                if (buySell == "B")
                {
                    entry.BuyAmt += amount;
                    entry.Amount += amount;
                    if (bid > 0) pl = (bid - openRate) * amount;
                }
                else
                {
                    entry.SellAmt += amount;
                    entry.Amount -= amount;
                    if (ask > 0) pl = (openRate - ask) * amount;
                }

                if (!InstrumentResolver.IsQuoteCurrencyUsd(instrument))
                {
                    var currentPrice = buySell == "B" ? bid : ask;
                    if (currentPrice > 0) pl /= currentPrice;
                }

                entry.PL += pl;
                summary[offerId] = entry;
            }

            Console.WriteLine("\n=== Summary ===");
            Console.WriteLine($"{"Instrument",-12} {"Amount",10} {"BuyAmt",10} {"SellAmt",10} {"PL",10}");
            Console.WriteLine(new string('-', 79));
            double totalPL = 0;
            foreach (var kv in summary)
            {
                var s = kv.Value;
                Console.WriteLine($"{s.Instrument,-12} {s.Amount,10:F0} {s.BuyAmt,10:F0} {s.SellAmt,10:F0} {s.PL,10:F2}");
                totalPL += s.PL;
            }
            Console.WriteLine($"  sum = {totalPL:F2}");
            var balance = GetBalance();
            if (balance > 0)
            {
                var pct = totalPL / balance * 100;
                Console.WriteLine($"  pct = {pct:F2}%");
            }
        }

        public double GetBalance()
        {
            if (TableManager != null)
            {
                var tm = TableManager;
                var rawTable = tm.GetTable(O2GTableType.Accounts);
                if (rawTable == null)
                {
                    var sessionTm = _session.getTableManager();
                    if (sessionTm != null) rawTable = sessionTm.getTable(O2GTableType.Accounts);
                }
                if (rawTable != null)
                {
                    var accountsTable = (O2GAccountsTable)rawTable;
                    var iterator = new O2GTableIterator();
                    O2GAccountTableRow row;
                    if (accountsTable.getNextRow(iterator, out row))
                    {
                        return row.Balance;
                    }
                }
            }

            var factory = _session.getRequestFactory();
            if (factory == null) return 0;

            var request = factory.createRefreshTableRequest(O2GTableType.Accounts);
            if (request == null) return 0;

            _responseHandler.SuppressTableOutput = true;
            var response = _responseHandler.SendRequestAndWait(request);
            _responseHandler.SuppressTableOutput = false;
            if (response == null) return 0;

            var readerFactory = _session.getResponseReaderFactory();
            if (readerFactory == null) return 0;

            var reader = readerFactory.createAccountsTableReader(response);
            if (reader.Count > 0)
            {
                return reader.getRow(0).Balance;
            }

            return 0;
        }

        private double? GetTotalPL()
        {
            var factory = _session.getRequestFactory();
            if (factory == null) return null;

            var request = CreateRefreshRequest(factory, O2GTableType.Trades);
            if (request == null) return null;

            _responseHandler.SuppressTableOutput = true;
            var response = _responseHandler.SendRequestAndWait(request);
            _responseHandler.SuppressTableOutput = false;
            if (response == null) return null;

            var readerFactory = _session.getResponseReaderFactory();
            if (readerFactory == null) return null;

            var reader = readerFactory.createTradesTableReader(response);
            double totalPL = 0;

            for (int i = 0; i < reader.Count; i++)
            {
                var row = reader.getRow(i);
                var offerId = row.OfferID;
                var (bid, ask) = GetOfferPrice(offerId);
                var openRate = row.OpenRate;
                var amount = row.Amount;
                var buySell = row.BuySell;

                double pl = 0;
                if (buySell == "B" && bid > 0)
                    pl = (bid - openRate) * amount;
                else if (buySell == "S" && ask > 0)
                    pl = (openRate - ask) * amount;

                var instrument = ResolveInstrumentName(offerId);
                if (!InstrumentResolver.IsQuoteCurrencyUsd(instrument))
                {
                    var currentPrice = buySell == "B" ? bid : ask;
                    if (currentPrice > 0) pl /= currentPrice;
                }

                totalPL += pl;
            }
            return totalPL;
        }

        public void PrintAccountsFallback()
        {
            double? totalPL = GetTotalPL();

            var tm = _session.getTableManager();
            if (tm != null)
            {
                var rawTable = tm.getTable(O2GTableType.Accounts);
                if (rawTable != null)
                {
                    var accountsTable = (O2GAccountsTable)rawTable;
                    Console.WriteLine("\n=== Accounts ===");
                    Console.WriteLine($"{"ID",-12} {"Balance",10} {"Equity",10} {"BaseUnit",10} {"UsdMrgn",10} {"AvailMrgn",10} {"AvailMrgnPct",12}");
                    Console.WriteLine(new string('-', 81));

                    var iterator = new O2GTableIterator();
                    O2GAccountTableRow row;
                    while (accountsTable.getNextRow(iterator, out row))
                    {
                        Console.WriteLine($"{row.AccountID,-12} {row.Balance,10:F2} {row.Equity,10:F2} {row.BaseUnitSize,10} {row.UsedMargin,10:F2} {row.UsableMargin,10:F2} {row.UsableMarginInPercentage,12}");
                    }
                    return;
                }
            }

            // Final fallback: O2GAccountRow (no Equity/UsedMargin/UsableMargin)
            var factory = _session.getRequestFactory();
            if (factory == null) return;

            var request = CreateRefreshRequest(factory, O2GTableType.Accounts);
            if (request == null) return;

            _responseHandler.SuppressTableOutput = true;
            var response = _responseHandler.SendRequestAndWait(request);
            _responseHandler.SuppressTableOutput = false;
            if (response == null) return;

            var readerFactory = _session.getResponseReaderFactory();
            if (readerFactory == null) return;

            var reader = readerFactory.createAccountsTableReader(response);

            Console.WriteLine("\n=== Accounts ===");
            Console.WriteLine($"{"ID",-12} {"Balance",10} {"Equity",10} {"BaseUnit",10} {"UsdMrgn",10} {"AvailMrgn",10} {"AvailMrgnPct",12}");
            Console.WriteLine(new string('-', 81));
            for (int i = 0; i < reader.Count; i++)
            {
                var row = reader.getRow(i);
                var equity = totalPL.HasValue ? row.Balance + totalPL.Value : row.M2MEquity;
                Console.WriteLine($"{row.AccountID,-12} {row.Balance,10:F2} {equity,10:F2} {row.BaseUnitSize,10} {"--",10} {"--",10} {"--",12}");
            }
        }

        /// <summary>
        /// 创建表格刷新请求（自动选择 ByAccount 或普通方式）
        /// </summary>
        private O2GRequest? CreateRefreshRequest(O2GRequestFactory factory, O2GTableType tableType)
        {
            var needsAccount = tableType == O2GTableType.Orders ||
                               tableType == O2GTableType.Trades ||
                               tableType == O2GTableType.ClosedTrades ||
                               tableType == O2GTableType.Messages;

            if (needsAccount && !string.IsNullOrEmpty(_accountId))
            {
                return factory.createRefreshTableRequestByAccount(tableType, _accountId);
            }
            return factory.createRefreshTableRequest(tableType);
        }

        private string ResolveInstrumentName(string offerId)
        {
            if (_offerIdToInstrumentMap.TryGetValue(offerId, out var instrument))
            {
                return instrument;
            }
            return offerId;
        }

        // --- IO2GSessionStatus ---
        public void onSessionStatusChanged(O2GSessionStatusCode status)
        {
            if (status == O2GSessionStatusCode.Connected)
            {
                _loggedIn = true;
                _syncEvent.Set();
            }
            else if (status == O2GSessionStatusCode.Disconnected)
            {
                _loggedIn = false;
                _syncEvent.Set();
            }
        }

        public void onLoginFailed(string error)
        {
            Console.WriteLine($"login failed: {error}");
            _loggedIn = false;
            _syncEvent.Set();
        }
    }
}
