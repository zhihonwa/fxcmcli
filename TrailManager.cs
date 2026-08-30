#nullable enable
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using fxcore2;

namespace FxcmCli
{
    public enum TrailMethod
    {
        Ema,
        Sma,
        Atr,
        Pip
    }

    public class TrailRule
    {
        [JsonPropertyName("tradeId")]
        public string TradeId { get; set; } = "";
        [JsonPropertyName("offerId")]
        public string OfferId { get; set; } = "";
        [JsonPropertyName("symbolName")]
        public string SymbolName { get; set; } = "";
        [JsonPropertyName("timeFrame")]
        public int TimeFrame { get; set; }
        [JsonPropertyName("method")]
        public string Method { get; set; } = "";
        [JsonPropertyName("parameter")]
        public double Parameter { get; set; }
        [JsonPropertyName("interval")]
        public int Interval { get; set; } = 2;
    }

    public static class TimeFrameMapper
    {
        private static readonly Dictionary<int, string> _toTimeframeId = new()
        {
            { 1, "m1" },
            { 5, "m5" },
            { 15, "m15" },
            { 30, "m30" },
            { 60, "H1" },
            { 240, "H4" },
            { 1440, "D1" },
            { 10080, "W1" },
            { 43200, "M1" }
        };

        private static readonly Dictionary<int, string> _toDisplay = new()
        {
            { 1, "1m" },
            { 5, "5m" },
            { 15, "15m" },
            { 30, "30m" },
            { 60, "1h" },
            { 240, "4h" },
            { 1440, "1d" },
            { 10080, "1w" },
            { 43200, "1M" }
        };

        public static bool IsValid(int timeFrame) => _toTimeframeId.ContainsKey(timeFrame);

        public static string ToTimeframeId(int timeFrame) => _toTimeframeId.GetValueOrDefault(timeFrame, "H1");

        public static string ToDisplay(int timeFrame) => _toDisplay.GetValueOrDefault(timeFrame, $"{timeFrame}m");

        public static readonly IReadOnlySet<int> ValidValues = _toTimeframeId.Keys.ToHashSet();
    }

    public class TrailSettings
    {
        [JsonPropertyName("trailRules")]
        public List<TrailRule> TrailRules { get; set; } = new();
        [JsonPropertyName("quiet")]
        public bool Quiet { get; set; }
    }

    public static class TrailIndicatorCalculator
    {
        public static double CalcEma(List<double> closes, int period)
        {
            if (closes.Count < period || period <= 0) return 0;
            var k = 2.0 / (period + 1);
            var ema = closes[0];
            for (int i = 1; i < closes.Count; i++)
            {
                ema = closes[i] * k + ema * (1 - k);
            }
            return ema;
        }

        public static double CalcSma(List<double> closes, int period)
        {
            if (closes.Count < period || period <= 0) return 0;
            double sum = 0;
            for (int i = closes.Count - period; i < closes.Count; i++)
            {
                sum += closes[i];
            }
            return sum / period;
        }

        public static double CalcAtr(List<(double High, double Low, double Close)> bars, int period)
        {
            if (bars.Count < period + 1 || period <= 0) return 0;
            var trueRanges = new List<double>();
            for (int i = 1; i < bars.Count; i++)
            {
                var prev = bars[i - 1];
                var curr = bars[i];
                var highLow = curr.High - curr.Low;
                var highClose = Math.Abs(curr.High - prev.Close);
                var lowClose = Math.Abs(curr.Low - prev.Close);
                trueRanges.Add(Math.Max(highLow, Math.Max(highClose, lowClose)));
            }
            if (trueRanges.Count < period) return 0;
            double atr = 0;
            for (int i = 0; i < period; i++)
            {
                atr += trueRanges[i];
            }
            atr /= period;
            for (int i = period; i < trueRanges.Count; i++)
            {
                atr = (atr * (period - 1) + trueRanges[i]) / period;
            }
            return atr;
        }

        public static double CalcRsi(List<double> closes, int period)
        {
            if (closes.Count < period + 1 || period <= 0) return 0;
            double avgGain = 0, avgLoss = 0;
            for (int i = 1; i <= period; i++)
            {
                var diff = closes[i] - closes[i - 1];
                if (diff > 0) avgGain += diff; else avgLoss -= diff;
            }
            avgGain /= period;
            avgLoss /= period;
            for (int i = period + 1; i < closes.Count; i++)
            {
                var diff = closes[i] - closes[i - 1];
                var gain = diff > 0 ? diff : 0;
                var loss = diff < 0 ? -diff : 0;
                avgGain = (avgGain * (period - 1) + gain) / period;
                avgLoss = (avgLoss * (period - 1) + loss) / period;
            }
            if (avgGain <= 0 && avgLoss <= 0) return 50;
            if (avgLoss <= 0) return 100;
            var rs = avgGain / avgLoss;
            return 100 - 100 / (1 + rs);
        }

