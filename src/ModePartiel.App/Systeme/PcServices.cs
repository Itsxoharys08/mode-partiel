using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Net.NetworkInformation;
using Microsoft.Win32;
using Windows.Devices.Radios;
using static ModePartiel.App.Systeme.NativeMethods;

namespace ModePartiel.App.Systeme;

/// <summary>Veille, batterie et chargeur.</summary>
internal static class PowerService
{
    const uint ES_CONTINUOUS = 0x80000000, ES_SYSTEM_REQUIRED = 0x1, ES_DISPLAY_REQUIRED = 0x2;

    /// <summary>
    /// Empêche la mise en veille de l'écran et du PC tant que Mode Partiel est ouvert.
    /// Windows l'annule tout seul si l'appli se ferme ou plante. À appeler depuis le fil de l'interface.
    /// </summary>
    public static bool BlockSleep() => SetThreadExecutionState(ES_CONTINUOUS | ES_SYSTEM_REQUIRED | ES_DISPLAY_REQUIRED) != 0;

    public static void AllowSleep() => SetThreadExecutionState(ES_CONTINUOUS);

    public sealed record PowerInfo(bool? OnCharger, int? Percent, bool HasBattery);

    public static PowerInfo Read()
    {
        if (!GetSystemPowerStatus(out var s)) return new PowerInfo(null, null, true);
        bool hasBattery = (s.BatteryFlag & 128) == 0 && s.BatteryFlag != 255;
        bool? charger = s.ACLineStatus switch { 0 => false, 1 => true, _ => null };
        int? percent = s.BatteryLifePercent <= 100 ? s.BatteryLifePercent : null;
        return new PowerInfo(charger, percent, hasBattery);
    }
}

/// <summary>Wi-Fi et accès internet. Le seul envoi sur internet de l'appli est le test de connexion de Windows.</summary>
internal static class NetworkService
{
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(6) };

    public static bool WifiConnected() =>
        NetworkInterface.GetAllNetworkInterfaces().Any(n =>
            n.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 && n.OperationalStatus == OperationalStatus.Up);

    public static async Task<bool> InternetWorks()
    {
        try
        {
            var text = await Http.GetStringAsync("http://www.msftconnecttest.com/connecttest.txt");
            return text.Trim() == "Microsoft Connect Test";
        }
        catch { return false; }
    }
}

internal static class BluetoothService
{
    /// <summary>true = allumé, false = éteint ou absent. Lève une exception si Windows ne répond pas.</summary>
    public static async Task<(bool On, bool Present)> ReadAsync()
    {
        var radios = await Radio.GetRadiosAsync();
        var bt = radios.Where(r => r.Kind == RadioKind.Bluetooth).ToList();
        return (bt.Any(r => r.State == RadioState.On), bt.Count > 0);
    }
}

internal static class WindowsUpdateService
{
    public static bool RebootPending()
    {
        using var a = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired");
        using var b = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\RebootPending");
        return a is not null || b is not null;
    }
}

internal static class DiskService
{
    /// <summary>Espace libre (en Go) sur le disque de Windows.</summary>
    public static double FreeGigabytes()
    {
        var root = Path.GetPathRoot(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)) is { Length: > 0 } r ? r : @"C:\";
        return new DriveInfo(root).AvailableFreeSpace / 1024d / 1024 / 1024;
    }
}

/// <summary>Trouve et ouvre Outlook (nouveau ou classique) et ONLYOFFICE.</summary>
internal static class AppLauncher
{
    public static readonly string[] OutlookProcesses = ["olk", "OUTLOOK"];
    public static readonly string[] OnlyofficeProcesses = ["DesktopEditors", "editors"];

    public sealed record Found(string Name, string Path);

    /// <summary>Outlook classique s'il est installé (il ne l'est que si tu l'as installé exprès), sinon le nouveau.</summary>
    public static Found? FindOutlook()
    {
        var classic = AppPath("OUTLOOK.EXE");
        if (classic is not null) return new Found("Outlook (classique)", classic);
        var alias = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WindowsApps", "olk.exe");
        return File.Exists(alias) ? new Found("Outlook (nouveau)", alias) : null;
    }

    public static Found? FindOnlyoffice()
    {
        string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        string pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var candidates = new[]
        {
            AppPath("DesktopEditors.exe"),
            Path.Combine(pf, "ONLYOFFICE", "DesktopEditors", "DesktopEditors.exe"),
            Path.Combine(pf86, "ONLYOFFICE", "DesktopEditors", "DesktopEditors.exe"),
            Path.Combine(local, "Programs", "ONLYOFFICE", "DesktopEditors", "DesktopEditors.exe"),
        };
        var path = candidates.FirstOrDefault(c => c is not null && File.Exists(c));
        return path is null ? null : new Found("ONLYOFFICE", path);
    }

    public static void Start(Found app) => Process.Start(new ProcessStartInfo(app.Path) { UseShellExecute = true })?.Dispose();

    static string? AppPath(string exe)
    {
        foreach (var hive in new[] { Registry.CurrentUser, Registry.LocalMachine })
        {
            try
            {
                using var k = hive.OpenSubKey($@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\{exe}");
                if (k?.GetValue(null) is string p && File.Exists(p.Trim('"'))) return p.Trim('"');
            }
            catch { /* clé illisible : on essaie la suivante */ }
        }
        return null;
    }
}

/// <summary>Relance Mode Partiel à l'ouverture de session pendant l'épreuve (retiré à la fin).</summary>
internal static class AutoStartService
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string ValueName = "ModePartiel";

    public static void Add()
    {
        using var k = Registry.CurrentUser.CreateSubKey(RunKey);
        k.SetValue(ValueName, $"\"{Environment.ProcessPath}\"");
    }

    public static void Remove()
    {
        using var k = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
        k?.DeleteValue(ValueName, throwOnMissingValue: false);
    }
}

internal static class SettingsPages
{
    public const string Notifications = "ms-settings:notifications";
    public const string Bluetooth = "ms-settings:bluetooth";

    public static void Open(string uri) => Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true })?.Dispose();
}
