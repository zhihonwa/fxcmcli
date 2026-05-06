#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace FxcmCli
{
    public class FxcmConfig
    {
        public string Login { get; set; } = "";
        public string Password { get; set; } = "";
        public string ConnectionUrl { get; set; } = "http://www.fxcorporate.com/Hosts.jsp";
        public string ConnectionType { get; set; } = "demo";
        public string ProfileName { get; set; } = "";
        public List<string> WatchList { get; set; } = new();

        public static FxcmConfig Load(string[] args)
        {
            var config = new FxcmConfig();

            // 1. 从 appsettings.json 加载默认配置
            var configPath = Path.Combine(AppContext.BaseDirectory, "appsettings.json");
            if (File.Exists(configPath))
            {
                try
                {
                    var json = File.ReadAllText(configPath);
                    var fileConfig = JsonSerializer.Deserialize(json, AppJsonContext.Default.FxcmConfig);
                    if (fileConfig != null)
                    {
                        config = fileConfig;
                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"warning: failed to read appsettings.json: {ex.Message}");
                }
            }

            // 2. 命令行参数覆盖配置文件
            for (int i = 0; i < args.Length; i++)
            {
                switch (args[i])
                {
                    case "--login":
                    case "-l":
                        if (i + 1 < args.Length) config.Login = args[++i];
                        break;
                    case "--password":
                    case "-p":
                        if (i + 1 < args.Length) config.Password = args[++i];
                        break;
                    case "--url":
                    case "-u":
                        if (i + 1 < args.Length) config.ConnectionUrl = args[++i];
                        break;
                    case "--type":
                    case "-t":
                        if (i + 1 < args.Length) config.ConnectionType = args[++i];
                        break;
                    case "--help":
                    case "-h":
                        PrintHelp();
                        Environment.Exit(0);
                        break;
                }
            }

            return config;
        }

        private static void PrintHelp()
        {
            Console.WriteLine("FXCM ForexConnect API CLI");
            Console.WriteLine();
            Console.WriteLine("Usage: fxcmcli [options]");
            Console.WriteLine();
            Console.WriteLine("Options:");
            Console.WriteLine("  -l, --login <account>     FXCM account login");
            Console.WriteLine("  -p, --password <pass>     FXCM account password");
            Console.WriteLine("  -u, --url <url>           Connection URL (default: http://www.fxcorporate.com/Hosts.jsp)");
            Console.WriteLine("  -t, --type <type>         Connection type: Demo or Real (default: Demo)");
            Console.WriteLine("  -h, --help                Show this help message");
            Console.WriteLine();
            Console.WriteLine("Configuration can also be set in appsettings.json.");
        }

        public void Validate()
        {
            if (string.IsNullOrEmpty(Login) || Login == "YOUR_ACCOUNT")
            {
                throw new InvalidOperationException("login not configured. Use --login or set login in appsettings.json.");
            }
            if (string.IsNullOrEmpty(Password) || Password == "YOUR_PASSWORD")
            {
                throw new InvalidOperationException("password not configured. Use --password or set Password in appsettings.json.");
            }
            if (ConnectionType != "demo" && ConnectionType != "real")
            {
                throw new InvalidOperationException("connectionType must be 'demo' or 'real'.");
            }
        }
    }
}
