using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net.WebSockets;
using System.Text;
using System.Threading.Channels;

namespace FxcmCli.Web
{
    public sealed class CliProcess : IAsyncDisposable
    {
        private const long MaxHistoryBytes = 256 * 1024;
        private const short WsCloseProcessExited = 4000;

        public string Id { get; } = Guid.NewGuid().ToString("N")[..10];
        public string Label { get; }
        public int ProfileId { get; }
        private long _lastActivityTicks = DateTime.UtcNow.Ticks;
        public long LastActivityTicksSafe => Volatile.Read(ref _lastActivityTicks);
        public DateTime StartedAtUtc { get; } = DateTime.UtcNow;
        public bool HasExited { get; private set; }
        public int? ExitCode { get; private set; }

        private readonly Process _proc;
        private readonly ILogger _logger;
        private readonly object _histLock = new();
        private readonly List<byte[]> _history = new();
        private long _historyBytes;
        private readonly object _subLock = new();
        private readonly List<Channel<byte[]>> _subs = new();
        private readonly SemaphoreSlim _stdinLock = new(1, 1);
        private int _pumpsPending;
        private readonly Task _reapTask;

        private CliProcess(Process proc, int profileId, string label, ILogger logger)
        {
            _proc = proc;
            ProfileId = profileId;
            Label = label;
            _logger = logger;
            _proc.EnableRaisingEvents = true;
            _reapTask = Task.Run(() => { try { _proc.WaitForExit(); } catch { } OnPumpFinished(); });
        }

        public static CliProcess Start(string exePath, string[] args, string workDir, string? ldLibraryPath, ILogger logger)
        {
            var psi = new ProcessStartInfo
            {
                FileName = exePath,
                UseShellExecute = false,
                WorkingDirectory = workDir,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
                CreateNoWindow = true,
            };
            foreach (var a in args) psi.ArgumentList.Add(a);
            if (!string.IsNullOrEmpty(ldLibraryPath)) psi.Environment["LD_LIBRARY_PATH"] = ldLibraryPath;
            psi.Environment["TERM"] = "xterm-256color";
            psi.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";

            Process proc;
            try
            {
                proc = Process.Start(psi) ?? throw new InvalidOperationException("进程启动失败。");
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException($"无法启动 fxcmcli（{exePath}）：{ex.Message}", ex);
            }

            logger.LogInformation("已启动会话进程 pid={Pid}: {Exe} {Args}", proc.Id, exePath, string.Join(' ', args));
            return new CliProcess(proc, ExtractProfileId(args), ExtractLabel(args), logger);
        }

        private static int ExtractProfileId(string[] args)
        {
            for (var i = 0; i < args.Length - 1; i++)
                if (args[i] == "login" && int.TryParse(args[i + 1], out var id)) return id;
            return -1;
        }

        private static string ExtractLabel(string[] args) => args.Length >= 2 ? string.Join(' ', args) : "(shell)";

        public void Touch() => Volatile.Write(ref _lastActivityTicks, DateTime.UtcNow.Ticks);

        public byte[][] SnapshotHistory()
        {
            lock (_histLock) return _history.ToArray();
        }

        public async Task AttachAsync(WebSocket ws, CancellationToken httpCt)
        {
            Touch();

            foreach (var chunk in SnapshotHistory())
            {
                if (ws.State != WebSocketState.Open || httpCt.IsCancellationRequested) return;
                await ws.SendAsync(chunk, WebSocketMessageType.Text, true, httpCt);
            }

            var channel = Channel.CreateBounded<byte[]>(new BoundedChannelOptions(512)
            {
                FullMode = BoundedChannelFullMode.DropOldest,
                SingleReader = true,
                SingleWriter = true,
            });
            lock (_subLock) _subs.Add(channel);

            using var cts = CancellationTokenSource.CreateLinkedTokenSource(httpCt);
            var ct = cts.Token;

            var sendTask = Task.Run(async () =>
            {
                try
                {
                    await foreach (var chunk in channel.Reader.ReadAllAsync(ct))
                    {
                        if (ws.State != WebSocketState.Open) break;
                        await ws.SendAsync(chunk, WebSocketMessageType.Text, true, ct);
                    }
                    await ws.CloseAsync(
                        HasExited ? (WebSocketCloseStatus)WsCloseProcessExited : WebSocketCloseStatus.NormalClosure,
                        HasExited ? "process exited" : "detached", CancellationToken.None);
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "发送循环异常 session={Session}", Id);
                }
            }, CancellationToken.None);

