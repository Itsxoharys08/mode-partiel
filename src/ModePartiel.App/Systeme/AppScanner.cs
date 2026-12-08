using System.Diagnostics;
using System.Text;
using ModePartiel.Core;
using static ModePartiel.App.Systeme.NativeMethods;

namespace ModePartiel.App.Systeme;

/// <summary>Liste les fenêtres visibles et les processus (lecture seule).</summary>
internal static class AppScanner
{
    public static int CurrentSessionId { get; } = Process.GetCurrentProcess().SessionId;

    /// <summary>
    /// Fenêtres visibles avec un titre. Avec includeOwned, compte aussi les boîtes de dialogue
    /// (par exemple « Voulez-vous enregistrer ? »).
    /// </summary>
    public static List<OpenWindow> VisibleWindows(bool includeOwned = false)
    {
        var result = new List<OpenWindow>();
        var names = new Dictionary<uint, string>();
        EnumWindows((h, _) =>
        {
            try
            {
                if (!IsWindowVisible(h)) return true;
                if (!includeOwned)
                {
                    if (GetWindow(h, GW_OWNER) != IntPtr.Zero) return true;
                    if ((GetWindowLongPtr(h, GWL_EXSTYLE).ToInt64() & WS_EX_TOOLWINDOW) != 0) return true;
                }
                // Fenêtres « masquées » des applis du Store en pause.
                if (DwmGetWindowAttribute(h, DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0 && cloaked != 0) return true;
                var title = Title(h);
                if (title.Length == 0) return true;
                GetWindowThreadProcessId(h, out uint pid);
                if (!names.TryGetValue(pid, out var name)) names[pid] = name = ProcessName((int)pid);
                if (name.Length > 0) result.Add(new OpenWindow(h.ToInt64(), (int)pid, name, title));
            }
            catch { /* une fenêtre qui disparaît pendant la lecture : on l'ignore */ }
            return true;
        }, IntPtr.Zero);
        return result;
    }

    public static List<RunningProcess> Processes()
    {
        var list = new List<RunningProcess>();
        foreach (var p in Process.GetProcesses())
        {
            try { list.Add(new RunningProcess(p.Id, p.ProcessName, p.SessionId)); }
            catch { /* processus déjà terminé ou inaccessible */ }
            finally { p.Dispose(); }
        }
        return list;
    }

    public static bool IsRunning(params string[] names) =>
        names.Any(n => { var ps = Process.GetProcessesByName(n); foreach (var p in ps) p.Dispose(); return ps.Length > 0; });

    public static bool IsWindowOpen(long handle) => IsWindow(new IntPtr(handle)) && IsWindowVisible(new IntPtr(handle));

    static string Title(IntPtr h)
    {
        int len = GetWindowTextLengthW(h);
        if (len <= 0) return "";
        var sb = new StringBuilder(len + 1);
        GetWindowTextW(h, sb, sb.Capacity);
        return sb.ToString().Trim();
    }

    static string ProcessName(int pid)
    {
        try { using var p = Process.GetProcessById(pid); return p.ProcessName; }
        catch { return ""; }
    }
}

/// <summary>Ferme les applis selon le plan de <see cref="ClosePlanner"/>.</summary>
internal static class AppCloser
{
    public sealed record Report(List<string> Closed, List<string> StillOpen, List<string> Errors);

    /// <summary>À lancer hors du fil de l'interface (ça attend quelques secondes).</summary>
    public static Report Close(AppLists lists)
    {
        var report = new Report([], [], []);
        int me = Environment.ProcessId;

        // 1. Fermeture polie de chaque fenêtre (comme un clic sur la croix).
        var targets = ClosePlanner.PlanWindows(AppScanner.VisibleWindows(), lists, me);
        foreach (var t in targets)
        {
            try { PostMessageW(new IntPtr(t.WindowHandle), WM_CLOSE, IntPtr.Zero, IntPtr.Zero); }
            catch (Exception ex) { report.Errors.Add($"{t.FriendlyName} : {ex.Message}"); }
        }
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (DateTime.UtcNow < deadline && targets.Any(t => AppScanner.IsWindowOpen(t.WindowHandle)))
            Thread.Sleep(300);

        foreach (var t in targets)
        {
            if (AppScanner.IsWindowOpen(t.WindowHandle)) report.StillOpen.Add(t.Label);
            else report.Closed.Add(t.Label);
        }

        // 2. Arrière-plan : seulement les applis de la liste qui n'ont plus aucune fenêtre ni dialogue.
        Thread.Sleep(800);
        var background = ClosePlanner.PlanBackground(AppScanner.Processes(), AppScanner.VisibleWindows(includeOwned: true),
                                                     lists, me, AppScanner.CurrentSessionId);
        foreach (var t in background)
        {
            bool stopped = false;
            foreach (var pid in t.ProcessIds)
            {
                try
                {
                    using var p = Process.GetProcessById(pid);
                    if (!string.Equals(p.ProcessName, t.ProcessName, StringComparison.OrdinalIgnoreCase)) continue;
                    p.Kill();
                    stopped = true;
                }
                catch (ArgumentException) { /* déjà fermé */ }
                catch (Exception ex) { report.Errors.Add($"{t.FriendlyName} n'a pas pu être arrêté ({ex.Message})."); break; }
            }
            if (stopped) report.Closed.Add(t.Label);
        }
        return report;
    }
}
