using IndustrieDashboard.Core.Enums;
using IndustrieDashboard.Modules.Kontrolleingriffe.ViewModels;
using IndustrieDashboard.Shared.Events;
using IndustrieDashboard.Shared.Mvvm;
using IndustrieDashboard.Tests.Hilfen;
using Xunit;
using static IndustrieDashboard.Tests.Hilfen.TestBenutzer;

namespace IndustrieDashboard.Tests.Modules;

/// <summary>
/// Eindeutige Beschriftung der Anforderungskarten (Nummer, Maschinenname,
/// Aktion, anfordernde Person mit Zeitpunkt, Zeugenpfad) und die Ja/Nein-
/// Rückfrage vor Freigeben und Ablehnen. Läuft gegen den echten
/// <c>KontrolleingriffService</c>, damit "Nein" nachweislich nichts ändert.
/// </summary>
public sealed class KontrolleingriffeViewModelTests : IDisposable
{
    private readonly DienstUmgebung _umgebung = new();
    private readonly FakeBestaetigungsDialog _dialog = new();

    public void Dispose() => _umgebung.Dispose();

    private async Task<KontrolleingriffeViewModel> GeladenesViewModelAsync()
    {
        var viewModel = new KontrolleingriffeViewModel(
            _umgebung.KontrolleingriffService,
            _umgebung.AuditLogLeser,
            _umgebung.BenutzerKontext,
            new EventAggregator(),
            _dialog);
        await viewModel.LadenAsync();
        return viewModel;
    }

    private Task<int> StoppAnforderungAsync(int maschineId = 1, KontrolleingriffStatus status = KontrolleingriffStatus.Angefordert) =>
        _umgebung.LegeAnforderungAnAsync(Instandhaltung1, status, a =>
        {
            a.MaschineId = maschineId;
            a.Beschreibung = "Stopp für 'Testmaschine' angefordert (Prototyp-Demo, kein Not-Halt)";
        });

    [Fact]
    public async Task Karte_ZeigtNummerMaschinennamenAktionUndAnforderndePerson()
    {
        var id = await StoppAnforderungAsync();
        _umgebung.AlsBenutzer(Instandhaltung2, Rolle.Instandhaltung);

        var karte = Assert.Single((await GeladenesViewModelAsync()).OffeneAnforderungen);

        Assert.Equal($"Anforderung Nr. {id}", karte.NummerAnzeige);
        Assert.Equal("Testmaschine (#1)", karte.MaschineAnzeige);
        Assert.Equal("Stopp", karte.AktionAnzeige);
        Assert.Equal("Thomas Krause", karte.AngefordertVon);
        Assert.Equal("Stopp freigeben", karte.FreigebenBeschriftung);
        Assert.Equal("Stopp ablehnen", karte.AblehnenBeschriftung);
        Assert.False(karte.IstZeugenpfad);
    }

    [Fact]
    public async Task Karte_UnbekannteMaschine_ZeigtNummerMitHinweis()
    {
        await StoppAnforderungAsync(maschineId: 99);
        _umgebung.AlsBenutzer(Instandhaltung2, Rolle.Instandhaltung);

        var karte = Assert.Single((await GeladenesViewModelAsync()).OffeneAnforderungen);

        Assert.Equal("Maschine #99 (unbekannt)", karte.MaschineAnzeige);
    }

    [Fact]
    public async Task Karte_ZeigtZeitpunktInOrtszeit()
    {
        await StoppAnforderungAsync();
        _umgebung.AlsBenutzer(Instandhaltung2, Rolle.Instandhaltung);
        var erwartet = _umgebung.Uhr.GetUtcNow().UtcDateTime.ToLocalTime().ToString("dd.MM.yyyy HH:mm");

        var karte = Assert.Single((await GeladenesViewModelAsync()).OffeneAnforderungen);

        Assert.Equal(erwartet, karte.AngefordertAmAnzeige);
    }

