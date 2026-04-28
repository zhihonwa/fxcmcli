#nullable enable
using System;
using System.Collections.Generic;
using System.Threading;
using fxcore2;

namespace FxcmCli
{
    public class TableManager : IO2GTableManagerListener, IO2GTableListener, IDisposable
    {
        private O2GTableManager? _tableManager;
        private readonly O2GSession _session;
        private readonly EventWaitHandle _loadedEvent = new(false, EventResetMode.AutoReset);
        private bool _isLoaded;

        public bool IsLoaded => _isLoaded;

        public TableManager(O2GSession session)
        {
            _session = session;
        }

        public bool WaitForLoad(int timeoutMs = 15000)
        {
            return _loadedEvent.WaitOne(timeoutMs) && _isLoaded;
        }

        public void PrintOffers(List<string>? watchList = null)
        {
            var table = GetTable(O2GTableType.Offers);
            if (table == null) return;

            // 获取账户信息用于计算 MinMargin
            int baseUnitSize = 0;
            var acctTable = GetTable(O2GTableType.Accounts);
            if (acctTable != null)
            {
                var accountsTable = (O2GAccountsTable)acctTable;
                var acctIter = new O2GTableIterator();
                O2GAccountTableRow acctRow;
                if (accountsTable.getNextRow(acctIter, out acctRow))
                {
                    baseUnitSize = acctRow.BaseUnitSize;
                }
            }

            var offersTable = (O2GOffersTable)table;
            Console.WriteLine("\n=== Offers ===");
            Console.WriteLine($"{"Instrument",-12} {"Bid",10} {"Ask",10} {"Spread",8} {"MinAmt",8} {"MinMargin",10} {"Status",-6}");
            Console.WriteLine(new string('-', 66));

            var iterator = new O2GTableIterator();
            O2GOfferTableRow row;
            while (offersTable.getNextRow(iterator, out row))
            {
                if (watchList != null && watchList.Count > 0 &&
                    !watchList.Exists(w => string.Equals(w, row.Instrument, StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }
                var spread = (row.Ask - row.Bid) / row.PointSize;
                var minMargin = baseUnitSize > 0 ? row.PipCost * baseUnitSize : 0;
                var status = row.SubscriptionStatus == Constants.SubscriptionStatuses.Tradable ? "T" :
                             row.SubscriptionStatus == Constants.SubscriptionStatuses.ViewOnly ? "V" :
                             row.SubscriptionStatus == Constants.SubscriptionStatuses.Disable ? "D" : row.SubscriptionStatus;
                Console.WriteLine($"{row.Instrument,-12} {row.Bid,10:F5} {row.Ask,10:F5} {spread,8:F1} {baseUnitSize,8} {minMargin,10:F2} {status,-6}");
            }
        }

        public void PrintAccounts()
        {
            var table = GetTable(O2GTableType.Accounts);
            if (table == null) return;

            var accountsTable = (O2GAccountsTable)table;
            Console.WriteLine("\n=== Accounts ===");
            Console.WriteLine($"{"ID",-12} {"Balance",12} {"Equity",12} {"UsedMargin",12} {"UsableMargin",12} {"MaintMargin",12} {"Maint%",6} {"PL",10}");
            Console.WriteLine(new string('-', 88));

            var iterator = new O2GTableIterator();
            O2GAccountTableRow row;
            while (accountsTable.getNextRow(iterator, out row))
            {
                var usableMaintMargin = row.Equity - row.UsedMargin3;
                Console.WriteLine($"{row.AccountID,-12} {row.Balance,12:F2} {row.Equity,12:F2} {row.UsedMargin,12:F2} {row.UsableMargin,12:F2} {usableMaintMargin,12:F2} {row.UsableMaintMarginInPercentage,6} {row.GrossPL,10:F2}");
            }
        }

        public void PrintOrders(string? instrument = null)
        {
            var table = GetTable(O2GTableType.Orders);
            if (table == null) return;

            var ordersTable = (O2GOrdersTable)table;
            Console.WriteLine("\n=== Orders ===");
            Console.WriteLine($"{"OrderID",-12} {"Instrument",-12} {"Type",-6} {"BuySell",-4} {"Amount",8} {"Rate",10} {"Stop",10} {"Limit",10} {"Status",-10}");
            Console.WriteLine(new string('-', 82));

            var iterator = new O2GTableIterator();
            O2GOrderTableRow row;
            while (ordersTable.getNextRow(iterator, out row))
            {
                var instr = FindInstrument(row.OfferID) ?? row.OfferID;
                if (instrument != null && !instr.Equals(instrument, StringComparison.OrdinalIgnoreCase))
                    continue;
                Console.WriteLine($"{row.OrderID,-12} {instr,-12} {row.Type,-6} {row.BuySell,-4} {row.Amount,8} {row.Rate,10:F5} {row.Stop,10:F5} {row.Limit,10:F5} {row.Status,-10}");
            }
        }

        public void PrintTrades(string? instrument = null)
        {
            var table = GetTable(O2GTableType.Trades);
            if (table == null) return;

            var tradesTable = (O2GTradesTable)table;
            Console.WriteLine("\n=== Trades ===");
            Console.WriteLine($"{"TradeID",-12} {"Instrument",-12} {"BuySell",-4} {"Amount",8} {"PL",10} {"Life",6} {"OpenRate",10} {"UsedMargin",10}");
            Console.WriteLine(new string('-', 72));

            var now = DateTime.UtcNow;
            var iterator = new O2GTableIterator();
            O2GTradeTableRow row;
            while (tradesTable.getNextRow(iterator, out row))
            {
                if (instrument != null && !string.Equals(row.Instrument, instrument, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                var life = (now - row.OpenTime).TotalHours;
                Console.WriteLine($"{row.TradeID,-12} {row.Instrument,-12} {row.BuySell,-4} {row.Amount,8} {row.GrossPL,10:F2} {life,6:F1} {row.OpenRate,10:F5} {row.UsedMargin,10:F2}");
            }
        }

        public void PrintClosedTrades(string? instrument = null, int limit = 0)
        {
            var table = GetTable(O2GTableType.ClosedTrades);
            if (table == null) return;

            var closedTable = (O2GClosedTradesTable)table;
            Console.WriteLine("\n=== Closed Trades ===");
            Console.WriteLine($"{"TradeID",-12} {"Instrument",-12} {"BuySell",-4} {"Amount",8} {"OpenRate",10} {"CloseRate",10} {"PL",10}");
            Console.WriteLine(new string('-', 66));

            var iterator = new O2GTableIterator();
            O2GClosedTradeTableRow row;
            int count = 0;
            double totalPL = 0;
            while (closedTable.getNextRow(iterator, out row))
            {
                if (instrument != null && !row.Instrument.Equals(instrument, StringComparison.OrdinalIgnoreCase))
                    continue;
                Console.WriteLine($"{row.TradeID,-12} {row.Instrument,-12} {row.BuySell,-4} {row.Amount,8} {row.OpenRate,10:F5} {row.CloseRate,10:F5} {row.GrossPL,10:F2}");
                totalPL += row.GrossPL;
                count++;
                if (limit > 0 && count >= limit) break;
            }
            Console.WriteLine($"  sum = {totalPL:F2}");
        }

        public void PrintSummary()
        {
            var table = GetTable(O2GTableType.Summary);
            if (table == null) return;

            var summaryTable = (O2GSummaryTable)table;
            Console.WriteLine("\n=== Summary ===");
            Console.WriteLine($"{"Instrument",-12} {"Amount",10} {"BuyAmt",10} {"SellAmt",10} {"GrossPL",10} {"NetPL",10} {"UsedMargin",10}");
            Console.WriteLine(new string('-', 72));

            var iterator = new O2GTableIterator();
            O2GSummaryTableRow row;
            double totalPL = 0;
            while (summaryTable.getNextRow(iterator, out row))
            {
                Console.WriteLine($"{row.Instrument,-12} {row.Amount,10:F0} {row.BuyAmount,10:F0} {row.SellAmount,10:F0} {row.GrossPL,10:F2} {row.NetPL,10:F2} {row.UsedMargin,10:F2}");
                totalPL += row.GrossPL;
            }
            Console.WriteLine($"  sum = {totalPL:F2}");
        }

        /// <summary>
        /// 查找指定 OfferID 的品种名称
        /// </summary>
        public string? FindInstrument(string offerId)
        {
            var table = GetTable(O2GTableType.Offers);
            if (table == null) return null;

            var offersTable = (O2GOffersTable)table;
            O2GOfferTableRow row;
            if (offersTable.findRow(offerId, out row))
            {
                return row.Instrument;
            }
            return null;
        }

        /// <summary>
        /// 列出所有可用品种名称（用于调试/错误提示）
        /// </summary>
        public List<string> ListInstruments()
        {
            var result = new List<string>();
            var table = GetTable(O2GTableType.Offers);
            if (table == null) return result;

            var offersTable = (O2GOffersTable)table;
            var iterator = new O2GTableIterator();
            O2GOfferTableRow row;
            while (offersTable.getNextRow(iterator, out row))
            {
                result.Add(row.Instrument);
            }
            return result;
        }

        /// <summary>
        /// 获取指定品种的 OfferID（支持 EUR/USD 和 EURUSD 格式）
        /// </summary>
        public string? FindOfferId(string instrument)
        {
            if (_tableManager == null) return null;

            var table = _tableManager.getTable(O2GTableType.Offers);
            if (table == null) return null;

            var offersTable = (O2GOffersTable)table;
            var candidates = InstrumentResolver.GetCandidates(instrument);

            var iterator = new O2GTableIterator();
            O2GOfferTableRow row;
            while (offersTable.getNextRow(iterator, out row))
            {
                foreach (var candidate in candidates)
                {
                    if (string.Equals(row.Instrument, candidate, StringComparison.OrdinalIgnoreCase))
                    {
                        return row.OfferID;
                    }
                }
            }

            return null;
        }

        internal O2GTable? GetTable(O2GTableType type)
        {
            if (_tableManager == null)
            {
                Console.WriteLine("TableManager not loaded.");
                return null;
            }

            var table = _tableManager.getTable(type);
            if (table == null)
            {
                Console.WriteLine($"Table {type} not available.");
                return null;
            }

            if (table.getStatus() != O2GTableStatus.Refreshed)
            {
                Console.WriteLine($"Table {type} is {table.getStatus()}, not ready.");
                return null;
            }

            return table;
        }

        // --- IO2GTableManagerListener ---
        public void onStatusChanged(O2GTableManagerStatus status, O2GTableManager tableManager)
        {
            if (status == O2GTableManagerStatus.TablesLoaded)
            {
                _tableManager = tableManager;
                _isLoaded = true;
                _loadedEvent.Set();
            }
            else if (status == O2GTableManagerStatus.TablesLoadFailed)
            {
                _isLoaded = false;
                _loadedEvent.Set();
            }
        }

        // --- IO2GTableListener ---
        public void onAdded(string rowID, O2GRow rowData)
        {
            // 实时更新由 onTablesUpdates 处理，此处不重复输出
        }

        public void onChanged(string rowID, O2GRow rowData)
        {
        }

        public void onDeleted(string rowID, O2GRow rowData)
        {
        }

        public void onStatusChanged(O2GTableStatus status)
        {
        }

        public void Dispose()
        {
            _loadedEvent.Dispose();
        }
    }
}
