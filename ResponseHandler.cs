using System;
using System.Collections.Generic;
using System.Threading;
using fxcore2;

namespace FxcmCli
{
    public class ResponseHandler : IO2GResponseListener
    {
        private readonly O2GSession _session;
        private readonly Dictionary<string, EventWaitHandle> _requestEvents = new();
        private readonly Dictionary<string, O2GResponse> _responses = new();

        /// <summary>
        /// 控制是否在 onTablesUpdates 中输出实时更新到控制台
        /// </summary>
        public bool LiveQuotesEnabled { get; set; } = false;

        /// <summary>
        /// 控制是否输出 Command completed 消息（登录期间抑制）
        /// </summary>
        public bool SuppressCommandResponse { get; set; }

        /// <summary>
        /// 控制是否抑制 onRequestCompleted 中的表格输出（登录/初始化期间抑制）
        /// </summary>
        public bool SuppressTableOutput { get; set; }

        /// <summary>
        /// Offers 输出过滤列表（null 表示不过滤）
        /// </summary>
        public List<string> OfferFilter { get; set; }

        /// <summary>
        /// Trades 输出过滤 instrument（null 表示不过滤）
        /// </summary>
        public string TradeInstrumentFilter { get; set; }

        /// <summary>
        /// Orders 输出过滤 instrument（null 表示不过滤）
        /// </summary>
        public string OrderInstrumentFilter { get; set; }

        /// <summary>
        /// ClosedTrades 输出过滤 instrument（null 表示不过滤）
        /// </summary>
        public string ClosedTradeInstrumentFilter { get; set; }

        /// <summary>
        /// ClosedTrades 输出限制记录数量（0 表示不限制）
        /// </summary>
        public int ClosedTradeLimit { get; set; }

        /// <summary>
        /// OfferID→Instrument 查找表（由 SessionManager 设置）
        /// </summary>
        public Dictionary<string, string> InstrumentLookup { get; set; }

        /// <summary>
        /// OfferID→(Bid,Ask) 查找函数（由 SessionManager 设置）
        /// </summary>
        public Func<string, (double Bid, double Ask)> OfferPriceLookup { get; set; }

        /// <summary>
        /// 账户 BaseUnitSize（由 SessionManager 设置，用于计算 MinMargin）
        /// </summary>
        public int AccountBaseUnitSize { get; set; }

        /// <summary>
        /// OfferID→(Bid,Ask) 实时报价缓存（由 SessionManager 设置，onTablesUpdates 更新）
        /// </summary>
        public Dictionary<string, (double Bid, double Ask)> OfferPriceCache { get; set; }

        public ResponseHandler(O2GSession session)
        {
            _session = session;
        }

        /// <summary>
        /// 发送请求并等待响应完成
        /// </summary>
        public O2GResponse SendRequestAndWait(O2GRequest request, int timeoutMs = 10000)
        {
            var requestId = request.RequestID;
            var waitHandle = new EventWaitHandle(false, EventResetMode.AutoReset);
            lock (_requestEvents)
            {
                _requestEvents[requestId] = waitHandle;
            }

            _session.sendRequest(request);

            if (!waitHandle.WaitOne(timeoutMs))
            {
                Console.WriteLine($"Request {requestId} timed out after {timeoutMs}ms");
                lock (_requestEvents)
                {
                    _requestEvents.Remove(requestId);
                }
                return null;
            }

            O2GResponse response = null;
            lock (_responses)
            {
                if (_responses.TryGetValue(requestId, out var resp))
                {
                    response = resp;
                    _responses.Remove(requestId);
                }
            }

            lock (_requestEvents)
            {
                _requestEvents.Remove(requestId);
            }

            return response;
        }

