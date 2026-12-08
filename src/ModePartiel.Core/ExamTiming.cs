namespace ModePartiel.Core;

/// <summary>Calcul de la durée du partiel (avec ou sans tiers-temps) et de l'heure de fin.</summary>
public static class ExamTiming
{
    public const int MaxHours = 9;

    /// <summary>Durée de base en minutes, ou null si les valeurs sont impossibles.</summary>
    public static int? BaseMinutes(int hours, int minutes)
    {
        if (hours < 0 || hours > MaxHours || minutes < 0 || minutes > 59) return null;
        int total = hours * 60 + minutes;
        return total > 0 ? total : null;
    }

    /// <summary>Durée totale : on ajoute un tiers, arrondi à la minute supérieure (2 h → 2 h 40).</summary>
    public static int TotalMinutes(int baseMinutes, bool tiersTemps)
    {
        if (baseMinutes <= 0) throw new ArgumentOutOfRangeException(nameof(baseMinutes), "La durée doit être positive.");
        return tiersTemps ? baseMinutes + (baseMinutes + 2) / 3 : baseMinutes;
    }

    public static DateTimeOffset EndTime(DateTimeOffset start, int totalMinutes) => start.AddMinutes(totalMinutes);

    /// <summary>« 2 h 40 », « 1 h », « 1 h 05 », « 45 min ».</summary>
    public static string FormatDuration(int minutes)
    {
        int h = minutes / 60, m = minutes % 60;
        if (h == 0) return $"{m} min";
        return m == 0 ? $"{h} h" : $"{h} h {m:00}";
    }

    /// <summary>« 16 h 40 ».</summary>
    public static string FormatClock(DateTimeOffset time) => $"{time.Hour} h {time.Minute:00}";
}
