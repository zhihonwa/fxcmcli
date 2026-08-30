using System.Text;
using System.Text.Json;

namespace FxcmCli.Web
{
    public static class Notifier
    {
        private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10) };

        public static async Task<Dictionary<string, (bool Ok, string Error)>> SendAllAsync(
            IEnumerable<NotifyChannelConfig> channels, string title, string body)
        {
            var results = new Dictionary<string, (bool, string)>();
            foreach (var ch in channels)
            {
                var name = $"{ch.Type}#{results.Count}";
                try
                {
                    switch (ch.Type.ToLowerInvariant())
                    {
                        case "bark":
                            await PostJson(ch.Url!, new { title, body, group = "fxcmcli" });
                            break;
                        case "telegram":
                            var text = $"{title}\n{body}".Trim();
                            await PostJson($"https://api.telegram.org/bot{ch.BotToken}/sendMessage",
                                new { chat_id = ch.ChatId, text });
                            break;
                        case "webhook":
                            await PostJson(ch.Url!, new { title, body, ts = DateTimeOffset.UtcNow });
                            break;
                        default:
                            results[name] = (false, $"未知通道类型 {ch.Type}");
                            continue;
                    }
                    results[name] = (true, "");
                }
                catch (Exception ex)
                {
                    results[name] = (false, ex.Message);
                }
            }
            return results;
        }

        private static async Task PostJson(string url, object payload)
        {
            var json = JsonSerializer.Serialize(payload);
            using var content = new StringContent(json, Encoding.UTF8, "application/json");
            using var resp = await Http.PostAsync(url, content);
            if (!resp.IsSuccessStatusCode)
            {
                var text = await resp.Content.ReadAsStringAsync();
                throw new Exception($"HTTP {(int)resp.StatusCode}: {Truncate(text)}");
            }
        }

        private static string Truncate(string s) => s.Length <= 200 ? s : s[..200] + "…";
    }
}
