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
        public string AccountType { get; set; } = "Demo";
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

#if WINDOWS
        private static readonly byte[] DpapiEntropy = Encoding.UTF8.GetBytes("fxcmcli-dpapi-entropy-2026");
#else
        private static readonly string KeyPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".fxcmcli", "key");
        private static readonly byte[] AesKey = GetOrCreateAesKey();

        private static byte[] GetOrCreateAesKey()
        {
            try
            {
                if (File.Exists(KeyPath))
                {
                    return Convert.FromBase64String(File.ReadAllText(KeyPath).Trim());
                }
                var dir = Path.GetDirectoryName(KeyPath)!;
                Directory.CreateDirectory(dir);
                var key = RandomNumberGenerator.GetBytes(32);
                File.WriteAllText(KeyPath, Convert.ToBase64String(key));
                return key;
            }
            catch
            {
                return RandomNumberGenerator.GetBytes(32);
            }
        }
#endif

        public static AppSettings LoadSettings()
        {
            if (!File.Exists(SettingsPath)) return new AppSettings();
            try
            {
                var json = File.ReadAllText(SettingsPath);
                var doc = JsonDocument.Parse(json);
                if (doc.RootElement.TryGetProperty("profiles", out _))
                {
                    return JsonSerializer.Deserialize<AppSettings>(json) ?? new AppSettings();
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
            var options = new JsonSerializerOptions { WriteIndented = true };

            string json;
            if (File.Exists(SettingsPath))
            {
                try
                {
                    var existingJson = File.ReadAllText(SettingsPath);
                    using var doc = JsonDocument.Parse(existingJson);
                    var root = doc.RootElement;

                    var dict = new Dictionary<string, object?>();
                    foreach (var prop in root.EnumerateObject())
                    {
                        if (prop.NameEquals("profiles"))
                        {
                            dict["profiles"] = settings.Profiles;
                        }
                        else
                        {
                            dict[prop.Name] = JsonSerializer.Deserialize<object?>(prop.Value.GetRawText());
                        }
                    }
                    if (!dict.ContainsKey("profiles"))
                    {
                        dict["profiles"] = settings.Profiles;
                    }
                    json = JsonSerializer.Serialize(dict, options);
                }
                catch
                {
                    json = JsonSerializer.Serialize(settings, options);
                }
            }
            else
            {
                json = JsonSerializer.Serialize(settings, options);
            }

            File.WriteAllText(SettingsPath, json);
        }

        public static string EncryptPassword(string password)
        {
            var bytes = Encoding.UTF8.GetBytes(password);
#if WINDOWS
            var encrypted = ProtectedData.Protect(bytes, DpapiEntropy, DataProtectionScope.CurrentUser);
            return Convert.ToBase64String(encrypted);
#else
            var iv = RandomNumberGenerator.GetBytes(12);
            var tag = new byte[16];
            var cipher = new byte[bytes.Length];
            using var aes = new AesGcm(AesKey, 16);
            aes.Encrypt(iv, bytes, cipher, tag);
            var result = new byte[iv.Length + cipher.Length + tag.Length];
            Buffer.BlockCopy(iv, 0, result, 0, iv.Length);
            Buffer.BlockCopy(cipher, 0, result, iv.Length, cipher.Length);
            Buffer.BlockCopy(tag, 0, result, iv.Length + cipher.Length, tag.Length);
            return Convert.ToBase64String(result);
#endif
        }

        public static string? DecryptPassword(string encPassword)
        {
            try
            {
                var data = Convert.FromBase64String(encPassword);
#if WINDOWS
                var decrypted = ProtectedData.Unprotect(data, DpapiEntropy, DataProtectionScope.CurrentUser);
                return Encoding.UTF8.GetString(decrypted);
#else
                var iv = data[..12];
                var tag = data[^16..];
                var cipher = data[12..^16];
                var plain = new byte[cipher.Length];
                using var aes = new AesGcm(AesKey, 16);
                aes.Decrypt(iv, cipher, tag, plain);
                return Encoding.UTF8.GetString(plain);
#endif
            }
            catch
            {
                return null;
            }
        }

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

            Console.Write("Account Type (Demo/Real) [Demo]: ");
            var accountType = Console.ReadLine()?.Trim() ?? "";
            if (string.IsNullOrEmpty(accountType)) accountType = "demo";
            if (accountType != "demo" && accountType != "real")
            {
                Console.WriteLine("Error: Account type must be demo or real.");
                return;
            }

            Console.Write("Platform (MT4/TS2) [TS2]: ");
            var platform = Console.ReadLine()?.Trim() ?? "";
            if (string.IsNullOrEmpty(platform)) platform = "TS2";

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
