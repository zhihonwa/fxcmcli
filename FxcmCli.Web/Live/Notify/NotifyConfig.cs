using System.Text.Json;
using System.Text.Json.Serialization;

namespace FxcmCli.Web
{
    public sealed class NotifyChannelConfig
    {
        [JsonPropertyName("type")] public string Type { get; set; } = "";
        [JsonPropertyName("url")] public string? Url { get; set; }
        [JsonPropertyName("botToken")] public string? BotToken { get; set; }
        [JsonPropertyName("chatId")] public string? ChatId { get; set; }
    }

    public sealed class NotifyConfig
    {
        [JsonPropertyName("profiles")] public List<int> Profiles { get; set; } = new();
        [JsonPropertyName("channels")] public List<NotifyChannelConfig> Channels { get; set; } = new();

        public static NotifyConfig Load(string dataDir)
        {
            var path = Path.Combine(dataDir, "notify.json");
            if (!File.Exists(path)) return new NotifyConfig();
            try
            {
                return JsonSerializer.Deserialize<NotifyConfig>(File.ReadAllText(path)) ?? new NotifyConfig();
            }
            catch
            {
                return new NotifyConfig();
            }
        }
    }
}
