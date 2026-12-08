using System.Text.Json;
using System.Text.Json.Serialization;

namespace ModePartiel.Core;

public enum SessionPhase { Prepared, Running, Finished }

/// <summary>
/// État enregistré sur le disque à chaque étape : après un plantage ou un redémarrage,
/// le chrono reprend et le PC peut être remis comme avant (Studia).
/// </summary>
public sealed class SessionState
{
    public ExamMode Mode { get; set; } = ExamMode.Partiel;
    public string Subject { get; set; } = "";
    public int BaseMinutes { get; set; }
    public bool TiersTemps { get; set; }
    public int TotalMinutes { get; set; }
    public bool Simulation { get; set; }
    public SessionPhase Phase { get; set; }
    public DateTimeOffset? Start { get; set; }
    public DateTimeOffset? End { get; set; }

    /// <summary>État du son avant Studia (null = son jamais modifié).</summary>
    public bool? OriginalMuted { get; set; }
    public bool SleepBlocked { get; set; }
    public bool AutoStartAdded { get; set; }

    /// <summary>Bluetooth allumé avant Studia (null = jamais modifié).</summary>
    public bool? OriginalBluetoothOn { get; set; }

    /// <summary>Mode « Ne pas déranger » de Windows avant Studia (null = jamais modifié).</summary>
    public int? OriginalDndProfile { get; set; }

    [JsonIgnore]
    public bool HasChangesToRestore => OriginalMuted.HasValue || SleepBlocked || AutoStartAdded
                                       || OriginalBluetoothOn.HasValue || OriginalDndProfile.HasValue;
}

/// <summary>Lecture/écriture JSON sûre : écriture atomique, fichier abîmé mis de côté.</summary>
public sealed class JsonStore<T>(string path) where T : class
{
    static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public string Path { get; } = path;

    public T? Load()
    {
        try
        {
            if (!File.Exists(Path)) return null;
            return JsonSerializer.Deserialize<T>(File.ReadAllText(Path), Options);
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            try { File.Move(Path, Path + ".abime", overwrite: true); } catch { /* tant pis */ }
            return null;
        }
    }

    public void Save(T value)
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
        var tmp = Path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(value, Options));
        File.Move(tmp, Path, overwrite: true);
    }

    public void Delete()
    {
        if (File.Exists(Path)) File.Delete(Path);
    }
}
