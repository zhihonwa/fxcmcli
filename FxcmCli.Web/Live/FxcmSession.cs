using FxcmCli;

namespace FxcmCli.Web
{
    public enum LiveSessionState { Disconnected, Connecting, Connected, Error }

    public sealed class FxcmSession : IAsyncDisposable
    {
        public int ProfileId { get; }
        public string ProfileName { get; }
        public LiveSessionState State { get; private set; } = LiveSessionState.Disconnected;
        public string? LastError { get; private set; }
        public DateTime? ConnectedAtUtc { get; private set; }
        public List<string> WatchList { get; private set; } = new();
        public SessionManager Sm { get; }

        private readonly ProfileConfig _profile;
        private readonly ILogger _logger;
        private readonly SemaphoreSlim _lifecycle = new(1, 1);
        private readonly SemaphoreSlim _ops = new(1, 1);
        private int _gen;

        public FxcmSession(ProfileConfig profile, ILogger logger)
        {
            ProfileId = profile.ProfileId;
            ProfileName = profile.ProfileName;
            _profile = profile;
            _logger = logger;
            Sm = new SessionManager();
        }

        public async Task EnsureConnectedAsync(CancellationToken ct)
        {
            if (State == LiveSessionState.Connected && Sm.IsLoggedIn) return;
            await _lifecycle.WaitAsync(ct);
            try
            {
                if (State == LiveSessionState.Connected && Sm.IsLoggedIn) return;

                State = LiveSessionState.Connecting;
                LastError = null;

                var password = ProfileManager.DecryptPassword(_profile.EncPassword);
                if (string.IsNullOrEmpty(password))
                    throw new InvalidOperationException("无法解密账户密码（可能该 Profile 是在其他用户/机器上创建的）。");

                var config = new FxcmConfig
                {
                    Login = _profile.AccNum,
                    Password = password,
                    ConnectionUrl = _profile.ConnectionUrl,
                    ConnectionType = _profile.AccountType,
                    ProfileName = _profile.ProfileName,
                    WatchList = new List<string>(_profile.WatchList),
                };

                var gen = ++_gen;
                var loginTask = Task.Run(() =>
                {
                    try
                    {
                        config.Validate();
                        return Sm.Login(config);
                    }
                    catch (Exception ex)
                    {
                        _logger.LogError(ex, "live login 异常 profile={Id}", ProfileId);
                        LastError = ex.Message;
                        return false;
                    }
                }, ct);

                var ok = await loginTask.WaitAsync(TimeSpan.FromSeconds(60), ct);
                if (!ok)
                    throw new InvalidOperationException(LastError ?? "登录失败。");

                WatchList = new List<string>(_profile.WatchList);
                State = LiveSessionState.Connected;
                ConnectedAtUtc = DateTime.UtcNow;
                _logger.LogInformation("live session 已连接 profile={Id}({Name}) account={Acc}", ProfileId, ProfileName, _profile.AccNum);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                State = LiveSessionState.Error;
                LastError ??= ex.Message;
                _logger.LogWarning("live session 连接失败 profile={Id}: {Err}", ProfileId, ex.Message);
                throw;
            }
            finally
            {
                _lifecycle.Release();
            }
        }

        public async Task DisconnectAsync()
        {
            await _lifecycle.WaitAsync();
            try
            {
                Interlocked.Increment(ref _gen);
                if (Sm.IsLoggedIn || State != LiveSessionState.Disconnected)
                {
                    var genNow = Volatile.Read(ref _gen);
                    await Task.Run(() =>
                    {
                        try { Sm.Logout(); } catch (Exception ex) { _logger.LogDebug(ex, "logout 异常"); }
                    });
                }
            }
            finally
            {
                State = LiveSessionState.Disconnected;
                ConnectedAtUtc = null;
                _lifecycle.Release();
            }
        }

        public async Task<T> RunOpAsync<T>(Func<Task<T>> op)
        {
            await _ops.WaitAsync();
            try { return await op(); }
            finally { _ops.Release(); }
        }

        public ValueTask DisposeAsync()
        {
            try { Sm.Dispose(); } catch { }
            _lifecycle.Dispose();
            _ops.Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
