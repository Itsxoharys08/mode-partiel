using ModePartiel.Core;

namespace ModePartiel.Tests;

public class CountdownTests
{
    static readonly DateTimeOffset Debut = new(2026, 12, 15, 14, 0, 0, TimeSpan.Zero);
    static readonly DateTimeOffset Fin = Debut.AddMinutes(160);

    [Fact]
    public void AuDepart_ToutLeTempsReste()
    {
        Assert.Equal(TimeSpan.FromMinutes(160), Countdown.Remaining(Fin, Debut));
        Assert.Equal("2:40:00", Countdown.Format(Countdown.Remaining(Fin, Debut)));
        Assert.Equal(0, Countdown.Progress(Debut, Fin, Debut));
    }

    [Fact]
    public void ApresLaFin_ZeroEtCent()
    {
        var apres = Fin.AddMinutes(3);
        Assert.Equal(TimeSpan.Zero, Countdown.Remaining(Fin, apres));
        Assert.Equal("0:00:00", Countdown.Format(TimeSpan.Zero));
        Assert.Equal(1, Countdown.Progress(Debut, Fin, apres));
        Assert.Equal(TimeLevel.Over, Countdown.Level(TimeSpan.Zero));
    }

    [Fact]
    public void Milieu_MoitieDeLaBarre() => Assert.Equal(0.5, Countdown.Progress(Debut, Fin, Debut.AddMinutes(80)), 6);

    [Fact]
    public void ResteJusteApresUneMiseEnVeille()
    {
        // Le PC dort 45 minutes : le chrono se recale tout seul car il dépend de l'heure de fin.
        var reveil = Debut.AddMinutes(10).AddMinutes(45);
        Assert.Equal(TimeSpan.FromMinutes(105), Countdown.Remaining(Fin, reveil));
    }

    [Theory]
    [InlineData(0.2, "0:00:01")]   // jamais 0:00:00 tant que ce n'est pas fini
    [InlineData(59.0, "0:00:59")]
    [InlineData(3599.4, "1:00:00")]
    [InlineData(5400, "1:30:00")]
    public void Format_ArrondiALaSecondeSuperieure(double secondes, string attendu) =>
        Assert.Equal(attendu, Countdown.Format(TimeSpan.FromSeconds(secondes)));

    [Theory]
    [InlineData(31, TimeLevel.Calm)]
    [InlineData(30, TimeLevel.Under30)]
    [InlineData(10, TimeLevel.Under10)]
    [InlineData(5, TimeLevel.Under5)]
    [InlineData(0.5, TimeLevel.Under5)]
    public void Niveaux(double minutes, TimeLevel attendu) => Assert.Equal(attendu, Countdown.Level(TimeSpan.FromMinutes(minutes)));

    [Fact]
    public void Alertes_UneSeuleFoisChacune()
    {
        var t = new AlertTracker();
        Assert.Null(t.Check(TimeSpan.FromMinutes(31)));
        Assert.Equal(30, t.Check(TimeSpan.FromMinutes(30)));
        Assert.Null(t.Check(TimeSpan.FromMinutes(29)));
        Assert.Null(t.Check(TimeSpan.FromMinutes(11)));
        Assert.Equal(10, t.Check(TimeSpan.FromMinutes(10)));
        Assert.Null(t.Check(TimeSpan.FromMinutes(9)));
        Assert.Equal(5, t.Check(TimeSpan.FromMinutes(4.9)));
        Assert.Null(t.Check(TimeSpan.FromMinutes(2)));
        Assert.Null(t.Check(TimeSpan.Zero));
    }

    [Fact]
    public void Alertes_ApresUneVeille_SeulLaPlusProcheEstAnnoncee()
    {
        var t = new AlertTracker();
        Assert.Null(t.Check(TimeSpan.FromMinutes(50)));
        Assert.Equal(10, t.Check(TimeSpan.FromMinutes(8))); // 30 et 10 franchies d'un coup
        Assert.Null(t.Check(TimeSpan.FromMinutes(7)));
        Assert.Equal(5, t.Check(TimeSpan.FromMinutes(5)));
    }

    [Fact]
    public void Alertes_RienSiLeTempsEstDejaEcoule()
    {
        var t = new AlertTracker();
        Assert.Null(t.Check(TimeSpan.Zero));
        Assert.Null(t.Check(TimeSpan.FromMinutes(-1)));
    }
}
