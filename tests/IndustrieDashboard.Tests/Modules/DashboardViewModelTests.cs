using IndustrieDashboard.Core.Enums;
using IndustrieDashboard.Core.Interfaces;
using IndustrieDashboard.Core.Models;
using IndustrieDashboard.Modules.Dashboard.ViewModels;
using IndustrieDashboard.Shared.Events;
using IndustrieDashboard.Tests.Hilfen;
using LiveChartsCore.SkiaSharpView;
using Xunit;

namespace IndustrieDashboard.Tests.Modules;

/// <summary>
/// Deckt die Anbindung von <see cref="DashboardViewModel"/> an den
/// <see cref="IMaschinenAnzeigeDienst"/> ab: Verlauf überdauert einen
/// Modulwechsel (Spezifikation Teil B), keine zurückbleibenden Abonnenten,
/// und ohne Leserecht fragt das ViewModel den Dienst gar nicht erst.
/// </summary>
public sealed class DashboardViewModelTests
{
    private static readonly Benutzer Testperson = new(new BenutzerKennung("proto:test"), "Test Benutzer");

    [Fact]
    public async Task InitialisierenAsync_ZweitesViewModel_SiehtVerlaufDesErstenOhneZurueckbleibendeAbonnenten()
    {
        var anzeigeDienst = new FakeAnzeigeDienst();
        var benutzerKontext = new TestBenutzerKontext();
        benutzerKontext.Setzen(Testperson, Rolle.Instandhaltung);

        var erstesViewModel = NeuesViewModel(anzeigeDienst, benutzerKontext);
        await erstesViewModel.InitialisierenAsync();

        Assert.Equal(2, anzeigeDienst.AnzahlAbonnenten);
        Assert.Contains(42.0, WerteDerErstenSerie(erstesViewModel));

        erstesViewModel.Dispose();
        Assert.Equal(0, anzeigeDienst.AnzahlAbonnenten);
        Assert.Equal(0, benutzerKontext.AnzahlAbonnenten);

        var zweitesViewModel = NeuesViewModel(anzeigeDienst, benutzerKontext);
        await zweitesViewModel.InitialisierenAsync();

        Assert.Equal(2, anzeigeDienst.AnzahlAbonnenten);
        Assert.Contains(42.0, WerteDerErstenSerie(zweitesViewModel));

        zweitesViewModel.Dispose();
        Assert.Equal(0, anzeigeDienst.AnzahlAbonnenten);
    }

    [Fact]
    public async Task InitialisierenAsync_BedienerOhneAuswertungsrecht_SiehtLiveKurve()
    {
        // Die Live-Kurve braucht nur MaschinenAnsehen; AuswertungAnsehen
        // (hat der Bediener nicht) ist für echte Auswertungen reserviert.
        var anzeigeDienst = new FakeAnzeigeDienst();
        var benutzerKontext = new TestBenutzerKontext();
        benutzerKontext.Setzen(Testperson, Rolle.Bediener);
        Assert.False(benutzerKontext.HatBerechtigung(Berechtigung.AuswertungAnsehen));

        var viewModel = NeuesViewModel(anzeigeDienst, benutzerKontext);
        await viewModel.InitialisierenAsync();

        Assert.Equal(1, anzeigeDienst.MaschinenAbrufe);
        Assert.Equal(1, anzeigeDienst.VerlaufAbrufe);
        Assert.True(viewModel.DarfLiveVerlaufSehen);
        Assert.False(viewModel.KeinLiveVerlaufRecht);
        Assert.Contains(42.0, WerteDerErstenSerie(viewModel));
    }

    [Fact]
    public async Task InitialisierenAsync_OhneRolle_LiestWederMaschinenNochVerlauf()
    {
        var anzeigeDienst = new FakeAnzeigeDienst();
        var benutzerKontext = new TestBenutzerKontext();
        benutzerKontext.Setzen(Testperson);

        var viewModel = NeuesViewModel(anzeigeDienst, benutzerKontext);
        await viewModel.InitialisierenAsync();

        Assert.Equal(0, anzeigeDienst.MaschinenAbrufe);
        Assert.Equal(0, anzeigeDienst.VerlaufAbrufe);
        Assert.Empty(viewModel.Maschinen);
    }

