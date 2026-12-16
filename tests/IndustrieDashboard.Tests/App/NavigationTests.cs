using IndustrieDashboard.App.ViewModels;
using IndustrieDashboard.Core.Enums;
using IndustrieDashboard.Core.Models;
using IndustrieDashboard.Modules.Dashboard;
using IndustrieDashboard.Modules.Kontrolleingriffe;
using IndustrieDashboard.Modules.Maschinenueberwachung;
using IndustrieDashboard.Modules.Schichtplanung;
using IndustrieDashboard.Shared.Modules;
using IndustrieDashboard.Tests.Hilfen;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace IndustrieDashboard.Tests.App;

/// <summary>
/// Navigation nach Leserechten: welche Module sieht welche Rolle, die
/// Hinweisseite ohne Rolle, und das Neubewerten beim Benutzerwechsel.
/// Läuft ohne Prototyp-Anbieter (TestBenutzerKontext), also auch in Release.
/// </summary>
public sealed class NavigationTests : IDisposable
{
    private static readonly Benutzer Person = new(new BenutzerKennung("proto:navigation"), "Navi Test");

    private readonly ServiceProvider _serviceProvider = new ServiceCollection().BuildServiceProvider();
    private readonly TestBenutzerKontext _benutzerKontext = new();

    public void Dispose() => _serviceProvider.Dispose();

    /// <summary>Die echten vier Module, wie in App.xaml.cs.</summary>
    private static IReadOnlyList<IAppModule> EchteModule() => new IAppModule[]
    {
        new DashboardModule(),
        new SchichtplanungModule(),
        new MaschinenueberwachungModule(),
        new KontrolleingriffeModule()
    };

    /// <summary>
    /// Erwartung ausdrücklich je Rolle aufgeschrieben (nicht aus dem Code
    /// abgeleitet), damit eine Änderung an Matrix oder Modulen hier auffällt.
    /// Administration sieht "Kontrolleingriffe" nur wegen AuditLogLesen
    /// (dort dann nur den Audit-Trail, keine Anforderungen).
    /// </summary>
    public static TheoryData<Rolle?, string[]> SichtbareModuleJeRolle => new()
    {
        { null, Array.Empty<string>() },
        { Rolle.Bediener, new[] { "Dashboard", "Schichtplanung", "Maschinenüberwachung", "Kontrolleingriffe" } },
        { Rolle.Maschineneinrichter, new[] { "Dashboard", "Schichtplanung", "Maschinenüberwachung", "Kontrolleingriffe" } },
        { Rolle.Schichtleitung, new[] { "Dashboard", "Schichtplanung", "Maschinenüberwachung", "Kontrolleingriffe" } },
        { Rolle.Instandhaltung, new[] { "Dashboard", "Schichtplanung", "Maschinenüberwachung", "Kontrolleingriffe" } },
        { Rolle.Administration, new[] { "Dashboard", "Schichtplanung", "Maschinenüberwachung", "Kontrolleingriffe" } },
    };

    [Theory]
    [MemberData(nameof(SichtbareModuleJeRolle))]
    public void EchteModule_SichtbarJeRolle(Rolle? rolle, string[] erwartet)
    {
        SetzeRolle(rolle);

        var sichtbar = EchteModule()
            .Where(m => ModulFreigabe.IstSichtbar(m, _benutzerKontext))
            .OrderBy(m => m.Reihenfolge)
            .Select(m => m.AnzeigeName)
            .ToArray();

        Assert.Equal(erwartet, sichtbar);
    }

    [Theory]
    [InlineData(Berechtigung.MaschinenAnsehen, typeof(DashboardModule))]
    [InlineData(Berechtigung.MaschinenAnsehen, typeof(MaschinenueberwachungModule))]
    [InlineData(Berechtigung.SchichtplanAnsehen, typeof(SchichtplanungModule))]
    [InlineData(Berechtigung.AuditLogLesen, typeof(KontrolleingriffeModule))]
    [InlineData(Berechtigung.KontrolleingriffAnfordern, typeof(KontrolleingriffeModule))]
    public void EchteModule_NennenIhreAnzeigeBerechtigung(Berechtigung berechtigung, Type modulTyp)
    {
        var modul = EchteModule().Single(m => m.GetType() == modulTyp);

        Assert.Contains(berechtigung, modul.AnzeigeBerechtigungen);
    }

    [Fact]
    public void Modul_OhneAnzeigeBerechtigungen_IstNieSichtbar()
    {
        SetzeRolle(Rolle.Schichtleitung);

        Assert.False(ModulFreigabe.IstSichtbar(new TestModul("Leer", 0), _benutzerKontext));
    }