        public void onRequestCompleted(string requestId, O2GResponse response)
        {
            if (response == null) return;

            var readerFactory = _session.getResponseReaderFactory();
            if (readerFactory == null) return;

            switch (response.Type)
            {
                case O2GResponseType.GetAccounts:
                    if (!SuppressTableOutput) HandleAccountsResponse(readerFactory, response);
                    break;
                case O2GResponseType.GetOffers:
                    if (!SuppressTableOutput) HandleOffersResponse(readerFactory, response);
                    break;
                case O2GResponseType.GetOrders:
                    if (!SuppressTableOutput) HandleOrdersResponse(readerFactory, response);
                    break;
                case O2GResponseType.GetTrades:
                    if (!SuppressTableOutput) HandleTradesResponse(readerFactory, response);
                    break;
                case O2GResponseType.GetClosedTrades:
                    if (!SuppressTableOutput) HandleClosedTradesResponse(readerFactory, response);
                    break;

                case O2GResponseType.CreateOrderResponse:
                    HandleOrderResponse(readerFactory, response, requestId);
                    break;
                case O2GResponseType.CommandResponse:
                    // Command response handled silently
                    break;
                case O2GResponseType.MarketDataSnapshot:
                    HandleMarketDataSnapshot(readerFactory, response);
                    break;
                default:
                    if (!SuppressTableOutput)
                        Console.WriteLine($"Response received: type={response.Type}, request={requestId}");
                    break;
            }

            // 释放等待该请求的信号
            lock (_responses)
            {
                _responses[requestId] = response;
            }
            lock (_requestEvents)
            {
                if (_requestEvents.TryGetValue(requestId, out var waitHandle))
                {
                    waitHandle.Set();
                }
            }
        }

        public void onRequestFailed(string requestId, string error)
        {
            Console.WriteLine($"Request failed: id={requestId}, error={error}");

            lock (_requestEvents)
            {
                if (_requestEvents.TryGetValue(requestId, out var waitHandle))
                {
                    waitHandle.Set();
                }
            }
        }

        public void onTablesUpdates(O2GResponse data)
        {
            if (data == null) return;

            var readerFactory = _session.getResponseReaderFactory();
            if (readerFactory == null) return;

            var reader = readerFactory.createTablesUpdatesReader(data);
            if (reader == null) return;

            for (int i = 0; i < reader.Count; i++)
            {
                var updateType = reader.getUpdateType(i);
                var tableType = reader.getUpdateTable(i);

                switch (tableType)
                {
                    case O2GTableType.Offers:
                        var offer = reader.getOfferRow(i);
                        // 始终更新报价缓存
                        if (updateType == O2GTableUpdateType.Insert || updateType == O2GTableUpdateType.Update)
                        {
                            if (OfferPriceCache != null)
                            {
                                OfferPriceCache[offer.OfferID] = (offer.Bid, offer.Ask);
                            }
                            if (LiveQuotesEnabled)
                            {
                                Console.WriteLine($"[QUOTE] {offer.Instrument} Bid={offer.Bid:F5} Ask={offer.Ask:F5}");
                            }
                        }
                        break;
                    case O2GTableType.Accounts:
                        var account = reader.getAccountRow(i);
                        if (LiveQuotesEnabled && updateType == O2GTableUpdateType.Update)
                        {
                            Console.WriteLine($"[ACCT] {account.AccountID} Balance={account.Balance:F2} M2MEquity={account.M2MEquity:F2}");
                        }
                        break;
                    case O2GTableType.Orders:
                        if (LiveQuotesEnabled)
                        {
                            var order = reader.getOrderRow(i);
                            Console.WriteLine($"[ORDER] {order.OrderID} {order.Type} {order.Status} {order.OfferID}");
                        }
                        break;
                    case O2GTableType.Trades:
                        if (LiveQuotesEnabled)
                        {
                            var trade = reader.getTradeRow(i);
                            Console.WriteLine($"[TRADE] {trade.TradeID} {trade.BuySell} {trade.OfferID} Amount={trade.Amount} OpenRate={trade.OpenRate:F5}");
                        }
                        break;
                    case O2GTableType.ClosedTrades:
                        if (LiveQuotesEnabled)
                        {
                            var closedTrade = reader.getClosedTradeRow(i);
                            Console.WriteLine($"[CLOSED] {closedTrade.TradeID} PL={closedTrade.GrossPL:F2}");
                        }
                        break;

                }
            }
        }