    [Fact]
    public async Task Karte_Zeugenpfad_ZeigtZeugeUndAusnahmegrund()
    {
        await _umgebung.LegeAnforderungAnAsync(Instandhaltung1, KontrolleingriffStatus.ZeugeBestaetigt, a =>
        {
            a.Beschreibung = "Stopp für 'Testmaschine'";
            a.AusnahmeGrund = "Alleinbesetzung Nachtschicht";
            a.ZeugeKennung = Schichtleitung1.Kennung.Wert;
            a.ZeugeAnzeigename = Schichtleitung1.Anzeigename;
            a.ZeugeBestaetigtAm = _umgebung.Uhr.GetUtcNow().UtcDateTime;
        });
        _umgebung.AlsBenutzer(Instandhaltung1, Rolle.Instandhaltung);

        var karte = Assert.Single((await GeladenesViewModelAsync()).OffeneAnforderungen);

        Assert.True(karte.IstZeugenpfad);
        Assert.StartsWith("Erika Leitung", karte.ZeugeAnzeige);
        Assert.Equal("Alleinbesetzung Nachtschicht", karte.AusnahmeGrundAnzeige);
        var frage = karte.BestaetigungsFrage("freigeben");
        Assert.Contains("Zeuge: Erika Leitung", frage);
        Assert.Contains("Ausnahmegrund: Alleinbesetzung Nachtschicht", frage);
    }

    [Fact]
    public async Task Freigeben_NachfrageMitNein_AendertNichts()
    {
        var id = await StoppAnforderungAsync();
        _umgebung.AlsBenutzer(Instandhaltung2, Rolle.Instandhaltung);
        var viewModel = await GeladenesViewModelAsync();
        _dialog.Antwort = false;

        await viewModel.FreigebenCommand.ExecuteAsync(viewModel.OffeneAnforderungen[0]);

        Assert.Equal(KontrolleingriffStatus.Angefordert, await _umgebung.StatusAsync(id));
        var frage = Assert.Single(_dialog.Fragen);
        Assert.StartsWith("Stopp an Testmaschine (#1) freigeben?", frage);
        Assert.Contains($"Anforderung Nr. {id}", frage);
        Assert.Contains("Angefordert von: Thomas Krause am ", frage);
        Assert.Contains("Abgebrochen", viewModel.StatusMeldung);
    }

    [Fact]
    public async Task Freigeben_NachfrageMitJa_GibtFrei()
    {
        var id = await StoppAnforderungAsync();
        _umgebung.AlsBenutzer(Instandhaltung2, Rolle.Instandhaltung);
        var viewModel = await GeladenesViewModelAsync();
        _dialog.Antwort = true;

        await viewModel.FreigebenCommand.ExecuteAsync(viewModel.OffeneAnforderungen[0]);

        Assert.Equal(KontrolleingriffStatus.Freigegeben, await _umgebung.StatusAsync(id));
        Assert.Contains($"Anforderung Nr. {id}", viewModel.StatusMeldung);
        Assert.Contains("freigegeben", viewModel.StatusMeldung);
    }

    [Fact]
    public async Task Ablehnen_NachfrageMitNein_AendertNichts_MitJa_LehntAb()
    {
        var id = await StoppAnforderungAsync();
        _umgebung.AlsBenutzer(Instandhaltung2, Rolle.Instandhaltung);
        var viewModel = await GeladenesViewModelAsync();

        _dialog.Antwort = false;
        await viewModel.AblehnenCommand.ExecuteAsync(viewModel.OffeneAnforderungen[0]);
        Assert.Equal(KontrolleingriffStatus.Angefordert, await _umgebung.StatusAsync(id));
        Assert.StartsWith("Stopp an Testmaschine (#1) ablehnen?", _dialog.Fragen[0]);

        _dialog.Antwort = true;
        await viewModel.AblehnenCommand.ExecuteAsync(viewModel.OffeneAnforderungen[0]);
        Assert.Equal(KontrolleingriffStatus.Abgelehnt, await _umgebung.StatusAsync(id));
    }

    [Fact]
    public async Task GetMaschinenNamen_LiefertNurNamen()
    {
        _umgebung.AlsBenutzer(Bediener1, Rolle.Bediener);

        var namen = await _umgebung.KontrolleingriffService.GetMaschinenNamenAsync();

        Assert.Equal("Testmaschine", Assert.Single(namen).Value);
    }

    private sealed class FakeBestaetigungsDialog : IBestaetigungsDialog
    {
        public bool Antwort { get; set; }

        public List<string> Fragen { get; } = new();

        public bool Bestaetige(string titel, string frage)
        {
            Fragen.Add(frage);
            return Antwort;
        }
    }
}