        public static double PipToPrice(string instrument, double pips)
        {
            var isJpy = instrument.IndexOf("JPY", StringComparison.OrdinalIgnoreCase) >= 0;
            var pipSize = isJpy ? 0.01 : 0.0001;
            return pips * pipSize;
        }
    }

    public class TrailManager : IDisposable
    {
        private static readonly string SettingsPath = Path.Combine(AppContext.BaseDirectory, "trailsettings.json");
        private readonly SessionManager _sessionManager;
        private readonly ConcurrentDictionary<string, TrailRule> _rules = new();
        private readonly ConcurrentDictionary<string, double> _lastSetStop = new();
        private Timer? _scanTimer;
        private bool _disposed;
        private readonly object _lock = new();
        private int _defaultInterval = 2;

        public int DefaultInterval => _defaultInterval;

        public bool Quiet { get; set; }

        public TrailManager(SessionManager sessionManager)
        {
            _sessionManager = sessionManager;
            LoadRules();
        }

        public void StartScanning()
        {
            if (_scanTimer != null) return;
            var interval = TimeSpan.FromSeconds(_defaultInterval);
            _scanTimer = new Timer(OnScanTick, null, interval, interval);
            Console.WriteLine($"[trail] scanner started ({_defaultInterval}s interval).");
        }

        public void StopScanning()
        {
            _scanTimer?.Dispose();
            _scanTimer = null;
            Console.WriteLine("[trail] scanner stopped.");
        }

        public bool IsScanning => _scanTimer != null;

        public TrailRule? SetRule(string tradeId, int timeFrame, string method, double parameter, int interval)
        {
            var tradeInfo = _sessionManager.FindTradeInfo(tradeId);
            if (tradeInfo == null)
            {
                Console.WriteLine($"error: trade '{tradeId}' not found.");
                return null;
            }

            if (!TimeFrameMapper.IsValid(timeFrame))
            {
                Console.WriteLine($"error: invalid timeFrame '{timeFrame}'. valid: {string.Join(", ", TimeFrameMapper.ValidValues.OrderBy(x => x))}.");
                return null;
            }

            if (interval <= 0)
            {
                Console.WriteLine($"error: interval must be a positive integer, got '{interval}'.");
                return null;
            }

            var trailMethod = method.ToLower();
            if (trailMethod != "ema" && trailMethod != "sma" && trailMethod != "atr" && trailMethod != "pip")
            {
                Console.WriteLine($"error: unknown method '{method}'. supported: ema, sma, atr, pip.");
                return null;
            }

            var symbolName = _sessionManager.FindInstrumentByOfferId(tradeInfo.OfferId) ?? tradeInfo.OfferId;

            var rule = new TrailRule
            {
                TradeId = tradeId,
                OfferId = tradeInfo.OfferId,
                SymbolName = symbolName,
                TimeFrame = timeFrame,
                Method = trailMethod,
                Parameter = parameter,
                Interval = interval
            };

            _rules[tradeId] = rule;
            SaveRules();

            if (!IsScanning) StartScanning();

            return rule;
        }

        public List<TrailRule> ListRules()
        {
            return new List<TrailRule>(_rules.Values);
        }

        public double GetCurrentStop(string tradeId)
        {
            return _lastSetStop.TryGetValue(tradeId, out var stop) ? stop : 0;
        }

        public void SaveSettings()
        {
            SaveRules();
        }

        public bool RemoveRule(string tradeId)
        {
            if (_rules.TryRemove(tradeId, out _))
            {
                SaveRules();
                return true;
            }
            return false;
        }

        private void OnScanTick(object? state)
        {
            lock (_lock)
            {
                try
                {
                    ScanAndAdjust();
                }
                catch (Exception ex)
                {
                    if (!Quiet) Console.WriteLine($"[trail] scan error: {ex.Message}");
                }
            }
        }

