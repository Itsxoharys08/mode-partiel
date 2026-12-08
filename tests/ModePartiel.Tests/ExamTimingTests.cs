using ModePartiel.Core;

namespace ModePartiel.Tests;

public class ExamTimingTests
{
    [Theory]
    [InlineData(120, false, 120)]
    [InlineData(120, true, 160)] // 2 h -> 2 h 40
    [InlineData(90, true, 120)]  // 1 h 30 -> 2 h
    [InlineData(60, true, 80)]   // 1 h -> 1 h 20
    [InlineData(45, true, 60)]
    [InlineData(180, true, 240)]
    [InlineData(240, true, 320)]
    [InlineData(110, true, 147)] // 146,67 arrondi à la minute supérieure
    [InlineData(10, true, 14)]
    [InlineData(1, true, 2)]
    public void TotalMinutes_AjouteUnTiersArrondiAuDessus(int baseMinutes, bool tiers, int attendu) =>
        Assert.Equal(attendu, ExamTiming.TotalMinutes(baseMinutes, tiers));

    [Fact]
    public void TotalMinutes_RefuseUneDureeNulle() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => ExamTiming.TotalMinutes(0, true));

    [Theory]
    [InlineData(2, 0, 120)]
    [InlineData(0, 45, 45)]
    [InlineData(9, 59, 599)]
    public void BaseMinutes_Valide(int h, int m, int attendu) => Assert.Equal(attendu, ExamTiming.BaseMinutes(h, m));

    [Theory]
    [InlineData(0, 0)]
    [InlineData(-1, 30)]
    [InlineData(10, 0)]
    [InlineData(1, 60)]
    [InlineData(1, -5)]
    public void BaseMinutes_Invalide(int h, int m) => Assert.Null(ExamTiming.BaseMinutes(h, m));

    [Theory]
    [InlineData(160, "2 h 40")]
    [InlineData(60, "1 h")]
    [InlineData(65, "1 h 05")]
    [InlineData(45, "45 min")]
    public void FormatDuration(int minutes, string attendu) => Assert.Equal(attendu, ExamTiming.FormatDuration(minutes));

    [Fact]
    public void EndTime_DeuxHeuresAvecTiersTemps()
    {
        var debut = new DateTimeOffset(2026, 12, 15, 14, 0, 0, TimeSpan.FromHours(1));
        var fin = ExamTiming.EndTime(debut, ExamTiming.TotalMinutes(120, true));
        Assert.Equal(new DateTimeOffset(2026, 12, 15, 16, 40, 0, TimeSpan.FromHours(1)), fin);
        Assert.Equal("16 h 40", ExamTiming.FormatClock(fin));
    }
}
