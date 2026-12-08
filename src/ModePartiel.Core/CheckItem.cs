namespace ModePartiel.Core;

/// <summary>
/// Ok = vérifié par l'appli (vert). Confirmed = tu l'as confirmé toi-même.
/// Manual = l'appli ne peut pas le vérifier : à vérifier toi-même.
/// </summary>
public enum CheckStatus { Ok, Warning, Problem, Manual, Confirmed }

public sealed record CheckAction(string Key, string Label);

public sealed class CheckItem
{
    public required string Key { get; init; }
    public required string Title { get; init; }
    public required CheckStatus Status { get; init; }
    public string Detail { get; init; } = "";
    public IReadOnlyList<CheckAction> Actions { get; init; } = [];

    public string StatusText => Status switch
    {
        CheckStatus.Ok => "OK",
        CheckStatus.Warning => "Attention",
        CheckStatus.Problem => "À régler",
        CheckStatus.Confirmed => "Confirmé par toi",
        _ => "À vérifier toi-même",
    };
}
