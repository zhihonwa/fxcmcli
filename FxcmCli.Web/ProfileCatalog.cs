using System.Text.Json;

namespace FxcmCli.Web
{
    public sealed record ProfileView(int Id, string Name, string AccNumMasked, string Type, string Platform, int WatchListCount);

    public sealed class ProfileCatalog
    {
        private readonly WebOptions _options;
        private readonly ILogger<ProfileCatalog> _logger;

        public ProfileCatalog(WebOptions options, ILogger<ProfileCatalog> logger)
        {
            _options = options;
            _logger = logger;
        }

        public List<ProfileView> List()
        {
            var result = new List<ProfileView>();
            try
            {
                if (!File.Exists(_options.SettingsPath)) return result;
                using var doc = JsonDocument.Parse(File.ReadAllText(_options.SettingsPath));
                if (!doc.RootElement.TryGetProperty("profiles", out var profiles) || profiles.ValueKind != JsonValueKind.Array)
                    return result;

                foreach (var p in profiles.EnumerateArray())
                {
                    int id = p.TryGetProperty("profileId", out var pid) && pid.TryGetInt32(out var i) ? i : -1;
                    string name = p.TryGetProperty("profileName", out var pn) ? pn.GetString() ?? "" : "";
                    string acc = p.TryGetProperty("accNum", out var pa) ? pa.GetString() ?? "" : "";
                    string type = p.TryGetProperty("accountType", out var pt) ? pt.GetString() ?? "" : "";
                    string platform = p.TryGetProperty("platform", out var pp) ? pp.GetString() ?? "" : "";
                    int watch = 0;
                    if (p.TryGetProperty("watchList", out var pw) && pw.ValueKind == JsonValueKind.Array)
                        watch = pw.GetArrayLength();
                    result.Add(new ProfileView(id, name, Mask(acc), type, platform, watch));
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "读取 appsettings.json 失败: {Path}", _options.SettingsPath);
            }
            return result.OrderBy(x => x.Id).ToList();
        }

        private static string Mask(string acc)
        {
            if (string.IsNullOrEmpty(acc)) return "";
            if (acc.Length <= 4) return "****";
            return acc.Length <= 8 ? acc[..2] + "****" + acc[^2..] : acc[..3] + "****" + acc[^4..];
        }
    }
}
