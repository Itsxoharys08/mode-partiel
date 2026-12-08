using ModePartiel.Core;
using Xunit;

namespace ModePartiel.Tests;

public class LaunchPlanTests
{
    [Fact]
    public void Partiel_fait_tout_quand_tout_est_autorise()
    {
        var steps = LaunchPlan.For(ExamMode.Partiel, new Permissions());
        Assert.Equal(new[]
        {
            LaunchStep.CloseApps, LaunchStep.Sound, LaunchStep.Sleep, LaunchStep.Notifications,
            LaunchStep.Bluetooth, LaunchStep.OpenOutlook, LaunchStep.OpenOnlyoffice,
        }, steps);
    }

    [Fact]
    public void Eval_est_la_version_legere()
    {
        var steps = LaunchPlan.For(ExamMode.Eval, new Permissions());
        Assert.Equal(new[] { LaunchStep.Sound, LaunchStep.Sleep, LaunchStep.Notifications }, steps);
        Assert.DoesNotContain(LaunchStep.CloseApps, steps);
        Assert.DoesNotContain(LaunchStep.OpenOutlook, steps);
    }

    [Fact]
    public void Une_autorisation_refusee_n_est_jamais_faite()
    {
        var p = new Permissions { CloseApps = false, Bluetooth = false, OpenApps = false };
        var steps = LaunchPlan.For(ExamMode.Partiel, p);
        Assert.Equal(new[] { LaunchStep.Sound, LaunchStep.Sleep, LaunchStep.Notifications }, steps);

        var none = new Permissions { CloseApps = false, Bluetooth = false, Notifications = false, Sound = false, Sleep = false, OpenApps = false };
        Assert.Empty(LaunchPlan.For(ExamMode.Partiel, none));
        Assert.Empty(LaunchPlan.For(ExamMode.Eval, none));
    }
}

public class SaveReminderTests
{
    static readonly DateTimeOffset Start = new(2026, 12, 9, 14, 0, 0, TimeSpan.FromHours(1));
    static readonly DateTimeOffset End = Start.AddMinutes(160);

    [Fact]
    public void Rappel_toutes_les_20_minutes_une_seule_fois()
    {
        var r = new SaveReminder();
        Assert.False(r.Check(Start, End, Start.AddMinutes(5)));
        Assert.False(r.Check(Start, End, Start.AddMinutes(19.9)));
        Assert.True(r.Check(Start, End, Start.AddMinutes(20)));
        Assert.False(r.Check(Start, End, Start.AddMinutes(21)));
        Assert.True(r.Check(Start, End, Start.AddMinutes(40.5)));
        Assert.False(r.Check(Start, End, Start.AddMinutes(41)));
    }

    [Fact]
    public void Pas_de_rappel_dans_les_5_dernieres_minutes()
    {
        var r = new SaveReminder();
        var end = Start.AddMinutes(62);
        Assert.True(r.Check(Start, end, Start.AddMinutes(40)));
        Assert.False(r.Check(Start, end, Start.AddMinutes(60))); // 2 min avant la fin : l'alerte des 5 min suffit
    }

    [Fact]
    public void Apres_une_reprise_pas_de_rappel_deja_passe()
    {
        var r = new SaveReminder();
        r.Skip(Start, Start.AddMinutes(45));
        Assert.False(r.Check(Start, End, Start.AddMinutes(46)));
        Assert.True(r.Check(Start, End, Start.AddMinutes(60)));
    }

    [Fact]
    public void Si_le_PC_dormait_un_seul_rappel_au_reveil()
    {
        var r = new SaveReminder();
        Assert.True(r.Check(Start, End, Start.AddMinutes(75)));
        Assert.False(r.Check(Start, End, Start.AddMinutes(76)));
    }
}

public class StudiaSettingsTests
{
    [Fact]
    public void Valeurs_par_defaut()
    {
        var s = new StudiaSettings();
        Assert.False(s.PermissionsGranted);
        Assert.True(s.TiersTemps);
        Assert.Equal(120, s.MinutesFor(ExamMode.Partiel));
        Assert.Equal(60, s.MinutesFor(ExamMode.Eval));
        Assert.Equal(160, ExamTiming.TotalMinutes(s.MinutesFor(ExamMode.Partiel), s.TiersTemps));
    }

    [Fact]
    public void Duree_invalide_remise_par_defaut()
    {
        var s = new StudiaSettings { PartielMinutes = 0, EvalMinutes = 5000, Lists = null!, Permissions = null! };
        s.Sanitize();
        Assert.Equal(120, s.PartielMinutes);
        Assert.Equal(60, s.EvalMinutes);
        Assert.NotNull(s.Lists);
        Assert.NotNull(s.Permissions);
    }

    [Fact]
    public void Reglages_enregistres_et_relus()
    {
        var path = Path.Combine(Path.GetTempPath(), "studia-test-" + Guid.NewGuid() + ".json");
        try
        {
            var store = new JsonStore<StudiaSettings>(path);
            var s = new StudiaSettings { PermissionsGranted = true, LastMode = ExamMode.Eval, EvalMinutes = 45 };
            s.Permissions.Bluetooth = false;
            store.Save(s);
            var back = store.Load()!;
            Assert.True(back.PermissionsGranted);
            Assert.Equal(ExamMode.Eval, back.LastMode);
            Assert.Equal(45, back.EvalMinutes);
            Assert.False(back.Permissions.Bluetooth);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Session_a_restaurer_si_bluetooth_ou_ne_pas_deranger_modifies()
    {
        Assert.False(new SessionState().HasChangesToRestore);
        Assert.True(new SessionState { OriginalBluetoothOn = true }.HasChangesToRestore);
        Assert.True(new SessionState { OriginalDndProfile = 0 }.HasChangesToRestore);
    }
}