        private void ScanAndAdjust()
        {
            if (_rules.IsEmpty) return;

            var factory = _sessionManager.Session.getRequestFactory();
            if (factory == null) return;

            var accountId = GetAccountId();
            var tradesToRemove = new List<string>();

            _sessionManager.ResponseHandler.SuppressRequestErrors = true;

            try
            {
                foreach (var kv in _rules)
                {
                    var rule = kv.Value;
                    var tradeId = rule.TradeId;

                    var tradeInfo = _sessionManager.FindTradeInfo(tradeId);
                    if (tradeInfo == null)
                    {
                        tradesToRemove.Add(tradeId);
                        continue;
                    }

                    var (bid, ask) = _sessionManager.GetOfferPriceFromCache(tradeInfo.OfferId);
                    if (bid <= 0 || ask <= 0) continue;

                    double? trailPrice = CalculateTrailPrice(rule);
                    if (trailPrice == null || trailPrice.Value <= 0) continue;

                    double newStop = trailPrice.Value;

                    if (tradeInfo.BuySell == Constants.Buy && newStop >= bid) continue;
                    if (tradeInfo.BuySell == Constants.Sell && newStop <= ask) continue;

                    if (_lastSetStop.TryGetValue(tradeId, out var lastStop) &&
                        Math.Abs(newStop - lastStop) < 0.000001)
                        continue;

                    var currentStop = tradeInfo.Stop;
                    bool shouldModify = false;

                    if (tradeInfo.BuySell == Constants.Buy)
                    {
                        if (currentStop <= 0 || newStop > currentStop)
                            shouldModify = true;
                    }
                    else
                    {
                        if (currentStop <= 0 || newStop < currentStop)
                            shouldModify = true;
                    }

                    if (!shouldModify) continue;

                    var linkedOrders = _sessionManager.FindLinkedOrders(tradeId);
                    foreach (var ord in linkedOrders)
                    {
                        if (ord.Type == "S" || ord.Type == "SE")
                        {
                            var delValueMap = factory.createValueMap();
                            delValueMap.setString(O2GRequestParamsEnum.Command, Constants.Commands.DeleteOrder);
                            delValueMap.setString(O2GRequestParamsEnum.OrderID, ord.OrderId);
                            if (accountId != null) delValueMap.setString(O2GRequestParamsEnum.AccountID, accountId);
                            var delRequest = factory.createOrderRequest(delValueMap);
                            if (delRequest != null)
                                _sessionManager.ResponseHandler.SendRequestAndWait(delRequest);
                        }
                    }

                    var closeBuySell = tradeInfo.BuySell == Constants.Buy ? Constants.Sell : Constants.Buy;
                    var valueMap = factory.createValueMap();
                    valueMap.setString(O2GRequestParamsEnum.Command, Constants.Commands.CreateOrder);
                    valueMap.setString(O2GRequestParamsEnum.OrderType, Constants.Orders.Stop);
                    valueMap.setString(O2GRequestParamsEnum.TradeID, tradeId);
                    valueMap.setString(O2GRequestParamsEnum.OfferID, tradeInfo.OfferId);
                    valueMap.setString(O2GRequestParamsEnum.BuySell, closeBuySell);
                    valueMap.setInt(O2GRequestParamsEnum.Amount, tradeInfo.Amount);
                    valueMap.setDouble(O2GRequestParamsEnum.Rate, newStop);
                    if (accountId != null) valueMap.setString(O2GRequestParamsEnum.AccountID, accountId);

                    var request = factory.createOrderRequest(valueMap);
                    if (request != null)
                    {
                        var response = _sessionManager.ResponseHandler.SendRequestAndWait(request);
                        if (response != null)
                        {
                            _lastSetStop[tradeId] = newStop;
                            if (!Quiet) Console.WriteLine($"[trail] {tradeId} stop {currentStop:F5} -> {newStop:F5}");
                        }
                    }
                }
            }
            finally
            {
                _sessionManager.ResponseHandler.SuppressRequestErrors = false;
            }

            foreach (var tradeId in tradesToRemove)
            {
                _rules.TryRemove(tradeId, out _);
                _lastSetStop.TryRemove(tradeId, out _);
                if (!Quiet) Console.WriteLine($"[trail] removed rule for trade {tradeId} (trade no longer exists).");
            }

            if (tradesToRemove.Count > 0) SaveRules();
        }

        private double? CalculateTrailPrice(TrailRule rule)
        {
            var (closes, bars) = GetHistoricalData(rule.OfferId, rule.TimeFrame);
            if (closes == null || closes.Count == 0) return null;

            var (bid, ask) = _sessionManager.GetOfferPriceFromCache(rule.OfferId);
            if (bid <= 0 || ask <= 0) return null;

            var tradeInfo = _sessionManager.FindTradeInfo(rule.TradeId);
            if (tradeInfo == null) return null;

            switch (rule.Method.ToLower())
            {
                case "ema":
                    {
                        var period = (int)rule.Parameter;
                        if (period <= 0) return null;
                        closes.Add(tradeInfo.BuySell == Constants.Buy ? bid : ask);
                        var ema = TrailIndicatorCalculator.CalcEma(closes, period);
                        return ema;
                    }
                case "sma":
                    {
                        var period = (int)rule.Parameter;
                        if (period <= 0) return null;
                        closes.Add(tradeInfo.BuySell == Constants.Buy ? bid : ask);
                        var sma = TrailIndicatorCalculator.CalcSma(closes, period);
                        return sma;
                    }
                case "atr":
                    {
                        var multiplier = rule.Parameter;
                        if (multiplier <= 0) multiplier = 2.0;
                        var currentPrice = tradeInfo.BuySell == Constants.Buy ? bid : ask;
                        if (bars != null && bars.Count > 1)
                        {
                            bars.Add((Math.Max(ask, bid), Math.Min(bid, ask), currentPrice));
                            var atr = TrailIndicatorCalculator.CalcAtr(bars, 14);
                            if (atr <= 0) return null;
                            if (tradeInfo.BuySell == Constants.Buy)
                                return currentPrice - atr * multiplier;
                            else
                                return currentPrice + atr * multiplier;
                        }
                        return null;
                    }
                case "pip":
                    {
                        var pipDist = TrailIndicatorCalculator.PipToPrice(rule.SymbolName, rule.Parameter);
                        var currentPrice = tradeInfo.BuySell == Constants.Buy ? bid : ask;
                        if (tradeInfo.BuySell == Constants.Buy)
                            return currentPrice - pipDist;
                        else
                            return currentPrice + pipDist;
                    }
                default:
                    return null;
            }
        }

