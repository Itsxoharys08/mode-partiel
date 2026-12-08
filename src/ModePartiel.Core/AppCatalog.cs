namespace ModePartiel.Core;

/// <summary>Listes réglables par l'utilisateur (enregistrées sur le PC).</summary>
public sealed class AppLists
{
    /// <summary>Applications fermées, y compris quand elles tournent en arrière-plan.</summary>
    public List<string> ToClose { get; set; } = [];

    /// <summary>Applications jamais fermées.</summary>
    public List<string> Keep { get; set; } = [];

    public static AppLists CreateDefault() => new()
    {
        ToClose = [.. AppCatalog.DefaultToClose],
        Keep = [.. AppCatalog.DefaultKeep],
    };

    /// <summary>Nettoie une liste chargée depuis le disque (doublons, noms protégés, « .exe »).</summary>
    public void Sanitize()
    {
        ToClose = Clean(ToClose);
        Keep = Clean(Keep);
        ToClose.RemoveAll(n => AppCatalog.Contains(Keep, n));
    }

    static List<string> Clean(IEnumerable<string>? names) =>
        (names ?? [])
            .Select(AppCatalog.Normalize)
            .Where(n => n.Length > 0 && !AppCatalog.IsProtected(n))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
}

public static class AppCatalog
{
    public static readonly IReadOnlyList<string> DefaultKeep =
    [
        "olk", "OUTLOOK",                              // Outlook nouveau et classique
        "DesktopEditors", "editors", "editors_helper", // ONLYOFFICE
    ];

    public static readonly IReadOnlyList<string> DefaultToClose =
    [
        // Navigateurs
        "chrome", "msedge", "firefox", "brave", "opera", "vivaldi", "zen", "arc",
        // Messageries
        "ms-teams", "Teams", "Discord", "WhatsApp", "WhatsApp.Root", "Telegram", "Signal", "slack",
        "Zoom", "Skype", "Messenger", "Snapchat", "Instagram",
        // Assistants IA
        "ChatGPT", "Claude", "Copilot", "M365Copilot", "Perplexity",
        // Lien avec Windows
        "PhoneExperienceHost", "CrossDeviceService",
        // Jeux
        "steam", "steamwebhelper", "EpicGamesLauncher", "Battle.net", "RiotClientServices",
        "EADesktop", "GalaxyClient", "XboxPcApp", "GameBar",
        // Musique
        "Spotify", "Deezer", "AppleMusic", "iTunes",
        // Synchronisations
        "OneDrive", "Dropbox", "GoogleDriveFS", "iCloudDrive", "iCloudServices", "Notion",
    ];

