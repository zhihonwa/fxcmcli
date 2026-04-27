#r "D:/ai/fxcmcli/fxcore2.dll"
using System;
using System.Reflection;
using System.Linq;

var asm = Assembly.LoadFrom("D:/ai/fxcmcli/fxcore2.dll");

// O2GOfferRow
var offerRow = asm.GetType("fxcore2.O2GOfferRow");
Console.WriteLine("=== O2GOfferRow properties ===");
foreach (var p in offerRow.GetProperties().OrderBy(p => p.Name))
{
    Console.WriteLine($"  {p.Name} : {p.PropertyType.FullName}");
}

Console.WriteLine();

// O2GOfferTableRow
var offerTableRow = asm.GetType("fxcore2.O2GOfferTableRow");
Console.WriteLine("=== O2GOfferTableRow properties ===");
foreach (var p in offerTableRow.GetProperties().OrderBy(p => p.Name))
{
    Console.WriteLine($"  {p.Name} : {p.PropertyType.FullName}");
}

Console.WriteLine();

// Find SubscriptionStatuses enum (it's a nested type in the global namespace)
Console.WriteLine("=== Searching for SubscriptionStatuses ===");
foreach (var t in asm.GetTypes())
{
    if (t.Name.Contains("SubscriptionStatus"))
    {
        Console.WriteLine($"  Type: {t.FullName}, IsEnum: {t.IsEnum}");
        if (t.IsEnum)
        {
            foreach (var f in t.GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                Console.WriteLine($"    {f.Name} = {Convert.ChangeType(f.GetRawConstantValue(), Enum.GetUnderlyingType(t))}");
            }
        }
    }
}

// O2GMarketStatus
Console.WriteLine();
Console.WriteLine("=== O2GMarketStatus enum ===");
var marketStatus = asm.GetType("fxcore2.O2GMarketStatus");
if (marketStatus != null && marketStatus.IsEnum)
{
    foreach (var f in marketStatus.GetFields(BindingFlags.Public | BindingFlags.Static))
    {
        Console.WriteLine($"  {f.Name} = {Convert.ChangeType(f.GetRawConstantValue(), Enum.GetUnderlyingType(marketStatus))}");
    }
}

// O2GPermissionStatus
Console.WriteLine();
Console.WriteLine("=== O2GPermissionStatus enum ===");
var permStatus = asm.GetType("fxcore2.O2GPermissionStatus");
if (permStatus != null && permStatus.IsEnum)
{
    foreach (var f in permStatus.GetFields(BindingFlags.Public | BindingFlags.Static))
    {
        Console.WriteLine($"  {f.Name} = {Convert.ChangeType(f.GetRawConstantValue(), Enum.GetUnderlyingType(permStatus))}");
    }
}