        public (List<double>? closes, List<(double High, double Low, double Close)>? bars) GetHistoricalData(string offerId, int timeFrame)
        {
            var factory = _sessionManager.Session.getRequestFactory();
            if (factory == null) return (null, null);

            var instrument = _sessionManager.FindInstrumentByOfferId(offerId);
            if (instrument == null) return (null, null);

            var tfId = TimeFrameMapper.ToTimeframeId(timeFrame);
            var timeframes = factory.Timeframes;
            O2GTimeframe? tf = null;
            for (int i = 0; i < timeframes.Count; i++)
            {
                if (timeframes[i].ID == tfId)
                {
                    tf = timeframes[i];
                    break;
                }
            }
            if (tf == null) return (null, null);

            var request = factory.createMarketDataSnapshotRequestInstrument(instrument, tf, 300);
            if (request == null) return (null, null);

            var now = DateTime.UtcNow;
            var from = now.AddDays(-30);
            factory.fillMarketDataSnapshotRequestTime(request, from, now, false, O2GCandleOpenPriceMode.PreviousClose);

            _sessionManager.ResponseHandler.SuppressTableOutput = true;
            var response = _sessionManager.ResponseHandler.SendRequestAndWait(request);
            _sessionManager.ResponseHandler.SuppressTableOutput = false;

            if (response == null) return (null, null);

            var readerFactory = _sessionManager.Session.getResponseReaderFactory();
            if (readerFactory == null) return (null, null);

            var reader = readerFactory.createMarketDataSnapshotReader(response);
            if (reader == null || !reader.isBar || reader.Count == 0) return (null, null);

            var closes = new List<double>();
            var bars = new List<(double High, double Low, double Close)>();

            for (int i = 0; i < reader.Count; i++)
            {
                var close = reader.getBidClose(i);
                var high = reader.getBidHigh(i);
                var low = reader.getBidLow(i);
                closes.Add(close);
                bars.Add((high, low, close));
            }

            return (closes, bars);
        }

        private string? GetAccountId()
        {
            if (!string.IsNullOrEmpty(_sessionManager.AccountId))
                return _sessionManager.AccountId;

            if (_sessionManager.TableManager == null) return null;

            var table = _sessionManager.Session.getTableManager()?.getTable(O2GTableType.Accounts);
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

        private void SaveRules()
        {
            try
            {
                var settings = new TrailSettings { TrailRules = new List<TrailRule>(_rules.Values), Quiet = Quiet };
                var json = JsonSerializer.Serialize(settings, TrailJsonContext.Default.TrailSettings);
                File.WriteAllText(SettingsPath, json);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[trail] error saving rules: {ex.Message}");
            }
        }

        private void LoadRules()
        {
            try
            {
                if (!File.Exists(SettingsPath)) return;
                var json = File.ReadAllText(SettingsPath);
                var settings = JsonSerializer.Deserialize(json, TrailJsonContext.Default.TrailSettings);
                if (settings != null)
                {
                    Quiet = settings.Quiet;
                }
                if (settings?.TrailRules != null)
                {
                    foreach (var rule in settings.TrailRules)
                    {
                        _rules[rule.TradeId] = rule;
                    }
                    if (_rules.Count > 0)
                    {
                        Console.WriteLine($"[trail] loaded {_rules.Count} rule(s) from saved settings.");
                    }
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[trail] error loading rules: {ex.Message}");
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            StopScanning();
        }
    }

    [JsonSourceGenerationOptions(WriteIndented = true)]
    [JsonSerializable(typeof(TrailSettings))]
    [JsonSerializable(typeof(TrailRule))]
    internal partial class TrailJsonContext : JsonSerializerContext { }
}