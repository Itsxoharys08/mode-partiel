namespace ModePartiel.Core;

public enum TimeLevel { Calm, Under30, Under10, Under5, Over }

/// <summary>
/// Chrono calculé uniquement à partir de l'heure de fin : il reste juste même si le PC rame,
/// se met en veille ou si l'application redémarre.
/// </summary>
public static class Countdown
{
    public static TimeSpan Remaining(DateTimeOffset end, DateTimeOffset now) =>
        end > now ? end - now : TimeSpan.Zero;

    /// <summary>Avancement entre 0 et 1.</summary>
    public static double Progress(DateTimeOffset start, DateTimeOffset end, DateTimeOffset now)
    {
        double total = (end - start).TotalSeconds;
        if (total <= 0) return 1;
        return Math.Clamp((now - start).TotalSeconds / total, 0, 1);
    }

    /// <summary>« 2:39:59 ». Arrondi à la seconde supérieure : 0:00:00 seulement quand c'est fini.</summary>
    public static string Format(TimeSpan remaining)
    {
        long s = (long)Math.Ceiling(Math.Max(0, remaining.TotalSeconds) - 1e-9);
        return $"{s / 3600}:{s / 60 % 60:00}:{s % 60:00}";
    }

    public static TimeLevel Level(TimeSpan remaining) => remaining.TotalSeconds switch
    {
        <= 0 => TimeLevel.Over,
        <= 5 * 60 => TimeLevel.Under5,
        <= 10 * 60 => TimeLevel.Under10,
        <= 30 * 60 => TimeLevel.Under30,
        _ => TimeLevel.Calm,
    };
}

/// <summary>Déclenche une seule fois chaque alerte (30, 10 puis 5 minutes).</summary>
public sealed class AlertTracker
{
    public static readonly int[] ThresholdsMinutes = [30, 10, 5];
    readonly HashSet<int> _fired = [];

    /// <summary>
    /// Renvoie le seuil à annoncer maintenant, sinon null. Si plusieurs seuils ont été franchis
    /// d'un coup (reprise après une veille), seul le plus proche de la fin est annoncé.
    /// </summary>
    public int? Check(TimeSpan remaining)
    {
        var crossed = ThresholdsMinutes.Where(t => remaining <= TimeSpan.FromMinutes(t)).ToList();
        if (crossed.Count == 0) return null;
        int closest = crossed.Min();
        bool isNew = !_fired.Contains(closest);
        _fired.UnionWith(crossed);
        if (remaining <= TimeSpan.Zero) return null;
        return isNew ? closest : null;
    }
}