        private void HandleAccountsResponse(O2GResponseReaderFactory factory, O2GResponse response)
        {
            var reader = factory.createAccountsTableReader(response);
            Console.WriteLine("\n=== Accounts ===");
            Console.WriteLine($"{"ID",-12} {"Balance",12} {"M2MEquity",12} {"BaseUnit",10} {"AmountLimit",12}");
            Console.WriteLine(new string('-', 58));
            for (int i = 0; i < reader.Count; i++)
            {
                var row = reader.getRow(i);
                Console.WriteLine($"{row.AccountID,-12} {row.Balance,12:F2} {row.M2MEquity,12:F2} {row.BaseUnitSize,10} {row.AmountLimit,12}");
            }
        }

        private void HandleOffersResponse(O2GResponseReaderFactory factory, O2GResponse response)
        {
            var reader = factory.createOffersTableReader(response);
            Console.WriteLine("\n=== Offers ===");
            Console.WriteLine($"{"Instrument",-12} {"Bid",10} {"Ask",10} {"Spread",8} {"MinAmt",8} {"MinMargin",10}");
            Console.WriteLine(new string('-', 58));
            for (int i = 0; i < reader.Count; i++)
            {
                var row = reader.getRow(i);
                if (OfferFilter != null && OfferFilter.Count > 0 &&
                    !OfferFilter.Exists(f => string.Equals(f, row.Instrument, StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }
                var spread = (row.Ask - row.Bid) / row.PointSize;
                // MinMargin: 交易最少数量(baseUnitSize)需要的margin
                // 使用 ContractMultiplier * PointSize / Ask * baseUnitSize 近似计算
                var midPrice = (row.Bid + row.Ask) / 2;
                var minMargin = AccountBaseUnitSize > 0 && midPrice > 0
                    ? row.ContractMultiplier * row.PointSize / midPrice * AccountBaseUnitSize
                    : 0;
                Console.WriteLine($"{row.Instrument,-12} {row.Bid,10:F5} {row.Ask,10:F5} {spread,8:F1} {AccountBaseUnitSize,8} {minMargin,10:F2}");
            }
        }

        private void HandleOrdersResponse(O2GResponseReaderFactory factory, O2GResponse response)
        {
            var reader = factory.createOrdersTableReader(response);
            Console.WriteLine("\n=== Orders ===");
            Console.WriteLine($"{"OrderID",-12} {"Instrument",-12} {"Type",-6} {"BuySell",-4} {"Amount",8} {"Rate",10} {"Status",-10}");
            Console.WriteLine(new string('-', 62));
            for (int i = 0; i < reader.Count; i++)
            {
                var row = reader.getRow(i);
                var instrument = ResolveInstrument(row.OfferID);
                if (OrderInstrumentFilter != null && !string.Equals(instrument, OrderInstrumentFilter, StringComparison.OrdinalIgnoreCase))
                    continue;
                Console.WriteLine($"{row.OrderID,-12} {instrument,-12} {row.Type,-6} {row.BuySell,-4} {row.Amount,8} {row.Rate,10:F5} {row.Status,-10}");
            }
        }

        private void HandleTradesResponse(O2GResponseReaderFactory factory, O2GResponse response)
        {
            var reader = factory.createTradesTableReader(response);
            Console.WriteLine("\n=== Trades ===");
            Console.WriteLine($"{"TradeID",-12} {"Instrument",-12} {"BuySell",-4} {"Amount",8} {"PL",10} {"OpenRate",10} {"OpenTime",-16}");
            Console.WriteLine(new string('-', 72));
            for (int i = 0; i < reader.Count; i++)
            {
                var row = reader.getRow(i);
                var instrument = ResolveInstrument(row.OfferID);
                if (TradeInstrumentFilter != null && !string.Equals(instrument, TradeInstrumentFilter, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                var pl = CalcFloatingPL(row);
                Console.WriteLine($"{row.TradeID,-12} {instrument,-12} {row.BuySell,-4} {row.Amount,8} {pl,10:F2} {row.OpenRate,10:F5} {row.OpenTime,-16:MM/dd HH:mm:ss}");
            }
        }

        private string ResolveInstrument(string offerId)
        {
            if (InstrumentLookup != null && InstrumentLookup.TryGetValue(offerId, out var instr))
            {
                return instr;
            }
            return offerId;
        }

        private double CalcFloatingPL(O2GTradeRow trade)
        {
            if (OfferPriceLookup == null) return 0;
            var (bid, ask) = OfferPriceLookup(trade.OfferID);
            if (bid <= 0 || ask <= 0) return 0;

            double currentPrice = trade.BuySell == "B" ? bid : ask;
            double diff = trade.BuySell == "B" ? currentPrice - trade.OpenRate : trade.OpenRate - currentPrice;

            // 计算以报价货币为单位的 PL，然后转换为 USD
            double plInQuoteCurrency = diff * trade.Amount;

            // 判断报价货币是否为 USD：Ask 价格 > 10 通常是 JPY 等非 USD 报价
            // 对于 USD/JPY 等，PL 需要除以当前汇率转换为 USD
            // 对于 EUR/USD 等，PL 已经是 USD
            if (ask > 10)
            {
                // 非 USD 报价货币（如 JPY），需要除以当前汇率
                return plInQuoteCurrency / currentPrice;
            }
            return plInQuoteCurrency;
        }

        private void HandleClosedTradesResponse(O2GResponseReaderFactory factory, O2GResponse response)
        {
            var reader = factory.createClosedTradesTableReader(response);
            Console.WriteLine("\n=== Closed Trades ===");
            Console.WriteLine($"{"TradeID",-12} {"OfferID",-8} {"BuySell",-4} {"Amount",8} {"OpenRate",10} {"CloseRate",10} {"PL",10}");
            Console.WriteLine(new string('-', 62));
            int count = 0;
            for (int i = 0; i < reader.Count; i++)
            {
                var row = reader.getRow(i);
                var instrument = ResolveInstrument(row.OfferID);
                if (ClosedTradeInstrumentFilter != null && !string.Equals(instrument, ClosedTradeInstrumentFilter, StringComparison.OrdinalIgnoreCase))
                    continue;
                Console.WriteLine($"{row.TradeID,-12} {row.OfferID,-8} {row.BuySell,-4} {row.Amount,8} {row.OpenRate,10:F5} {row.CloseRate,10:F5} {row.GrossPL,10:F2}");
                count++;
                if (ClosedTradeLimit > 0 && count >= ClosedTradeLimit) break;
            }
        }

        private void HandleOrderResponse(O2GResponseReaderFactory factory, O2GResponse response, string requestId)
        {
            var reader = factory.createOrderResponseReader(response);
            // Order response handled silently (order ID available via reader.OrderID if needed)
        }

        private void HandleMarketDataSnapshot(O2GResponseReaderFactory factory, O2GResponse response)
        {
            var reader = factory.createMarketDataSnapshotReader(response);
            if (reader == null) return;

            Console.WriteLine($"\n=== Market Data ({reader.Count} bars) ===");
            if (reader.isBar)
            {
                Console.WriteLine($"{"Time",-20} {"BidO",10} {"BidH",10} {"BidL",10} {"BidC",10} {"Vol",8}");
                Console.WriteLine(new string('-', 68));
                for (int i = 0; i < reader.Count; i++)
                {
                    Console.WriteLine($"{reader.getDate(i),-20:yyyy-MM-dd HH:mm:ss} {reader.getBidOpen(i),10:F5} {reader.getBidHigh(i),10:F5} {reader.getBidLow(i),10:F5} {reader.getBidClose(i),10:F5} {reader.getVolume(i),8}");
                }
            }
            else
            {
                Console.WriteLine($"{"Time",-20} {"Bid",10} {"Ask",10}");
                Console.WriteLine(new string('-', 40));
                for (int i = 0; i < reader.Count; i++)
                {
                    Console.WriteLine($"{reader.getDate(i),-20:yyyy-MM-dd HH:mm:ss} {reader.getBid(i),10:F5} {reader.getAsk(i),10:F5}");
                }
            }
        }
    }
}
