namespace ModePartiel.Core;

/// <summary>Partiel = préparation complète. Éval = version légère (chrono, son, notifications, veille).</summary>
public enum ExamMode { Partiel, Eval }

/// <summary>Ce que tu as autorisé Studia à faire sur ton PC (demandé une seule fois, modifiable dans Réglages).</summary>
public sealed class Permissions
{
    public bool CloseApps { get; set; } = true;
    public bool Bluetooth { get; set; } = true;
    public bool Notifications { get; set; } = true;
    public bool Sound { get; set; } = true;
    public bool Sleep { get; set; } = true;
    public bool OpenApps { get; set; } = true;
}

/// <summary>Réglages enregistrés dans reglages.json.</summary>
public sealed class StudiaSettings
{
    public AppLists Lists { get; set; } = AppLists.CreateDefault();
    public Permissions Permissions { get; set; } = new();
    public bool PermissionsGranted { get; set; }
    public bool Simulation { get; set; }
    public bool SaveReminder { get; set; } = true;
    public ExamMode LastMode { get; set; } = ExamMode.Partiel;
    public bool TiersTemps { get; set; } = true;
    public int PartielMinutes { get; set; } = 120;
    public int EvalMinutes { get; set; } = 60;

    public void Sanitize()
    {
        Lists ??= AppLists.CreateDefault();
        Lists.Sanitize();
        Permissions ??= new Permissions();
        if (ExamTiming.BaseMinutes(PartielMinutes / 60, PartielMinutes % 60) is null) PartielMinutes = 120;
        if (ExamTiming.BaseMinutes(EvalMinutes / 60, EvalMinutes % 60) is null) EvalMinutes = 60;
    }

    public int MinutesFor(ExamMode mode) => mode == ExamMode.Eval ? EvalMinutes : PartielMinutes;
}

public enum LaunchStep { CloseApps, Sound, Sleep, Notifications, Bluetooth, OpenOutlook, OpenOnlyoffice }

/// <summary>Ce que fait le bouton « Lancer », selon le mode et tes autorisations.</summary>
public static class LaunchPlan
{
    static readonly LaunchStep[] EvalSteps = [LaunchStep.Sound, LaunchStep.Sleep, LaunchStep.Notifications];

    public static IReadOnlyList<LaunchStep> For(ExamMode mode, Permissions p)
    {
        var steps = new List<LaunchStep>();
        void Add(LaunchStep s, bool allowed)
        {
            if (allowed && (mode == ExamMode.Partiel || EvalSteps.Contains(s))) steps.Add(s);
        }
        Add(LaunchStep.CloseApps, p.CloseApps);
        Add(LaunchStep.Sound, p.Sound);
        Add(LaunchStep.Sleep, p.Sleep);
        Add(LaunchStep.Notifications, p.Notifications);
        Add(LaunchStep.Bluetooth, p.Bluetooth);
        Add(LaunchStep.OpenOutlook, p.OpenApps);
        Add(LaunchStep.OpenOnlyoffice, p.OpenApps);
        return steps;
    }

    public static string Name(ExamMode mode) => mode == ExamMode.Eval ? "éval" : "partiel";
}

/// <summary>Petit rappel visuel « Enregistre ta copie », toutes les 20 minutes, jamais dans les 5 dernières.</summary>
public sealed class SaveReminder(int everyMinutes = 20)
{
    int _lastIndex = -1;

    public int EveryMinutes { get; } = everyMinutes;

    /// <summary>true une seule fois par tranche de 20 minutes écoulées.</summary>
    public bool Check(DateTimeOffset start, DateTimeOffset end, DateTimeOffset now)
    {
        if (now < start || end - now <= TimeSpan.FromMinutes(5)) return false;
        int index = (int)((now - start).TotalMinutes / EveryMinutes);
        if (index == 0 || index <= _lastIndex) return false;
        _lastIndex = index;
        return true;
    }

    /// <summary>À la reprise après un plantage : ne pas afficher un rappel déjà passé.</summary>
    public void Skip(DateTimeOffset start, DateTimeOffset now) =>
        _lastIndex = now <= start ? 0 : (int)((now - start).TotalMinutes / EveryMinutes);
}
