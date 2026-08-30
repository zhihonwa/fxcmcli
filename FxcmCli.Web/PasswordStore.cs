using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace FxcmCli.Web
{
    public sealed class PasswordStore
    {
        private const string PromptPrefix = "初始密码: ";
        private readonly ILogger _logger;
        private readonly string _filePath;
        private readonly string _plainHintPath;
        private byte[] _salt = Array.Empty<byte>();
        private byte[] _hash = Array.Empty<byte>();

        public PasswordStore(WebOptions options, ILogger<PasswordStore> logger)
        {
            _logger = logger;
            Directory.CreateDirectory(options.DataDir);
            _filePath = Path.Combine(options.DataDir, "webauth.json");
            _plainHintPath = Path.Combine(options.DataDir, "initial-password.txt");
            Bootstrap();
        }

        public bool Verify(string password)
        {
            if (_salt.Length == 0 || password.Length == 0) return false;
            var candidate = Hash(_salt, password);
            return CryptographicOperations.FixedTimeEquals(candidate, _hash);
        }

        public void SetPassword(string current, string next)
        {
            if (!Verify(current)) throw new UnauthorizedAccessException("当前密码不正确。");
            if (next.Length < 6) throw new ArgumentException("新密码至少 6 位。");
            Save(next);
            try { if (File.Exists(_plainHintPath)) File.Delete(_plainHintPath); } catch { }
            _logger.LogInformation("访问密码已更新。");
        }

        private void Bootstrap()
        {
            var envPass = Environment.GetEnvironmentVariable("FXCMWEB_PASSWORD");

            if (File.Exists(_filePath))
            {
                Load();
                if (envPass is { Length: > 0 } && !Verify(envPass))
                {
                    Save(envPass);
                    _logger.LogWarning("已按 FXCMWEB_PASSWORD 环境变量重置访问密码。");
                    TryDeleteHint();
                }
                return;
            }

            if (envPass is { Length: > 0 })
            {
                Save(envPass);
                _logger.LogInformation("访问密码来自 FXCMWEB_PASSWORD 环境变量。");
                return;
            }

            var generated = GeneratePassword(16);
            Save(generated);
            try
            {
                File.WriteAllText(_plainHintPath, generated + Environment.NewLine);
                if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(_plainHintPath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }
            catch { }
            _logger.LogWarning("{Prefix}{Password}（也已写入 data/initial-password.txt，登录后请尽快修改并删除该文件）", PromptPrefix, generated);
        }

        private static string GeneratePassword(int length)
        {
            const string alphabet = "abcdefghjkmnpqrstuvwxyzACDEFGHJKLMNPQRSTUVWXYZ23456789";
            return string.Create(length, alphabet, static (span, pool) =>
            {
                for (var i = 0; i < span.Length; i++)
                    span[i] = pool[RandomNumberGenerator.GetInt32(pool.Length)];
            });
        }

        private static byte[] Hash(byte[] salt, string password) =>
            SHA256.HashData(salt.Concat(Encoding.UTF8.GetBytes(password)).ToArray());

        private void Save(string password)
        {
            _salt = RandomNumberGenerator.GetBytes(16);
            _hash = Hash(_salt, password);
            var json = JsonSerializer.Serialize(new AuthFile
            {
                Salt = Convert.ToBase64String(_salt),
                Hash = Convert.ToBase64String(_hash),
                CreatedAt = DateTimeOffset.UtcNow,
            });
            File.WriteAllText(_filePath, json);
            TryRestrict();
        }

        private void Load()
        {
            var doc = JsonSerializer.Deserialize<AuthFile>(File.ReadAllText(_filePath));
            if (doc is null) throw new InvalidOperationException("webauth.json 损坏，请删除后重启服务以重新生成。");
            _salt = Convert.FromBase64String(doc.Salt);
            _hash = Convert.FromBase64String(doc.Hash);
        }

        private void TryDeleteHint()
        {
            try { if (File.Exists(_plainHintPath)) File.Delete(_plainHintPath); } catch { }
        }

        private void TryRestrict()
        {
            try
            {
                if (!OperatingSystem.IsWindows())
                    File.SetUnixFileMode(_filePath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }
            catch { }
        }

        private sealed class AuthFile
        {
            public string Salt { get; set; } = "";
            public string Hash { get; set; } = "";
            public DateTimeOffset CreatedAt { get; set; }
        }
    }
}
