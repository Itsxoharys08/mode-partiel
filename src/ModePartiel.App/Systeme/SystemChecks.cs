using ModePartiel.Core;

namespace ModePartiel.App.Systeme;

/// <summary>
/// Liste de contrôle. Chaque vérification est isolée : si l'une plante, les autres continuent
/// et elle s'affiche « à vérifier toi-même ». Vert uniquement si l'appli l'a réellement vérifié.
/// </summary>
internal static class SystemChecks
{
    public static async Task<List<CheckItem>> RunAllAsync(AppLists lists, bool dndConfirmed)
    {
        var internet = NetworkService.InternetWorks();
        var bluetooth = Safe("bluetooth", "Bluetooth", async () => Bluetooth(await BluetoothService.ReadAsync()));
        var others = Task.Run(() => new[]
        {
            SafeSync("charger", "Chargeur branché", Charger),
            SafeSync("battery", "Batterie", Battery),
            SafeSync("update", "Redémarrage Windows Update", Update),
            SafeSync("disk", "Espace disque", Disk),
            SafeSync("outlook", "Outlook ouvert", () => Running("outlook", "Outlook ouvert", AppLauncher.OutlookProcesses, AppLauncher.FindOutlook() is not null)),
            SafeSync("onlyoffice", "ONLYOFFICE ouvert", () => Running("onlyoffice", "ONLYOFFICE ouvert", AppLauncher.OnlyofficeProcesses, AppLauncher.FindOnlyoffice() is not null)),
            SafeSync("apps", "Applications encore ouvertes", () => OpenApps(lists)),
        });
        var sound = SafeSync("sound", "Son coupé", Sound); // sur le fil de l'interface (COM)
        var wifi = Wifi(NetworkService.WifiConnected(), await internet);
        var rest = await others;

        return
        [
            wifi, rest[0], rest[1], sound, Dnd(dndConfirmed), await bluetooth,
            rest[4], rest[5], rest[2], rest[3], rest[6],
        ];
    }

    static CheckItem Item(string key, string title, CheckStatus s, string detail, params CheckAction[] actions) =>
        new() { Key = key, Title = title, Status = s, Detail = detail, Actions = actions };

    static CheckItem SafeSync(string key, string title, Func<CheckItem> f)
    {
        try { return f(); }
        catch (Exception ex) { return Item(key, title, CheckStatus.Manual, $"L'appli n'a pas pu le vérifier ({ex.Message})."); }
    }

    static async Task<CheckItem> Safe(string key, string title, Func<Task<CheckItem>> f)
    {
        try { return await f(); }
        catch (Exception ex) { return Item(key, title, CheckStatus.Manual, $"L'appli n'a pas pu le vérifier ({ex.Message}).", new CheckAction("open-bluetooth", "Ouvrir le réglage")); }
    }

    static CheckItem Wifi(bool wifi, bool internet) => (wifi, internet) switch
    {
        (true, true) => Item("wifi", "Wi-Fi et internet", CheckStatus.Ok, "Wi-Fi connecté et internet fonctionne."),
        (false, true) => Item("wifi", "Wi-Fi et internet", CheckStatus.Warning, "Internet fonctionne, mais pas par le Wi-Fi (câble ?)."),
        (true, false) => Item("wifi", "Wi-Fi et internet", CheckStatus.Problem, "Wi-Fi connecté, mais pas d'accès à internet. Vérifie la connexion."),
        _ => Item("wifi", "Wi-Fi et internet", CheckStatus.Problem, "Pas de Wi-Fi ni d'internet. Connecte-toi au Wi-Fi."),
    };

    static CheckItem Charger()
    {
        var p = PowerService.Read();
        if (!p.HasBattery) return Item("charger", "Chargeur branché", CheckStatus.Ok, "PC sans batterie : branché sur secteur.");
        return p.OnCharger switch
        {
            true => Item("charger", "Chargeur branché", CheckStatus.Ok, "Le chargeur est branché."),
            false => Item("charger", "Chargeur branché", CheckStatus.Problem, "Branche ton chargeur."),
            _ => Item("charger", "Chargeur branché", CheckStatus.Manual, "Windows ne sait pas : regarde le voyant du chargeur."),
        };
    }