    /// <summary>Navigateurs : en arrière-plan sans fenêtre, ils ne déclenchent pas d'alerte.</summary>
    public static readonly IReadOnlySet<string> Browsers = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "chrome", "msedge", "firefox", "brave", "opera", "vivaldi", "zen", "arc",
    };

    /// <summary>Jamais touchés, même si on les ajoute à la liste : Windows, pilotes, antivirus, réseau.</summary>
    public static readonly IReadOnlySet<string> Protected = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        // Windows
        "System", "Idle", "Registry", "smss", "csrss", "wininit", "winlogon", "services", "lsass", "LsaIso",
        "svchost", "dwm", "explorer", "sihost", "fontdrvhost", "ctfmon", "RuntimeBroker", "taskhostw",
        "conhost", "dllhost", "WmiPrvSE", "spoolsv", "audiodg", "WUDFHost", "SearchIndexer", "SearchHost",
        "SearchProtocolHost", "SearchFilterHost", "StartMenuExperienceHost", "ShellExperienceHost",
        "ShellHost", "TextInputHost", "LockApp", "ApplicationFrameHost", "SystemSettings",
        "SystemSettingsBroker", "backgroundTaskHost", "UserOOBEBroker", "Memory Compression",
        "smartscreen", "SgrmBroker", "MoUsoCoreWorker", "TiWorker", "TrustedInstaller", "wuauclt",
        "msedgewebview2", "Widgets", "WidgetService", "taskmgr", "dasHost", "WmiApSrv",
        "SecurityHealthService", "SecurityHealthSystray", "SecHealthUI",
        // Antivirus
        "MsMpEng", "MpDefenderCoreService", "NisSrv", "MsSense", "AvastSvc", "AvastUI", "avgui", "AVGSvc",
        "mcshield", "McUICnt", "ModuleCoreService", "bdagent", "vsserv", "bdservicehost", "ekrn", "egui",
        "avp", "avpui", "MBAMService", "mbamtray", "NortonUI", "NortonSvc", "ns",
        // Pilotes, réseau et matériel
        "WlanExt", "wlanext", "RtkAudUService64", "igfxEM", "igfxCUIService", "NVDisplay.Container",
        "nvcontainer", "AMDRSServ", "RadeonSoftware", "atiesrxx", "atieclxx", "SynTPEnh", "ETDCtrl",
        "IntelAudioService", "jhi_service", "LMS",
        // L'application elle-même
        "ModePartiel",
    };

    static readonly Dictionary<string, string> Friendly = new(StringComparer.OrdinalIgnoreCase)
    {
        ["chrome"] = "Google Chrome", ["msedge"] = "Microsoft Edge", ["firefox"] = "Firefox",
        ["brave"] = "Brave", ["opera"] = "Opera", ["vivaldi"] = "Vivaldi", ["zen"] = "Zen", ["arc"] = "Arc",
        ["ms-teams"] = "Microsoft Teams", ["Teams"] = "Microsoft Teams", ["WhatsApp.Root"] = "WhatsApp",
        ["slack"] = "Slack", ["Zoom"] = "Zoom", ["Spotify"] = "Spotify", ["M365Copilot"] = "Microsoft 365 Copilot",
        ["PhoneExperienceHost"] = "Lien avec Windows", ["CrossDeviceService"] = "Lien avec Windows",
        ["steam"] = "Steam", ["steamwebhelper"] = "Steam", ["EpicGamesLauncher"] = "Epic Games",
        ["RiotClientServices"] = "Riot Games", ["EADesktop"] = "EA app", ["GalaxyClient"] = "GOG Galaxy",
        ["XboxPcApp"] = "Xbox", ["GameBar"] = "Xbox Game Bar", ["AppleMusic"] = "Apple Music",
        ["GoogleDriveFS"] = "Google Drive", ["iCloudDrive"] = "iCloud", ["iCloudServices"] = "iCloud",
        ["olk"] = "Outlook (nouveau)", ["OUTLOOK"] = "Outlook (classique)",
        ["DesktopEditors"] = "ONLYOFFICE", ["editors"] = "ONLYOFFICE", ["editors_helper"] = "ONLYOFFICE",
        ["WINWORD"] = "Word", ["EXCEL"] = "Excel", ["POWERPNT"] = "PowerPoint", ["notepad"] = "Bloc-notes",
        ["Acrobat"] = "Adobe Acrobat", ["AcroRd32"] = "Adobe Reader", ["Photos"] = "Photos",
    };

    /// <summary>Retire les espaces et le « .exe » final.</summary>
    public static string Normalize(string? name)
    {
        var n = (name ?? "").Trim().Trim('"');
        if (n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) n = n[..^4];
        return n.Trim();
    }

    public static bool IsProtected(string name) => Protected.Contains(Normalize(name));

    public static bool Contains(IEnumerable<string> list, string name)
    {
        var n = Normalize(name);
        return list.Any(x => string.Equals(Normalize(x), n, StringComparison.OrdinalIgnoreCase));
    }

    public static string FriendlyName(string processName) =>
        Friendly.TryGetValue(processName, out var f) ? f : processName;

    /// <summary>Message d'erreur en français si le nom ne peut pas être ajouté, sinon null.</summary>
    public static string? ValidateNewEntry(string? name)
    {
        var n = Normalize(name);
        if (n.Length == 0) return "Écris le nom du programme (par exemple : Discord).";
        if (n.IndexOfAny(['\\', '/', ':', '*', '?', '<', '>', '|']) >= 0)
            return "Écris seulement le nom du programme, sans chemin (par exemple : Discord).";
        if (IsProtected(n)) return $"« {n} » fait partie de Windows, des pilotes ou de l'antivirus : il ne sera jamais touché.";
        return null;
    }
}