    [Fact]
    public void StoppAnfordern_HinweisNenntKeinenNotHalt()
    {
        var benutzerKontext = new TestBenutzerKontext();
        benutzerKontext.Setzen(Testperson, Rolle.Bediener);

        var viewModel = NeuesViewModel(new FakeAnzeigeDienst(), benutzerKontext);

        Assert.Contains("Kein Not-Halt", viewModel.StoppAnfordernHinweis);
        Assert.Equal("Kein Not-Halt. Not-Halt nur an der Maschine.", DashboardViewModel.KeinNotHaltHinweis);
    }

    private static DashboardViewModel NeuesViewModel(FakeAnzeigeDienst anzeigeDienst, TestBenutzerKontext benutzerKontext) =>
        new(anzeigeDienst, new FakeKontrolleingriffService(), benutzerKontext, new EventAggregator());

    private static IEnumerable<double> WerteDerErstenSerie(DashboardViewModel viewModel)
    {
        var serie = Assert.IsType<LineSeries<double>>(viewModel.AuslastungsSerien[0]);
        return Assert.IsAssignableFrom<IEnumerable<double>>(serie.Values);
    }

    private sealed class FakeAnzeigeDienst : IMaschinenAnzeigeDienst
    {
        public int MaschinenAbrufe { get; private set; }

        public int VerlaufAbrufe { get; private set; }

        public event EventHandler<MaschinenwertAktualisiertEventArgs>? WertAktualisiert;

        public event EventHandler? VerlaufAktualisiert;

        public int AnzahlAbonnenten =>
            (WertAktualisiert?.GetInvocationList().Length ?? 0) + (VerlaufAktualisiert?.GetInvocationList().Length ?? 0);

        public Task<IReadOnlyList<Maschine>> GetMaschinenAsync(CancellationToken ct = default)
        {
            MaschinenAbrufe++;
            return Task.FromResult<IReadOnlyList<Maschine>>(Array.Empty<Maschine>());
        }

        public Task<IReadOnlyList<Anzeigepunkt>> GetAuslastungsVerlaufAsync(CancellationToken ct = default)
        {
            VerlaufAbrufe++;
            return Task.FromResult<IReadOnlyList<Anzeigepunkt>>(new List<Anzeigepunkt> { new(DateTime.UtcNow, 42, 40, 44) });
        }

        // Nur zur vollständigen Schnittstellenerfüllung; in diesen Tests ungenutzt.
        public void Ausloesen()
        {
            WertAktualisiert?.Invoke(this, new MaschinenwertAktualisiertEventArgs { MaschineId = 1, NeuerWert = 1, Status = MaschinenStatus.Laeuft });
            VerlaufAktualisiert?.Invoke(this, EventArgs.Empty);
        }
    }

    private sealed class FakeKontrolleingriffService : IKontrolleingriffService
    {
        public Task<KontrolleingriffAnforderung> AnfordernAsync(int maschineId, string beschreibung, CancellationToken ct = default) =>
            throw new NotImplementedException();

        public Task<KontrolleingriffAnforderung> FreigebenAsync(int anforderungId, CancellationToken ct = default) =>
            throw new NotImplementedException();

        public Task<KontrolleingriffAnforderung> AblehnenAsync(int anforderungId, string? begruendung, CancellationToken ct = default) =>
            throw new NotImplementedException();

        public Task<KontrolleingriffAnforderung> ZurueckziehenAsync(int anforderungId, CancellationToken ct = default) =>
            throw new NotImplementedException();

        public Task<KontrolleingriffAnforderung> FreigabeMitZeugeAnfordernAsync(int anforderungId, string ausnahmeGrund, CancellationToken ct = default) =>
            throw new NotImplementedException();

        public Task<KontrolleingriffAnforderung> AlsZeugeBestaetigenAsync(int anforderungId, CancellationToken ct = default) =>
            throw new NotImplementedException();

        public Task<IReadOnlyList<KontrolleingriffAnforderung>> GetOffeneAnforderungenAsync(CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<KontrolleingriffAnforderung>>(Array.Empty<KontrolleingriffAnforderung>());

        public Task<IReadOnlyList<KontrolleingriffAnforderung>> GetAlleAnforderungenAsync(int maxAnzahl = 100, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<KontrolleingriffAnforderung>>(Array.Empty<KontrolleingriffAnforderung>());

        public Task<IReadOnlyDictionary<int, string>> GetMaschinenNamenAsync(CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyDictionary<int, string>>(new Dictionary<int, string>());
    }
}
