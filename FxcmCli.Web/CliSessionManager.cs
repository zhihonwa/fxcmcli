using System.Collections.Concurrent;

namespace FxcmCli.Web
{
    public sealed class CliSessionManager
    {
        private readonly ConcurrentDictionary<string, CliProcess> _sessions = new();
        private readonly WebOptions _options;
        private readonly ILogger<CliSessionManager> _logger;

        public CliSessionManager(WebOptions options, ILogger<CliSessionManager> logger)
        {
            _options = options;
            _logger = logger;
        }

        public CliProcess? Get(string id) => _sessions.TryGetValue(id, out var p) ? p : null;

        public IEnumerable<CliProcess> All => _sessions.Values
            .OrderBy(p => p.StartedAtUtc);

        public CliProcess Start(int profileId, string mode, string? setupName)
        {
            var (args, label) = BuildArguments(profileId, mode, setupName);
            var proc = CliProcess.Start(_options.CliBin, args, _options.CliWorkDir, _options.LdLibraryPath, _logger);
            proc.StartPumping();
            _sessions[proc.Id] = proc;
            return proc;
        }

        public async Task<bool> RemoveAsync(string id)
        {
            if (!_sessions.TryRemove(id, out var proc)) return false;
            await proc.DisposeAsync();
            return true;
        }

        private static (string[] Args, string Label) BuildArguments(int profileId, string mode, string? setupName)
        {
            switch (mode)
            {
                case "addprofile":
                    if (string.IsNullOrWhiteSpace(setupName))
                        throw new ArgumentException("创建 Profile 需要提供名称。");
                    return (new[] { "add", "profile", setupName.Trim() }, $"add profile {setupName.Trim()}");
                case "removeprofile":
                    return (new[] { "remove", "profile" }, "remove profile");
                case "shell":
                    return (Array.Empty<string>(), "(shell)");
                case "login":
                default:
                    if (profileId < 0) throw new ArgumentException("无效的 profileId。");
                    return (new[] { "login", profileId.ToString() }, $"login {profileId}");
            }
        }
    }
}
