namespace FxcmCli.Web
{
    public sealed class WebOptions
    {
        public string CliBin { get; init; } = "";
        public string CliWorkDir { get; init; } = "";
        public string SettingsPath { get; init; } = "";
        public string DataDir { get; init; } = "";
        public string? LdLibraryPath { get; init; }
        public int IdleTimeoutMinutes { get; init; } = 30;

        public static WebOptions FromEnvironment()
        {
            var cliBin = Environment.GetEnvironmentVariable("FXCMCLI_BIN");
            if (string.IsNullOrWhiteSpace(cliBin))
            {
                var exe = OperatingSystem.IsWindows() ? "fxcmcli.exe" : "fxcmcli";
                cliBin = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "cli", exe));
            }

            var cliDir = Environment.GetEnvironmentVariable("FXCMCLI_DIR") ?? Path.GetDirectoryName(Path.GetFullPath(cliBin))!;
            var settings = Environment.GetEnvironmentVariable("FXCMCLI_SETTINGS") ?? Path.Combine(cliDir, "appsettings.json");
            var dataDir = Environment.GetEnvironmentVariable("FXCMWEB_DATA_DIR") ?? Path.Combine(AppContext.BaseDirectory, "data");

            int idle = 30;
            if (int.TryParse(Environment.GetEnvironmentVariable("FXCMWEB_IDLE_MINUTES"), out var parsed) && parsed > 0)
                idle = parsed;

            return new WebOptions
            {
                CliBin = Path.GetFullPath(cliBin),
                CliWorkDir = Path.GetFullPath(cliDir),
                SettingsPath = settings,
                DataDir = dataDir,
                LdLibraryPath = Environment.GetEnvironmentVariable("LD_LIBRARY_PATH") is { Length: > 0 } v ? v : null,
                IdleTimeoutMinutes = idle,
            };
        }
    }
}
