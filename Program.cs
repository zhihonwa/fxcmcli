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
        Console.WriteLine("version 1.0.5 by zhihonwa");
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

    Console.WriteLine("FXCM ForexConnect API CLI (C# v 1.0.5)");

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
    Console.WriteLine("FXCM ForexConnect API CLI  v 1.0.5");
    Console.WriteLine();
    Console.WriteLine("=== Quick Start ===");
    Console.WriteLine();
    Console.WriteLine("  Need a demo account first? Register at https://www.fxcm.com/uk/free-demo-account/");
    Console.WriteLine();
    Console.WriteLine("  Step 1  Add profile & get ID:");
    Console.WriteLine("            fxcmcli add profile mydemo");
    Console.WriteLine("            fxcmcli ls                          # note the profileId, e.g. 7");
    Console.WriteLine();
    Console.WriteLine("  Step 2  Login & subscribe instruments:");
    Console.WriteLine("            fxcmcli login 7");
    Console.WriteLine("            sub EUR/USD                         # subscribe for trading (V/D -> T)");
    Console.WriteLine("            sub GBP/USD");
    Console.WriteLine("            q                                   # quit session");
    Console.WriteLine();
    Console.WriteLine("  Step 3  Update WatchList (optional):");
    Console.WriteLine("            of add EUR/USD GBP/USD             # add to watchlist (auto-persisted)");
    Console.WriteLine("            of remove USD/CHF                  # remove from watchlist");
    Console.WriteLine("            of clean                            # clear watchlist");
    Console.WriteLine();
    Console.WriteLine("  Step 4  Trade:");
    Console.WriteLine("            fxcmcli login 7");
    Console.WriteLine("            h                                   # show all commands");
    Console.WriteLine("            buy EUR/USD 1000                    # place a trade");
    Console.WriteLine();
    Console.WriteLine("=== Commands ===");
    Console.WriteLine();
    Console.WriteLine("Usage:");
    Console.WriteLine("  fxcmcli add profile <name>        -create a new account profile");
    Console.WriteLine("  fxcmcli ls                        -list all saved profiles");
    Console.WriteLine("  fxcmcli remove profile            -delete a profile (interactive)");
    Console.WriteLine("  fxcmcli login <profileId>         -login using a saved profile");
    Console.WriteLine("  fxcmcli help, h                   -show this help message");
    Console.WriteLine();
    Console.WriteLine("Interactive Commands (after login):");
    Console.WriteLine();
    Console.WriteLine("  Query:");
    Console.WriteLine("    accounts, acc             -list account information");
    Console.WriteLine("    offers, of                -list offers in watchlist");
    Console.WriteLine("    of all                    -list all offers");
    Console.WriteLine("    of add <instr> [...]      -add instrument(s) to watchlist");
    Console.WriteLine("    of remove <instr> [...]   -remove instrument(s) from watchlist");
    Console.WriteLine("    of clean                  -clear watchlist");
    Console.WriteLine("    orders, ord [instr]       -list pending orders");
    Console.WriteLine("    trades, tr [instr]        -list open trades");
    Console.WriteLine("    closed, cl [instr] [num]  -list closed trades");
    Console.WriteLine("    getinfo, gi <id>          -show details for a trade/order");
    Console.WriteLine("    summary, sum              -list position summary by instrument");
    Console.WriteLine();
    Console.WriteLine("  Subscription:");
    Console.WriteLine("    sub <instr>               -subscribe instrument for trading (V/D -> T)");
    Console.WriteLine("    unsub <instr>             -unsubscribe instrument (T -> V)");
    Console.WriteLine();
    Console.WriteLine("  Trading:");
    Console.WriteLine("    buy [limit|stop] <instr> <amount> [rate] [stop] [limit]");
    Console.WriteLine("    sell [limit|stop] <instr> <amount> [rate] [stop] [limit]");
    Console.WriteLine("    close [<id|instr|all> [amount]]");
    Console.WriteLine("    modify <tradeId> stop=<X> [limit=<X>]");
    Console.WriteLine("    delete <orderId>");
    Console.WriteLine("    edit <orderId> [rate=X] [stop=X] [limit=X] [amount=X]");
    Console.WriteLine("    trail <orderId> <trailStep,0 to disable>");
    Console.WriteLine();
    Console.WriteLine("  Other:");
    Console.WriteLine("    status                    -show session status");
    Console.WriteLine("    exit, quit, q             -exit application");
}