            var recvTask = Task.Run(async () =>
            {
                var buf = new byte[8192];
                while (!ct.IsCancellationRequested && ws.State == WebSocketState.Open)
                {
                    var msg = await ws.ReceiveAsync(buf, ct);
                    if (msg.MessageType == WebSocketMessageType.Close)
                    {
                        try { await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, null, CancellationToken.None); } catch { }
                        break;
                    }
                    if (msg.Count > 0)
                    {
                        Touch();
                        await WriteStdinAsync(Encoding.UTF8.GetString(buf, 0, msg.Count));
                    }
                }
            }, CancellationToken.None);

            try
            {
                await Task.WhenAny(sendTask, recvTask);
            }
            finally
            {
                lock (_subLock) _subs.Remove(channel);
                cts.Cancel();
                try
                {
                    if (ws.State == WebSocketState.Open || ws.State == WebSocketState.CloseReceived)
                        await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, null, CancellationToken.None);
                }
                catch { }
            }
        }

        public async ValueTask WriteStdinAsync(string text)
        {
            if (HasExited) return;
            Touch();
            await _stdinLock.WaitAsync();
            try
            {
                await _proc.StandardInput.WriteAsync(text);
                await _proc.StandardInput.FlushAsync();
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "写入子进程 stdin 失败（可能已退出）。");
            }
            finally
            {
                _stdinLock.Release();
            }
        }

        internal void StartPumping()
        {
            Interlocked.Exchange(ref _pumpsPending, 2);
            _ = PumpStreamAsync(_proc.StandardOutput.BaseStream);
            _ = PumpStreamAsync(_proc.StandardError.BaseStream);
        }

        private async Task PumpStreamAsync(Stream stream)
        {
            var buf = new byte[8192];
            try
            {
                while (true)
                {
                    var n = await stream.ReadAsync(buf.AsMemory());
                    if (n <= 0) break;
                    Touch();
                    Publish(buf.AsSpan(0, n).ToArray());
                }
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "输出流读取结束。");
            }
            OnPumpFinished();
        }

        private void Publish(byte[] chunk)
        {
            lock (_histLock)
            {
                _history.Add(chunk);
                _historyBytes += chunk.Length;
                while (_historyBytes > MaxHistoryBytes && _history.Count > 1)
                {
                    _historyBytes -= _history[0].Length;
                    _history.RemoveAt(0);
                }
            }
            lock (_subLock)
            {
                foreach (var sub in _subs) sub.Writer.TryWrite(chunk);
            }
        }

        private void OnPumpFinished()
        {
            _logger.LogDebug("OnPumpFinished session={Session} pending={Pending} exited={Exited}", Id, _pumpsPending, HasExited);
            if (Interlocked.Decrement(ref _pumpsPending) > 0) return;
            if (HasExited) return;
            HasExited = true;
            try { ExitCode = _proc.HasExited ? _proc.ExitCode : null; } catch { }
            var notice = Encoding.UTF8.GetBytes($"\r\n[fxcmcli 进程已退出，exit={ExitCode?.ToString() ?? "?"}]\r\n");
            lock (_histLock)
            {
                _history.Add(notice);
                _historyBytes += notice.Length;
            }
            lock (_subLock)
            {
                foreach (var sub in _subs) sub.Writer.TryWrite(notice);
                foreach (var sub in _subs) sub.Writer.TryComplete();
            }
            _logger.LogInformation("会话 {Session} 进程退出 exit={Exit}", Id, ExitCode);
        }

        public async ValueTask DisposeAsync()
        {
            try
            {
                if (!_proc.HasExited) _proc.Kill(entireProcessTree: true);
            }
            catch { }
            try { await _reapTask; } catch { }
            _proc.Dispose();
            _stdinLock.Dispose();
        }
    }
}
