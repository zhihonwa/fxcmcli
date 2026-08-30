namespace FxcmCli.Web
{
    public sealed class IdleReaper : BackgroundService
    {
        private readonly CliSessionManager _manager;
        private readonly WebOptions _options;
        private readonly ILogger<IdleReaper> _logger;

        public IdleReaper(CliSessionManager manager, WebOptions options, ILogger<IdleReaper> logger)
        {
            _manager = manager;
            _options = options;
            _logger = logger;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            var idle = TimeSpan.FromMinutes(_options.IdleTimeoutMinutes);
            var exitedGrace = TimeSpan.FromMinutes(2);

            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    var now = DateTime.UtcNow;
                    foreach (var proc in _manager.All.ToArray())
                    {
                        var lastActivity = new DateTime(proc.LastActivityTicksSafe, DateTimeKind.Utc);
                        if (proc.HasExited && now - lastActivity > exitedGrace)
                        {
                            _logger.LogInformation("清理已退出的会话 {Session}", proc.Id);
                            await _manager.RemoveAsync(proc.Id);
                        }
                        else if (!proc.HasExited && now - lastActivity > idle)
                        {
                            _logger.LogInformation("会话 {Session} 空闲超过 {Minutes} 分钟，自动关闭。", proc.Id, _options.IdleTimeoutMinutes);
                            await _manager.RemoveAsync(proc.Id);
                        }
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "空闲回收扫描异常。");
                }

                await Task.Delay(TimeSpan.FromSeconds(15), stoppingToken);
            }
        }
    }
}
