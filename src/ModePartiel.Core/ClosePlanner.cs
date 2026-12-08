namespace ModePartiel.Core;

/// <summary>Une fenêtre visible d'application.</summary>
public sealed record OpenWindow(long Handle, int ProcessId, string ProcessName, string Title);

/// <summary>Un processus en cours (SessionId 0 = services Windows).</summary>
public sealed record RunningProcess(int ProcessId, string ProcessName, int SessionId);

public enum CloseKind { Window, Background }

public sealed record CloseTarget(CloseKind Kind, string ProcessName, string Label, IReadOnlyList<int> ProcessIds, long WindowHandle = 0)
{
    public string FriendlyName => AppCatalog.FriendlyName(ProcessName);
}

/// <summary>
/// Décide quoi fermer. Règles :
/// 1. Les fenêtres d'applications sont fermées poliment (comme un clic sur la croix), jamais de force.
/// 2. Seules les applis de la liste « à fermer » qui n'ont PLUS AUCUNE fenêtre sont arrêtées en arrière-plan :
///    une appli qui affiche encore une fenêtre (par exemple « Enregistrer ? ») n'est jamais forcée.
/// 3. Windows, pilotes, antivirus, Wi-Fi, les applis « à garder » et Mode Partiel ne sont jamais touchés.
/// </summary>
public static class ClosePlanner
{
    public const string UwpHost = "ApplicationFrameHost";
    static readonly string[] KeptHostedTitles = ["Paramètres", "Settings"];

    public static bool ShouldCloseWindow(OpenWindow w, AppLists lists, int ownProcessId)
    {
        if (w.ProcessId == ownProcessId || string.IsNullOrWhiteSpace(w.Title)) return false;
        // Les applis du Microsoft Store sont affichées par ApplicationFrameHost : on ferme leur fenêtre,
        // sauf la fenêtre Paramètres (que Mode Partiel ouvre lui-même).
        if (string.Equals(w.ProcessName, UwpHost, StringComparison.OrdinalIgnoreCase))
            return !KeptHostedTitles.Any(t => w.Title.Contains(t, StringComparison.OrdinalIgnoreCase));
        if (AppCatalog.IsProtected(w.ProcessName)) return false;
        return !AppCatalog.Contains(lists.Keep, w.ProcessName);
    }

    /// <summary>Fenêtres à fermer : d'abord les applis ordinaires, puis navigateurs, messageries, etc.</summary>
    public static IReadOnlyList<CloseTarget> PlanWindows(IEnumerable<OpenWindow> windows, AppLists lists, int ownProcessId) =>
        windows.Where(w => ShouldCloseWindow(w, lists, ownProcessId))
               .OrderBy(w => AppCatalog.Contains(lists.ToClose, w.ProcessName) ? 1 : 0)
               .Select(w => new CloseTarget(CloseKind.Window, w.ProcessName, $"{AppCatalog.FriendlyName(w.ProcessName)} – {w.Title}", [w.ProcessId], w.Handle))
               .ToList();

    static bool IsListedTarget(RunningProcess p, AppLists lists, int ownProcessId, int sessionId) =>
        p.ProcessId != ownProcessId
        && p.SessionId == sessionId
        && !AppCatalog.IsProtected(p.ProcessName)
        && AppCatalog.Contains(lists.ToClose, p.ProcessName)
        && !AppCatalog.Contains(lists.Keep, p.ProcessName);

    /// <summary>Processus en arrière-plan à arrêter : seulement ceux de la liste, et seulement s'ils n'ont plus de fenêtre.</summary>
    public static IReadOnlyList<CloseTarget> PlanBackground(IEnumerable<RunningProcess> processes, IEnumerable<OpenWindow> visibleWindows,
        AppLists lists, int ownProcessId, int sessionId)
    {
        var withWindow = new HashSet<string>(visibleWindows.Select(w => w.ProcessName), StringComparer.OrdinalIgnoreCase);
        return processes.Where(p => IsListedTarget(p, lists, ownProcessId, sessionId) && !withWindow.Contains(p.ProcessName))
            .GroupBy(p => p.ProcessName, StringComparer.OrdinalIgnoreCase)
            .Select(g => new CloseTarget(CloseKind.Background, g.Key, $"{AppCatalog.FriendlyName(g.Key)} (en arrière-plan)",
                                         g.Select(p => p.ProcessId).ToList()))
            .ToList();
    }

    /// <summary>Liste lisible montrée AVANT de fermer quoi que ce soit.</summary>
    public static IReadOnlyList<string> Preview(IEnumerable<OpenWindow> windows, IEnumerable<RunningProcess> processes,
        AppLists lists, int ownProcessId, int sessionId)
    {
        var windowTargets = PlanWindows(windows, lists, ownProcessId);
        var lines = windowTargets
            .GroupBy(t => t.FriendlyName)
            .Select(g => g.Count() == 1 ? $"{g.Key} – {Shorten(TitleOf(g.First()))}" : $"{g.Key} ({g.Count()} fenêtres)")
            .ToList();
        var shown = new HashSet<string>(windowTargets.Select(t => t.FriendlyName));
        lines.AddRange(processes.Where(p => IsListedTarget(p, lists, ownProcessId, sessionId))
            .Select(p => AppCatalog.FriendlyName(p.ProcessName))
            .Distinct()
            .Where(name => !shown.Contains(name))
            .Select(name => $"{name} (en arrière-plan)"));
        return lines;
    }

    /// <summary>Applis interdites qui tournent pendant l'épreuve (pour l'alerte « s'est rouverte »).</summary>
    public static IReadOnlyList<string> ForbiddenRunning(IEnumerable<RunningProcess> processes, IEnumerable<OpenWindow> visibleWindows,
        AppLists lists, int ownProcessId, int sessionId)
    {
        var withWindow = new HashSet<string>(visibleWindows.Select(w => w.ProcessName), StringComparer.OrdinalIgnoreCase);
        return processes.Where(p => IsListedTarget(p, lists, ownProcessId, sessionId))
            // Un navigateur sans fenêtre ne dérange pas : on ne signale que s'il est visible.
            .Where(p => withWindow.Contains(p.ProcessName) || !AppCatalog.Browsers.Contains(p.ProcessName))
            .Select(p => AppCatalog.FriendlyName(p.ProcessName))
            .Distinct()
            .OrderBy(n => n)
            .ToList();
    }

    static string TitleOf(CloseTarget t)
    {
        var prefix = t.FriendlyName + " – ";
        return t.Label.StartsWith(prefix) ? t.Label[prefix.Length..] : t.Label;
    }

    static string Shorten(string s) => s.Length <= 60 ? s : s[..57] + "…";
}
