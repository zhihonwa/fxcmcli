using FxcmCli;

namespace FxcmCli.Web
{
    public sealed class NotifyDaemon : BackgroundService
    {
        private sealed class MonitorState
        {
            public FxcmSession? Session;
            public bool HandlerWired;
            public DateTime LastAttemptUtc = DateTime.MinValue;
            public string LastError = "";
        }

        private readonly CliSessionManager _cliSessions;
        private readonly WebOptions _options;
        private readonly ILogger<NotifyDaemon> _logger;
        private readonly Dictionary<int, MonitorState> _states = new();
        private readonly HashSet<string> _recentEvents = new();
        private bool _configMissingLogged;

        public NotifyDaemon(CliSessionManager cliSessions, WebOptions options, ILogger<NotifyDaemon> logger)
        {
            _cliSessions = cliSessions;
            _options = options;
            _logger = logger;
        }

        public async Task<Dictionary<string, (bool Ok, string Error)>> SendTestAsync()
        {
            var cfg = NotifyConfig.Load(_options.DataDir);
            if (cfg.Channels.Count == 0)
                return new Dictionary<string, (bool, string)> { ["none"] = (false, "未配置通知通道（data/notify.json）") };
            return await Notifier.SendAllAsync(cfg.Channels, "fxcmcli 测试通知", "如果你看到这条消息，说明通知通道配置成功。");
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            _logger.LogInformation("通知守护已启动，等待 data/notify.json 配置。");
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    await TickOnce(stoppingToken);
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "通知守护轮询异常。");
                }
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
            }
        }

        private async Task TickOnce(CancellationToken ct)
        {
            var cfg = NotifyConfig.Load(_options.DataDir);
            if (cfg.Profiles.Count == 0)
            {
                if (!_configMissingLogged)
                {
                    _logger.LogInformation("notify.json 未配置监控 Profile，守护处于待机状态。");
                    _configMissingLogged = true;
                }
                return;
            }
            _configMissingLogged = false;

            foreach (var pid in cfg.Profiles.Distinct())
            {
                ct.ThrowIfCancellationRequested();
                var subprocessActive = _cliSessions.All.Any(p => p.ProfileId == pid && !p.HasExited);

                if (!_states.TryGetValue(pid, out var st))
                {
                    st = new MonitorState();
                    _states[pid] = st;
                }

                if (subprocessActive)
                {
                    if (st.Session is { Sm.IsLoggedIn: true })
                    {
                        _logger.LogInformation("Profile {Pid} 终端会话活跃，通知监控暂时让位。", pid);
                        await DisconnectAsync(st);
                    }
                    continue;
                }

                if (st.Session != null && !st.Session.Sm.IsLoggedIn &&
                    st.Session.State == LiveSessionState.Error)
                {
                    await ResetAsync(st, pid);
                }

                if (st.Session == null)
                {
                    var profile = FindProfile(pid);
                    if (profile == null)
                    {
                        LogStateChange(st, pid, $"Profile {pid} 不存在于 appsettings.json");
                        continue;
                    }
                    st.Session = new FxcmSession(profile, _logger);
                }
                if (st.Session.Sm.IsLoggedIn)
                {
                    continue;
                }

                if (DateTime.UtcNow - st.LastAttemptUtc < TimeSpan.FromSeconds(60)) continue;

                st.LastAttemptUtc = DateTime.UtcNow;
                try
                {
                    await st.Session.EnsureConnectedAsync(ct);
                    WireHandler(pid, st, cfg);
                    LogStateChange(st, pid, null);
                }
                catch (Exception ex)
                {
                    LogStateChange(st, pid, ex.Message);
                }
            }
        }

        private void WireHandler(int pid, MonitorState st, NotifyConfig cfg)
        {
            if (st.HandlerWired) return;
            st.Session!.Sm.ResponseHandler.TradeEventOccurred += e =>
            {
                try { OnTradeEvent(e); } catch (Exception ex) { _logger.LogWarning(ex, "事件处理异常"); }
            };
            st.HandlerWired = true;
            _logger.LogInformation("Profile {Pid} 已挂接交易事件监听，通道数 {Channels}。", pid, cfg.Channels.Count);
        }

        private void OnTradeEvent(TradeEventInfo e)
        {
            var key = $"{e.Kind}:{e.TradeId}";
            if (!_recentEvents.Add(key)) return;
            if (_recentEvents.Count > 512) _recentEvents.Clear();

            string title, body;
            if (e.Kind == "open")
            {
                title = $"开仓 {e.Instrument}";
                body = $"{(e.BuySell == "B" ? "BUY" : "SELL")} {e.Amount} @ {e.OpenRate:F5}\nTradeID {e.TradeId}";
            }
            else
            {
                title = $"平仓 {e.Instrument}";
                body = $"{(e.BuySell == "B" ? "BUY" : "SELL")} {e.Amount}  PL {e.GrossPL:F2}  @ {e.CloseRate:F5}\nTradeID {e.TradeId}";
            }

            var cfg = NotifyConfig.Load(_options.DataDir);
            _logger.LogInformation("交易事件: {Title}", title);
            _ = Task.Run(async () =>
            {
                var results = await Notifier.SendAllAsync(cfg.Channels, title, body);
                foreach (var kv in results)
                    if (!kv.Value.Ok) _logger.LogWarning("通知发送失败 [{Chan}]: {Err}", kv.Key, kv.Value.Error);
            });
        }

        private async Task DisconnectAsync(MonitorState st)
        {
            try { if (st.Session != null) await st.Session.DisconnectAsync(); }
            catch (Exception ex) { _logger.LogDebug(ex, "monitor disconnect 异常"); }
            st.LastAttemptUtc = DateTime.UtcNow;
        }

        private async Task ResetAsync(MonitorState st, int pid)
        {
            _logger.LogInformation("Profile {Pid} 连接已断开（{Err}），将自动重连。", pid, st.LastError);
            if (st.Session != null) await st.Session.DisposeAsync();
            st.Session = null;
            st.HandlerWired = false;
        }

        private void LogStateChange(MonitorState st, int pid, string? error)
        {
            if (error == null)
            {
                if (st.LastError != "")
                {
                    st.LastError = "";
                    _logger.LogInformation("Profile {Pid} 监控连接成功。", pid);
                }
            }
            else if (st.LastError != error)
            {
                st.LastError = error;
                _logger.LogWarning("Profile {Pid} 监控连接失败: {Error}（60 秒后重试）", pid, error);
            }
        }

        private ProfileConfig? FindProfile(int id) =>
            ProfileManager.LoadSettingsFrom(_options.SettingsPath).Profiles.FirstOrDefault(p => p.ProfileId == id);
    }
}