    [Fact]
    public void OhneRolle_KeineModuleUndNurHinweisseite()
    {
        SetzeRolle(null);

        var viewModel = new MainWindowViewModel(_serviceProvider, EchteModule(), _benutzerKontext);

        Assert.Empty(viewModel.NavigationEintraege);
        Assert.Null(viewModel.AusgewaehlterEintrag);
        var hinweis = Assert.IsType<HinweisAnsicht>(viewModel.AktuelleAnsicht);
        Assert.Equal(MainWindowViewModel.KeineRolleText, hinweis.Text);
        Assert.False(viewModel.RollenFehlerVorhanden);
    }

    [Fact]
    public void Benutzerwechsel_AktuellesModulNichtMehrErlaubt_NavigiertWeg()
    {
        var nurAudit = new TestModul("Audit", 0, Berechtigung.AuditLogLesen);
        var maschinen = new TestModul("Maschinen", 1, Berechtigung.MaschinenAnsehen);
        SetzeRolle(Rolle.Schichtleitung);

        var viewModel = new MainWindowViewModel(_serviceProvider, new IAppModule[] { nurAudit, maschinen }, _benutzerKontext);
        Assert.Equal("Audit", viewModel.AusgewaehlterEintrag!.AnzeigeName);

        SetzeRolle(Rolle.Bediener);

        Assert.Equal(new[] { "Maschinen" }, viewModel.NavigationEintraege.Select(e => e.AnzeigeName));
        Assert.Equal("Maschinen", viewModel.AusgewaehlterEintrag!.AnzeigeName);
        Assert.Equal("Maschinen", Assert.IsType<TestAnsicht>(viewModel.AktuelleAnsicht).Modul);
    }

    [Fact]
    public void Benutzerwechsel_AktuellesModulWeiterErlaubt_BleibtGeoeffnetOhneNeuErzeugung()
    {
        var maschinen = new TestModul("Maschinen", 0, Berechtigung.MaschinenAnsehen);
        var audit = new TestModul("Audit", 1, Berechtigung.AuditLogLesen);
        SetzeRolle(Rolle.Schichtleitung);

        var viewModel = new MainWindowViewModel(_serviceProvider, new IAppModule[] { maschinen, audit }, _benutzerKontext);
        var ansichtVorher = viewModel.AktuelleAnsicht;

        SetzeRolle(Rolle.Bediener);

        Assert.Same(ansichtVorher, viewModel.AktuelleAnsicht);
        Assert.Equal(new[] { "Maschinen" }, viewModel.NavigationEintraege.Select(e => e.AnzeigeName));

        SetzeRolle(Rolle.Administration);

        Assert.Equal(new[] { "Maschinen", "Audit" }, viewModel.NavigationEintraege.Select(e => e.AnzeigeName));
        Assert.Same(ansichtVorher, viewModel.AktuelleAnsicht);
    }

    [Fact]
    public void Benutzerwechsel_ZuKeinerRolle_ZeigtHinweisseite()
    {
        SetzeRolle(Rolle.Bediener);
        var viewModel = new MainWindowViewModel(_serviceProvider, new IAppModule[] { new TestModul("Maschinen", 0, Berechtigung.MaschinenAnsehen) }, _benutzerKontext);

        SetzeRolle(null);

        Assert.Empty(viewModel.NavigationEintraege);
        Assert.IsType<HinweisAnsicht>(viewModel.AktuelleAnsicht);
    }

    [Fact]
    public void AusgewaehlterEintrag_NichtErlaubtesModul_WirdIgnoriert()
    {
        var maschinen = new TestModul("Maschinen", 0, Berechtigung.MaschinenAnsehen);
        var audit = new TestModul("Audit", 1, Berechtigung.AuditLogLesen);
        SetzeRolle(Rolle.Schichtleitung);
        var viewModel = new MainWindowViewModel(_serviceProvider, new IAppModule[] { maschinen, audit }, _benutzerKontext);
        var auditEintrag = viewModel.NavigationEintraege.Single(e => e.AnzeigeName == "Audit");

        SetzeRolle(Rolle.Bediener);
        viewModel.AusgewaehlterEintrag = auditEintrag;

        Assert.Equal("Maschinen", viewModel.AusgewaehlterEintrag!.AnzeigeName);
    }

    private void SetzeRolle(Rolle? rolle)
    {
        if (rolle is { } r)
        {
            _benutzerKontext.Setzen(Person, r);
        }
        else
        {
            _benutzerKontext.Setzen(Person);
        }
    }

    private sealed record TestAnsicht(string Modul);

    private sealed class TestModul : IAppModule
    {
        public TestModul(string anzeigeName, int reihenfolge, params Berechtigung[] berechtigungen)
        {
            AnzeigeName = anzeigeName;
            Reihenfolge = reihenfolge;
            AnzeigeBerechtigungen = berechtigungen.ToHashSet();
        }

        public string AnzeigeName { get; }

        public string IconKind => "Test";

        public int Reihenfolge { get; }

        public IReadOnlySet<Berechtigung> AnzeigeBerechtigungen { get; }

        public void RegisterServices(IServiceCollection services)
        {
        }

        public object ErzeugeStartView(IServiceProvider serviceProvider) => new TestAnsicht(AnzeigeName);
    }
}
