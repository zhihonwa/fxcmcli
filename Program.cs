using System;
using FxcmCli;

Console.CancelKeyPress += (sender, e) =>
{
    e.Cancel = true;
    Console.WriteLine("\nuse 'exit' or 'quit' to close the session gracefully.");
};

if (args.Length == 0)
{
    PrintHelp();
    return;
}

var command = args[0].ToLower();

switch (command)
{
    case "add":
        if (args.Length >= 3 && args[1].ToLower() == "profile")
        {
            ProfileManager.AddProfile(args[2]);
        }
        else
        {
            Console.WriteLine("usage: fxcmcli add profile <profilename>");
        }
        break;

    case "ls":
        ProfileManager.ListProfiles();
        break;

    case "remove":
        if (args.Length >= 2 && args[1].ToLower() == "profile")
        {
            ProfileManager.RemoveProfile();
        }
        else
        {
            Console.WriteLine("usage: fxcmcli remove profile");
        }
        break;

    case "login":
        if (args.Length >= 2 && int.TryParse(args[1], out int profileId))
        {
            var config = ProfileManager.LoginByProfile(profileId);
            if (config != null)
            {
                RunSession(config, profileId);
            }
        }
        else
        {
            Console.WriteLine("usage: fxcmcli login <profileId>");
        }
        break;

    case "help":
    case "h":
        PrintHelp();
        break;

    case "v":
        Console.WriteLine("version 1.1.3 by zhihonwa");
        break;

    default:
        Console.WriteLine($"unknown command: {command}");
        Console.WriteLine("type 'fxcmcli help' for available commands.");
        break;
}

void RunSession(FxcmConfig config, int profileId = -1)
{
    try
    {
        config.Validate();
    }
    catch (InvalidOperationException ex)
    {
        Console.WriteLine($"error: {ex.Message}");
        return;
    }

    Console.WriteLine("FXCM ForexConnect API CLI (C# v 1.1.3)");

    using var sessionManager = new SessionManager();

    if (!sessionManager.Login(config))
    {
        return;
    }

    var commandHandler = new CommandHandler(sessionManager, config.WatchList, profileId);
    commandHandler.Run();

    sessionManager.Logout();
}

void PrintHelp()
{
    Console.WriteLine("FXCM ForexConnect API CLI  v 1.1.3");
    Console.WriteLine();
    Console.WriteLine("Usage:");
    Console.WriteLine("  fxcmcli add profile <name>      -create a new account profile");
    Console.WriteLine("  fxcmcli ls                      -list all saved profiles");
    Console.WriteLine("  fxcmcli remove profile          -delete a profile");
    Console.WriteLine("  fxcmcli login <profileId>       -login using a saved profile");
    Console.WriteLine("  fxcmcli help, h                 -show this help message");
    Console.WriteLine();

    Console.WriteLine("=== Quick Start ===");
    Console.WriteLine();
    Console.WriteLine("  #given you already have a demo or live FXCM account");
    Console.WriteLine();
    Console.WriteLine("  Step 1  fxcmcli add profile test    #add profile. e.g. profileId=7"); 
    Console.WriteLine("  Step 2  fxcmcli login 7             #connect to account )");
    Console.WriteLine("  Step 3  fxcmcli>help                #get usage help");
    Console.WriteLine("  Step 4  fxcmcli>buy EUR/USD 1000    #place a trade");
    Console.WriteLine();
}
