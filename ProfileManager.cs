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
        public int profileId { get; set; }
        public string profileName { get; set; }
        public string accNum { get; set; }
        public string encPassword { get; set; }
        public string accountType { get; set; }
        public string platform { get; set; }
        public string connectionUrl { get; set; }
        public List<string> watchList { get; set; } = new();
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
            var json = JsonSerializer.Serialize(settings, options);
            File.WriteAllText(SettingsPath, json);
        }

        public static string EncryptPassword(string password)
        {
            var bytes = Encoding.UTF8.GetBytes(password);
            var encrypted = ProtectedData.Protect(bytes, Entropy, DataProtectionScope.CurrentUser);
            return Convert.ToBase64String(encrypted);
        }

        public static string DecryptPassword(string encPassword)
        {
            try
            {
                var bytes = Convert.FromBase64String(encPassword);
                var decrypted = ProtectedData.Unprotect(bytes, Entropy, DataProtectionScope.CurrentUser);
                return Encoding.UTF8.GetString(decrypted);
            }
            catch
            {
                return encPassword;
            }
        }

        public static int NextProfileId(AppSettings settings)
        {
            var used = new HashSet<int>();
            foreach (var p in settings.Profiles) used.Add(p.profileId);
            for (int i = 0; i <= 10; i++)
            {
                if (!used.Contains(i)) return i;
            }
            return -1;
        }

        public static ProfileConfig FindProfile(AppSettings settings, int profileId)
        {
            return settings.Profiles.Find(p => p.profileId == profileId);
        }

        public static void AddProfile(string profileName)
        {
            var settings = LoadSettings();

            if (settings.Profiles.Exists(p => p.profileName == profileName))
            {
                Console.WriteLine($"Error: Profile '{profileName}' already exists.");
                return;
            }

            var id = NextProfileId(settings);
            if (id < 0)
            {
                Console.WriteLine("Error: No available profileId (0-10 all used).");
                return;
            }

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
            if (string.IsNullOrEmpty(accountType)) accountType = "Demo";
            if (accountType != "Demo" && accountType != "Real")
            {
                Console.WriteLine("Error: Account type must be Demo or Real.");
                return;
            }

            Console.Write("Platform (MT4/TS2) [TS2]: ");
            var platform = Console.ReadLine()?.Trim() ?? "";
            if (string.IsNullOrEmpty(platform)) platform = "TS2";

            var profile = new ProfileConfig
            {
                profileId = id,
                profileName = profileName,
                accNum = accNum,
                encPassword = EncryptPassword(password),
                accountType = accountType,
                platform = platform,
                connectionUrl = "http://www.fxcorporate.com/Hosts.jsp",
                watchList = new List<string> { "USD/JPY", "USD/CHF", "EUR/USD", "GBP/USD" }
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
                Console.WriteLine("No profiles configured.");
                return;
            }

            Console.WriteLine($"\n{"ID",-4} {"Name",-16} {"AccNum",-14} {"Type",-6} {"Platform",-8}");
            Console.WriteLine(new string('-', 48));
            foreach (var p in settings.Profiles)
            {
                Console.WriteLine($"{p.profileId,-4} {p.profileName,-16} {p.accNum,-14} {p.accountType,-6} {p.platform,-8}");
            }
        }

        public static void RemoveProfile()
        {
            var settings = LoadSettings();
            if (settings.Profiles.Count == 0)
            {
                Console.WriteLine("No profiles to remove.");
                return;
            }

            ListProfiles();
            Console.Write("\nEnter profileId to remove: ");
            var input = Console.ReadLine()?.Trim() ?? "";
            if (!int.TryParse(input, out int id))
            {
                Console.WriteLine("Error: Invalid profileId.");
                return;
            }

            var profile = FindProfile(settings, id);
            if (profile == null)
            {
                Console.WriteLine($"Error: Profile with id={id} not found.");
                return;
            }

            Console.Write($"Remove profile '{profile.profileName}' (id={id})? [y/N]: ");
            var confirm = Console.ReadLine()?.Trim().ToLower() ?? "";
            if (confirm != "y" && confirm != "yes")
            {
                Console.WriteLine("Cancelled.");
                return;
            }

            settings.Profiles.Remove(profile);
            SaveSettings(settings);
            Console.WriteLine($"Profile '{profile.profileName}' removed.");
        }

        public static FxcmConfig LoginByProfile(int profileId)
        {
            var settings = LoadSettings();
            var profile = FindProfile(settings, profileId);
            if (profile == null)
            {
                Console.WriteLine($"Error: Profile with id={profileId} not found.");
                return null;
            }

            var password = DecryptPassword(profile.encPassword);
            return new FxcmConfig
            {
                Login = profile.accNum,
                Password = password,
                ConnectionUrl = profile.connectionUrl,
                ConnectionType = profile.accountType,
                ProfileName = profile.profileName,
                WatchList = profile.watchList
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
