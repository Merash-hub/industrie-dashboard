using IndustrieDashboard.Core.Enums;
using IndustrieDashboard.Core.Exceptions;
using IndustrieDashboard.Core.Models;
using IndustrieDashboard.Infrastructure.Data;
using IndustrieDashboard.Infrastructure.Services;
using IndustrieDashboard.Tests.Hilfen;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using static IndustrieDashboard.Tests.Hilfen.TestBenutzer;

namespace IndustrieDashboard.Tests.Sicherheit;

/// <summary>
/// Leserechte (Schritt 1) und kleinere Härtungen (Schritt 3) aus Auftrag B,
/// soweit nicht schon in der Rechte-Testmatrix abgedeckt.
/// </summary>
public sealed class LeseschutzUndHaertungTests : IDisposable
{
    private readonly DienstUmgebung _umgebung = new();

    public void Dispose() => _umgebung.Dispose();

    // --- Kein Fluten des Audit-Logs ---

    [Fact]
    public async Task VerweigerterLesezugriff_InSchnellerFolge_WirdNurEinmalProtokolliertAberImmerVerweigert()
    {
        _umgebung.AlsBenutzer(Bediener1, Rolle.Bediener);

        for (var i = 0; i < 5; i++)
        {
            await Assert.ThrowsAsync<NichtBerechtigtException>(() => _umgebung.AuditLogLeser.GetEintraegeAsync(10));
        }

        var audit = await _umgebung.AuditEintraegeAsync();
        Assert.Single(audit, e => e.Kategorie == AuditKategorie.ZugriffVerweigert);
    }

    [Fact]
    public async Task VerweigerterLesezugriff_NachAblaufDesFensters_WirdErneutProtokolliert()
    {
        _umgebung.AlsBenutzer(Bediener1, Rolle.Bediener);

        await Assert.ThrowsAsync<NichtBerechtigtException>(() => _umgebung.AuditLogLeser.GetEintraegeAsync(10));
        _umgebung.Uhr.Weiter(LesezugriffPruefer.Unterdrueckungsfenster);
        await Assert.ThrowsAsync<NichtBerechtigtException>(() => _umgebung.AuditLogLeser.GetEintraegeAsync(10));

        var audit = await _umgebung.AuditEintraegeAsync();
        Assert.Equal(2, audit.Count(e => e.Kategorie == AuditKategorie.ZugriffVerweigert));
    }

    [Fact]
    public async Task VerweigerterLesezugriff_AndererBereichOderAndererBenutzer_WirdEigensProtokolliert()
    {
        _umgebung.AlsBenutzer(Bediener1); // ohne Rolle: weder Audit-Log noch Maschinendaten
        await Assert.ThrowsAsync<NichtBerechtigtException>(() => _umgebung.AuditLogLeser.GetEintraegeAsync(10));
        await Assert.ThrowsAsync<NichtBerechtigtException>(() => _umgebung.AnzeigeDienst.GetAuslastungsVerlaufAsync());

        _umgebung.AlsBenutzer(Administration1); // anderer Benutzer, ebenfalls ohne Rolle
        await Assert.ThrowsAsync<NichtBerechtigtException>(() => _umgebung.AnzeigeDienst.GetAuslastungsVerlaufAsync());

        var audit = await _umgebung.AuditEintraegeAsync();
        Assert.Equal(3, audit.Count(e => e.Kategorie == AuditKategorie.ZugriffVerweigert));
    }

    // --- Audit-Eintrag der Verweigerung lässt sich nicht schreiben ---

