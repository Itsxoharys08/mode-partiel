using ModePartiel.Core;

namespace ModePartiel.Tests;

public class SessionStoreTests : IDisposable
{
    readonly string _dossier = Path.Combine(Path.GetTempPath(), "mp-tests-" + Guid.NewGuid().ToString("N"));
    public void Dispose() { if (Directory.Exists(_dossier)) Directory.Delete(_dossier, true); }

    [Fact]
    public void RepriseApresPlantage_RetrouveLHeureDeFinEtLesReglages()
    {
        var store = new JsonStore<SessionState>(Path.Combine(_dossier, "session.json"));
        var fin = new DateTimeOffset(2026, 12, 15, 16, 40, 0, TimeSpan.FromHours(1));
        store.Save(new SessionState { Subject = "Droit civil", Phase = SessionPhase.Running, End = fin, OriginalMuted = false, SleepBlocked = true });

        var relu = store.Load();
        Assert.NotNull(relu);
        Assert.Equal(SessionPhase.Running, relu.Phase);
        Assert.Equal(fin, relu.End);
        Assert.False(relu.OriginalMuted);
        Assert.True(relu.HasChangesToRestore);
    }

    [Fact]
    public void FichierAbime_IgnoreSansPlanter()
    {
        var chemin = Path.Combine(_dossier, "session.json");
        Directory.CreateDirectory(_dossier);
        File.WriteAllText(chemin, "{ pas du json");
        Assert.Null(new JsonStore<SessionState>(chemin).Load());
    }

    [Fact]
    public void FichierAbsent_Null() => Assert.Null(new JsonStore<SessionState>(Path.Combine(_dossier, "rien.json")).Load());
}