    static CheckItem Battery()
    {
        var p = PowerService.Read();
        if (!p.HasBattery) return Item("battery", "Batterie", CheckStatus.Ok, "Pas de batterie sur ce PC.");
        if (p.Percent is not int pct) return Item("battery", "Batterie", CheckStatus.Manual, "Niveau inconnu.");
        bool charging = p.OnCharger == true;
        var status = pct >= 50 || (charging && pct >= 20) ? CheckStatus.Ok : pct >= 20 || charging ? CheckStatus.Warning : CheckStatus.Problem;
        return Item("battery", "Batterie", status, $"{pct} %{(charging ? ", en charge" : ", sur batterie")}.");
    }

    static CheckItem Sound() => AudioService.IsMuted()
        ? Item("sound", "Son coupé", CheckStatus.Ok, "Le haut-parleur est coupé.")
        : Item("sound", "Son coupé", CheckStatus.Problem, "Le son n'est pas coupé.", new CheckAction("mute", "Couper le son"));

    static CheckItem Dnd(bool confirmed) => confirmed
        ? Item("dnd", "Ne pas déranger", CheckStatus.Confirmed, "Tu as confirmé l'avoir activé (Windows ne permet pas à l'appli de le vérifier).",
               new CheckAction("open-dnd", "Ouvrir le réglage"))
        : Item("dnd", "Ne pas déranger", CheckStatus.Manual, "Active « Ne pas déranger » dans Paramètres, puis clique sur « C'est fait ».",
               new CheckAction("open-dnd", "Ouvrir le réglage"), new CheckAction("dnd-done", "C'est fait"));

    static CheckItem Bluetooth((bool On, bool Present) bt) => bt switch
    {
        { Present: false } => Item("bluetooth", "Bluetooth", CheckStatus.Ok, "Aucun Bluetooth sur ce PC."),
        { On: true } => Item("bluetooth", "Bluetooth", CheckStatus.Problem, "Le Bluetooth est allumé : coupe-le.", new CheckAction("open-bluetooth", "Ouvrir le réglage")),
        _ => Item("bluetooth", "Bluetooth", CheckStatus.Ok, "Le Bluetooth est coupé.", new CheckAction("open-bluetooth", "Ouvrir le réglage")),
    };

    static CheckItem Running(string key, string title, string[] processes, bool installed)
    {
        if (AppScanner.IsRunning(processes)) return Item(key, title, CheckStatus.Ok, "Ouvert.");
        return installed
            ? Item(key, title, CheckStatus.Problem, "Pas ouvert.", new CheckAction("open-" + key, "Ouvrir"))
            : Item(key, title, CheckStatus.Problem, "Introuvable sur ce PC : ouvre-le toi-même depuis le menu Démarrer.");
    }

    static CheckItem Update() => WindowsUpdateService.RebootPending()
        ? Item("update", "Redémarrage Windows Update", CheckStatus.Problem, "Un redémarrage est en attente : redémarre le PC AVANT le partiel.")
        : Item("update", "Redémarrage Windows Update", CheckStatus.Ok, "Aucun redémarrage en attente détecté.");

    static CheckItem Disk()
    {
        double gb = DiskService.FreeGigabytes();
        var s = gb >= 2 ? CheckStatus.Ok : gb >= 0.5 ? CheckStatus.Warning : CheckStatus.Problem;
        return Item("disk", "Espace disque", s, $"{gb:0.#} Go libres.");
    }

    static CheckItem OpenApps(AppLists lists)
    {
        var windows = AppScanner.VisibleWindows();
        var names = ClosePlanner.PlanWindows(windows, lists, Environment.ProcessId).Select(t => t.FriendlyName)
            .Concat(ClosePlanner.ForbiddenRunning(AppScanner.Processes(), windows, lists, Environment.ProcessId, AppScanner.CurrentSessionId))
            .Distinct().ToList();
        return names.Count == 0
            ? Item("apps", "Applications encore ouvertes", CheckStatus.Ok, "Aucune autre application ouverte.")
            : Item("apps", "Applications encore ouvertes", CheckStatus.Warning, "Encore ouvert : " + string.Join(", ", names) + ".");
    }
}