    [Fact]
    public async Task LesePruefung_AuditSchreibenScheitert_BleibtVerweigertMitVerstaendlicherAusnahmeUndErrorLog()
    {
        var schreiber = new AufzeichnenderAuditSchreiber { SchreibenSchlaegtFehl = true };
        var logger = new AufzeichnenderLogger<LesezugriffPruefer>();
        var pruefer = new LesezugriffPruefer(_umgebung.BenutzerKontext, schreiber, _umgebung.Uhr, logger);
        var leser = new AuditLogLeser(_umgebung.DbContextFactory, pruefer);
        _umgebung.AlsBenutzer(Bediener1, Rolle.Bediener);

        var ausnahme = await Assert.ThrowsAsync<AuditSchreibfehlerException>(() => leser.GetEintraegeAsync(10));

        Assert.Contains("verweigert", ausnahme.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("IT", ausnahme.Message);
        Assert.IsType<IOException>(ausnahme.InnerException);
        Assert.Single(logger.Fehler);
    }

    [Fact]
    public async Task Kontrolleingriff_AuditSchreibenScheitert_BleibtVerweigertMitVerstaendlicherAusnahmeUndErrorLog()
    {
        var optionen = new DbContextOptionsBuilder<AppDbContext>(_umgebung.Optionen)
            .AddInterceptors(new VerweigerungsAuditSchlaegtFehl())
            .Options;
        var logger = new AufzeichnenderLogger<KontrolleingriffService>();
        var dienst = _umgebung.NeuerKontrolleingriffService(new DienstUmgebung.TestDbContextFactory(optionen), logger: logger);
        var id = await _umgebung.LegeAnforderungAnAsync(Instandhaltung1, KontrolleingriffStatus.Angefordert);
        _umgebung.AlsBenutzer(Bediener1, Rolle.Bediener);

        var ausnahme = await Assert.ThrowsAsync<AuditSchreibfehlerException>(() => dienst.FreigebenAsync(id));

        Assert.Contains("Keine Berechtigung zum Freigeben", ausnahme.VerweigerungsGrund);
        Assert.Equal(KontrolleingriffStatus.Angefordert, await _umgebung.StatusAsync(id));
        Assert.Single(logger.Fehler);
    }

    // --- Reihenfolge: zuerst Berechtigung, dann Eingaben ---

    [Fact]
    public async Task AnfordernAsync_OhneBerechtigungUndZuLang_MeldetFehlendeBerechtigungNichtDieLaenge()
    {
        _umgebung.AlsBenutzer(Administration1, Rolle.Administration);

        await Assert.ThrowsAsync<NichtBerechtigtException>(
            () => _umgebung.KontrolleingriffService.AnfordernAsync(1, new string('x', 501)));
    }

    [Fact]
    public async Task AblehnenAsync_ZuLangeBegruendung_WirdAbgelehnt()
    {
        var id = await _umgebung.LegeAnforderungAnAsync(Instandhaltung1, KontrolleingriffStatus.Angefordert);
        _umgebung.AlsBenutzer(Instandhaltung2, Rolle.Instandhaltung);

        await Assert.ThrowsAsync<ArgumentException>(
            () => _umgebung.KontrolleingriffService.AblehnenAsync(id, new string('x', 501)));
        Assert.Equal(KontrolleingriffStatus.Angefordert, await _umgebung.StatusAsync(id));
    }

    [Fact]
    public async Task GetEintraegeAsync_OhneBerechtigungUndUngueltigeAnzahl_MeldetFehlendeBerechtigung()
    {
        _umgebung.AlsBenutzer(Bediener1, Rolle.Bediener);

        await Assert.ThrowsAsync<NichtBerechtigtException>(() => _umgebung.AuditLogLeser.GetEintraegeAsync(0));
    }

    // --- maxAnzahl 1..500 ---

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(501)]
    [InlineData(int.MaxValue)]
    public async Task MaxAnzahl_AusserhalbVon1Bis500_WirftArgumentOutOfRange(int maxAnzahl)
    {
        _umgebung.AlsBenutzer(Schichtleitung1, Rolle.Schichtleitung);

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => _umgebung.AuditLogLeser.GetEintraegeAsync(maxAnzahl));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => _umgebung.KontrolleingriffService.GetAlleAnforderungenAsync(maxAnzahl));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(500)]
    public async Task MaxAnzahl_Grenzwerte_SindErlaubt(int maxAnzahl)
    {
        _umgebung.AlsBenutzer(Schichtleitung1, Rolle.Schichtleitung);

        await _umgebung.AuditLogLeser.GetEintraegeAsync(maxAnzahl);
        await _umgebung.KontrolleingriffService.GetAlleAnforderungenAsync(maxAnzahl);
    }

    // --- Live-Ereignisse nur mit Leserecht, ohne Audit pro Takt ---

    [Fact]
    public async Task AnzeigeDienst_WertAktualisiert_NurMitMaschinenAnsehen()
    {
        var empfangen = 0;
        _umgebung.AnzeigeDienst.WertAktualisiert += (_, _) => empfangen++;

        _umgebung.AlsBenutzer(Bediener1, Rolle.Bediener);
        _umgebung.DatenQuelle.Ausloesen();

        _umgebung.AlsBenutzer(Bediener1);
        _umgebung.DatenQuelle.Ausloesen();
        _umgebung.DatenQuelle.Ausloesen();

        Assert.Equal(1, empfangen);
        Assert.Empty(await _umgebung.AuditEintraegeAsync());
    }

    [Fact]
    public async Task AnzeigeDienst_VerlaufAktualisiert_NurMitMaschinenAnsehen()
    {
        // Live-Kurve braucht nur MaschinenAnsehen (AuswertungAnsehen ist für
        // echte Auswertungen reserviert): Bediener bekommt sie, ohne Rolle nicht.
        var empfangen = 0;
        _umgebung.AnzeigeDienst.VerlaufAktualisiert += (_, _) => empfangen++;

        _umgebung.AlsBenutzer(Bediener1);
        _umgebung.VerlaufsDienst.Ausloesen();

        _umgebung.AlsBenutzer(Bediener1, Rolle.Bediener);
        _umgebung.VerlaufsDienst.Ausloesen();

        Assert.Equal(1, empfangen);
        Assert.Empty(await _umgebung.AuditEintraegeAsync());
    }

    [Fact]
    public void AnzeigeDienst_Dispose_MeldetSichVonDenQuellenAb()
    {
        Assert.Equal(1, _umgebung.DatenQuelle.AnzahlAbonnenten);
        Assert.Equal(1, _umgebung.VerlaufsDienst.AnzahlAbonnenten);

        _umgebung.AnzeigeDienst.Dispose();

        Assert.Equal(0, _umgebung.DatenQuelle.AnzahlAbonnenten);
        Assert.Equal(0, _umgebung.VerlaufsDienst.AnzahlAbonnenten);
    }

    /// <summary>Simuliert eine Datenbank, die den Verweigerungs-Eintrag nicht speichern kann.</summary>
    private sealed class VerweigerungsAuditSchlaegtFehl : SaveChangesInterceptor
    {
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            var enthaeltVerweigerung = eventData.Context!.ChangeTracker.Entries<AuditLogEintrag>()
                .Any(e => e.Entity.Kategorie == AuditKategorie.ZugriffVerweigert);

            if (enthaeltVerweigerung)
            {
                throw new IOException("Simulierter Datenbankfehler (Test).");
            }

            return ValueTask.FromResult(result);
        }
    }
}
