#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace FxcmCli
{
    [JsonSourceGenerationOptions(WriteIndented = true)]
    [JsonSerializable(typeof(AppSettings))]
    [JsonSerializable(typeof(FxcmConfig))]
    internal partial class AppJsonContext : JsonSerializerContext { }

    public class ProfileConfig
    {
        [JsonPropertyName("profileId")]
        public int ProfileId { get; set; }
        [JsonPropertyName("profileName")]
        public string ProfileName { get; set; } = "";
        [JsonPropertyName("accNum")]
        public string AccNum { get; set; } = "";
        [JsonPropertyName("encPassword")]
        public string EncPassword { get; set; } = "";
        [JsonPropertyName("accountType")]
        public string AccountType { get; set; } = "demo";
        [JsonPropertyName("platform")]
        public string Platform { get; set; } = "TS2";
        [JsonPropertyName("connectionUrl")]
        public string ConnectionUrl { get; set; } = "http://www.fxcorporate.com/Hosts.jsp";
        [JsonPropertyName("watchList")]
        public List<string> WatchList { get; set; } = new();
    }

    public class AppSettings
    {
        [JsonPropertyName("profiles")]
        public List<ProfileConfig> Profiles { get; set; } = new();
    }

    public static class ProfileManager
    {
        private static readonly string SettingsPath = Path.Combine(AppContext.BaseDirectory, "appsettings.json");
        private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("fxcmcli-profile-entropy-2026");

        public static AppSettings LoadSettings()
        {
            return LoadSettingsFrom(SettingsPath);
        }

        public static AppSettings LoadSettingsFrom(string settingsPath)
        {
            if (!File.Exists(settingsPath)) return new AppSettings();
            try
            {
                var json = File.ReadAllText(settingsPath);
                var doc = JsonDocument.Parse(json);
                if (doc.RootElement.TryGetProperty("profiles", out _))
                {
                    return JsonSerializer.Deserialize(json, AppJsonContext.Default.AppSettings) ?? new AppSettings();
                }
                return new AppSettings();
            }
            catch
            {
                return new AppSettings();
            }
        }

        public static void SaveSettings(AppSettings settings)
        {
            var json = JsonSerializer.Serialize(settings, AppJsonContext.Default.AppSettings);
            File.WriteAllText(SettingsPath, json);
        }

        public static string EncryptPassword(string password)
        {
            var bytes = Encoding.UTF8.GetBytes(password);
#if LINUX
            var encrypted = AesEncrypt(bytes);
#else
            var encrypted = ProtectedData.Protect(bytes, Entropy, DataProtectionScope.CurrentUser);
#endif
            return Convert.ToBase64String(encrypted);
        }

        public static string? DecryptPassword(string encPassword)
        {
            try
            {
                var bytes = Convert.FromBase64String(encPassword);
#if LINUX
                var decrypted = AesDecrypt(bytes);
#else
                var decrypted = ProtectedData.Unprotect(bytes, Entropy, DataProtectionScope.CurrentUser);
#endif
                return Encoding.UTF8.GetString(decrypted);
            }
            catch
            {
                return null;
            }
        }

#if LINUX
        private static readonly string AesKeyBase = Environment.UserName + Environment.MachineName + "fxcmcli-linux-key-2026";
        private static readonly byte[] AesKey = SHA256.HashData(Encoding.UTF8.GetBytes(AesKeyBase));
        private static readonly byte[] AesIv = new byte[16]; // Zero IV for simplicity (key is unique per user+machine)

        private static byte[] AesEncrypt(byte[] data)
        {
            using var aes = Aes.Create();
            aes.Key = AesKey;
            aes.IV = AesIv;
            aes.Mode = CipherMode.CBC;
            aes.Padding = PaddingMode.PKCS7;
            using var encryptor = aes.CreateEncryptor();
            return encryptor.TransformFinalBlock(data, 0, data.Length);
        }

        private static byte[] AesDecrypt(byte[] data)
        {
            using var aes = Aes.Create();
            aes.Key = AesKey;
            aes.IV = AesIv;
            aes.Mode = CipherMode.CBC;
            aes.Padding = PaddingMode.PKCS7;
            using var decryptor = aes.CreateDecryptor();
            return decryptor.TransformFinalBlock(data, 0, data.Length);
        }
#endif

        public static int NextProfileId(AppSettings settings)
        {
            if (settings.Profiles.Count == 0) return 0;
            var maxId = -1;
            foreach (var p in settings.Profiles)
            {
                if (p.ProfileId > maxId) maxId = p.ProfileId;
            }
            return maxId + 1;
        }

        public static ProfileConfig? FindProfile(AppSettings settings, int profileId)
        {
            return settings.Profiles.Find(p => p.ProfileId == profileId);
        }

        public static void AddProfile(string profileName)
        {
            var settings = LoadSettings();

            if (settings.Profiles.Exists(p => p.ProfileName == profileName))
            {
                Console.WriteLine($"Error: Profile '{profileName}' already exists.");
                return;
            }

            var id = NextProfileId(settings);

            Console.Write("Account Number: ");
            var accNum = Console.ReadLine()?.Trim() ?? "";
            if (string.IsNullOrEmpty(accNum))
            {
                Console.WriteLine("Error: Account number is required.");
                return;
            }

            Console.Write("Password: ");
            var password = ReadPassword();
            if (string.IsNullOrEmpty(password))
            {
                Console.WriteLine("Error: Password is required.");
                return;
            }

            Console.Write("Account Type (demo/real) [real]: ");
            var accountType = Console.ReadLine()?.Trim() ?? "";
            if (string.IsNullOrEmpty(accountType)) accountType = "real";
            if (accountType != "demo" && accountType != "real")
            {
                Console.WriteLine("Error: Account type must be 'demo' or 'real'.");
                return;
            }

            Console.Write("Platform (MT4/TS2) [MT4]: ");
            var platform = Console.ReadLine()?.Trim() ?? "";
            if (string.IsNullOrEmpty(platform)) platform = "MT4";

            Console.Write("WatchList (comma-separated, e.g. EUR/USD,GBP/USD) [default]: ");
            var watchListInput = Console.ReadLine()?.Trim() ?? "";
            List<string> watchList;
            if (!string.IsNullOrEmpty(watchListInput))
            {
                watchList = new List<string>(watchListInput.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
            }
            else
            {
                watchList = new List<string> { "USD/JPY", "USD/CHF", "EUR/USD", "GBP/USD" };
            }

            var profile = new ProfileConfig
            {
                ProfileId = id,
                ProfileName = profileName,
                AccNum = accNum,
                EncPassword = EncryptPassword(password),
                AccountType = accountType,
                Platform = platform,
                ConnectionUrl = "http://www.fxcorporate.com/Hosts.jsp",
                WatchList = watchList
            };

            settings.Profiles.Add(profile);
            SaveSettings(settings);
            Console.WriteLine($"Profile '{profileName}' added with profileId={id}.");
        }

        public static void ListProfiles()
        {
            var settings = LoadSettings();
            if (settings.Profiles.Count == 0)
            {
                Console.WriteLine("no profiles configured.");
                return;
            }

            Console.WriteLine($"\n{"ID",-4} {"Name",-16} {"AccNum",-14} {"Type",-6} {"Platform",-8}");
            Console.WriteLine(new string('-', 48));
            foreach (var p in settings.Profiles)
            {
                Console.WriteLine($"{p.ProfileId,-4} {p.ProfileName,-16} {p.AccNum,-14} {p.AccountType,-6} {p.Platform,-8}");
            }
        }

        public static void RemoveProfile()
        {
            var settings = LoadSettings();
            if (settings.Profiles.Count == 0)
            {
                Console.WriteLine("no profiles to remove.");
                return;
            }

            ListProfiles();
            Console.Write("\nenter profileId to remove: ");
            var input = Console.ReadLine()?.Trim() ?? "";
            if (!int.TryParse(input, out int id))
            {
                Console.WriteLine("error: Invalid profileId.");
                return;
            }

            var profile = FindProfile(settings, id);
            if (profile == null)
            {
                Console.WriteLine($"error: Profile with id={id} not found.");
                return;
            }

            Console.Write($"remove profile '{profile.ProfileName}' (id={id})? [y/N]: ");
            var confirm = Console.ReadLine()?.Trim().ToLower() ?? "";
            if (confirm != "y" && confirm != "yes")
            {
                Console.WriteLine("cancelled.");
                return;
            }

            settings.Profiles.Remove(profile);
            SaveSettings(settings);
            Console.WriteLine($"profile '{profile.ProfileName}' removed.");
        }

        public static FxcmConfig? LoginByProfile(int profileId)
        {
            var settings = LoadSettings();
            var profile = FindProfile(settings, profileId);
            if (profile == null)
            {
                Console.WriteLine($"error: Profile with id={profileId} not found.");
                return null;
            }

            var password = DecryptPassword(profile.EncPassword);
            if (password == null)
            {
                Console.WriteLine($"Error: failed to decrypt password for profile '{profile.ProfileName}'. the profile may have been created on a different user account or machine.");
                return null;
            }
            return new FxcmConfig
            {
                Login = profile.AccNum,
                Password = password,
                ConnectionUrl = profile.ConnectionUrl,
                ConnectionType = profile.AccountType,
                ProfileName = profile.ProfileName,
                WatchList = profile.WatchList
            };
        }

        private static string ReadPassword()
        {
            // Redirected input (e.g. web wrapper over pipes): fall back to plain line read
            if (Console.IsInputRedirected)
            {
                return Console.ReadLine()?.TrimEnd('\r', '\n') ?? "";
            }

            var sb = new StringBuilder();
            while (true)
            {
                var key = Console.ReadKey(true);
                if (key.Key == ConsoleKey.Enter) break;
                if (key.Key == ConsoleKey.Backspace)
                {
                    if (sb.Length > 0) sb.Remove(sb.Length - 1, 1);
                }
                else if (!char.IsControl(key.KeyChar))
                {
                    sb.Append(key.KeyChar);
                }
            }
            Console.WriteLine();
            return sb.ToString();
        }
    }
}
