using ModePartiel.Core;

namespace ModePartiel.Tests;

public class ClosePlannerTests
{
    const int Moi = 999, Session = 1;
    static readonly AppLists Listes = AppLists.CreateDefault();

    static OpenWindow F(int pid, string nom, string titre = "Fenêtre") => new(pid * 10, pid, nom, titre);
    static RunningProcess P(int pid, string nom, int session = Session) => new(pid, nom, session);

    [Fact]
    public void FermeLesApplisOrdinairesEtPasLesApplisDuPartiel()
    {
        var fenetres = new[]
        {
            F(1, "notepad", "Notes.txt"), F(2, "olk", "Boîte de réception"), F(3, "DesktopEditors", "Copie.docx"),
            F(4, "explorer", "Documents"), F(5, "chrome", "YouTube"), F(Moi, "ModePartiel", "Mode Partiel"),
            F(6, "OUTLOOK", "Courrier"), F(7, "svchost", "x"),
        };
        var plan = ClosePlanner.PlanWindows(fenetres, Listes, Moi).Select(t => t.ProcessName).ToList();
        Assert.Equal(new[] { "notepad", "chrome" }, plan); // applis ordinaires d'abord, navigateurs ensuite
    }

    [Fact]
    public void AppliDuStore_FermeeSaufParametres()
    {
        var fenetres = new[] { F(1, "ApplicationFrameHost", "Calculatrice"), F(2, "ApplicationFrameHost", "Paramètres") };
        var plan = ClosePlanner.PlanWindows(fenetres, Listes, Moi);
        Assert.Single(plan);
        Assert.Contains("Calculatrice", plan[0].Label);
    }

    [Fact]
    public void FenetreSansTitre_Ignoree() =>
        Assert.Empty(ClosePlanner.PlanWindows([F(1, "notepad", " ")], Listes, Moi));

    [Fact]
    public void ArrierePlan_SeulementLaListeEtSansFenetre()
    {
        var processus = new[]
        {
            P(1, "Discord"), P(2, "Discord"), P(3, "chrome"), P(4, "notepad"), P(5, "Spotify"), P(6, "OneDrive"),
            P(7, "Discord", session: 0), // service d'une autre session : jamais
        };
        var fenetresRestantes = new[] { F(3, "chrome", "Onglet") }; // Chrome affiche encore une fenêtre
        var plan = ClosePlanner.PlanBackground(processus, fenetresRestantes, Listes, Moi, Session);

        var discord = Assert.Single(plan, t => t.ProcessName == "Discord");
        Assert.Equal(new[] { 1, 2 }, discord.ProcessIds);
        Assert.Contains(plan, t => t.ProcessName == "Spotify");
        Assert.Contains(plan, t => t.ProcessName == "OneDrive");
        Assert.DoesNotContain(plan, t => t.ProcessName == "chrome");  // a une fenêtre (« Enregistrer ? ») : jamais forcé
        Assert.DoesNotContain(plan, t => t.ProcessName == "notepad"); // pas dans la liste
        Assert.All(plan, t => Assert.Equal(CloseKind.Background, t.Kind));
    }

    [Fact]
    public void ProcessusSystemes_JamaisTouches_MemeSiOnLesAjoute()
    {
        var listes = new AppLists { ToClose = ["svchost", "MsMpEng", "WlanExt", "explorer", "ModePartiel"] };
        var processus = new[] { P(1, "svchost"), P(2, "MsMpEng"), P(3, "WlanExt"), P(4, "explorer"), P(Moi, "ModePartiel") };
        Assert.Empty(ClosePlanner.PlanBackground(processus, [], listes, Moi, Session));
        Assert.Empty(ClosePlanner.PlanWindows([F(4, "explorer", "Bureau"), F(2, "MsMpEng", "Défense")], listes, Moi));
    }

    [Fact]
    public void ListeAGarder_GagneSurListeAFermer()
    {
        var listes = new AppLists { ToClose = ["Spotify"], Keep = ["spotify.exe"] };
        Assert.Empty(ClosePlanner.PlanBackground([P(1, "Spotify")], [], listes, Moi, Session));
        Assert.Empty(ClosePlanner.PlanWindows([F(1, "Spotify", "Lecture")], listes, Moi));
    }

    [Fact]
    public void NomsInsensiblesALaCasseEtAuPointExe()
    {
        var listes = new AppLists { ToClose = ["DISCORD.EXE"] };
        Assert.Single(ClosePlanner.PlanBackground([P(1, "Discord")], [], listes, Moi, Session));
    }

    [Fact]
    public void Apercu_RegroupeLesFenetres()
    {
        var fenetres = new[] { F(1, "chrome", "A"), F(2, "chrome", "B"), F(3, "notepad", "Notes.txt") };
        var processus = new[] { P(1, "chrome"), P(2, "chrome"), P(3, "notepad"), P(4, "Discord") };
        var apercu = ClosePlanner.Preview(fenetres, processus, Listes, Moi, Session);
        Assert.Equal(new[] { "Bloc-notes – Notes.txt", "Google Chrome (2 fenêtres)", "Discord (en arrière-plan)" }, apercu);
    }

    [Fact]
    public void AppliRouverte_NavigateurInvisibleIgnore()
    {
        var processus = new[] { P(1, "msedge"), P(2, "Discord"), P(3, "chrome") };
        var fenetres = new[] { F(3, "chrome", "Google") };
        Assert.Equal(new[] { "Discord", "Google Chrome" }, ClosePlanner.ForbiddenRunning(processus, fenetres, Listes, Moi, Session));
    }

    [Theory]
    [InlineData("", false)]
    [InlineData("svchost", false)]
    [InlineData(@"C:\jeu.exe", false)]
    [InlineData("Discord", true)]
    [InlineData(" monjeu.exe ", true)]
    public void ValidationDUnAjout(string nom, bool accepte) => Assert.Equal(accepte, AppCatalog.ValidateNewEntry(nom) is null);

    [Fact]
    public void ListesParDefaut_SansProcessusProtege()
    {
        Assert.DoesNotContain(AppCatalog.DefaultToClose, AppCatalog.IsProtected);
        Assert.DoesNotContain(AppCatalog.DefaultKeep, AppCatalog.IsProtected);
    }

    [Fact]
    public void Nettoyage_RetireDoublonsEtProteges()
    {
        var l = new AppLists { ToClose = ["Discord", "discord.exe", "svchost", "", "Spotify"], Keep = ["Spotify"] };
        l.Sanitize();
        Assert.Equal(new[] { "Discord" }, l.ToClose);
    }
}
