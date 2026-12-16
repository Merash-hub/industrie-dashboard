using IndustrieDashboard.Core.Enums;
using IndustrieDashboard.Core.Exceptions;
using IndustrieDashboard.Core.Models;
using IndustrieDashboard.Infrastructure.Data;
using IndustrieDashboard.Infrastructure.Services;
using IndustrieDashboard.Tests.Hilfen;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using static IndustrieDashboard.Tests.Hilfen.TestBenutzer;

namespace IndustrieDashboard.Tests.Sicherheit;

/// <summary>
/// Zwei wirklich gleichzeitige Aktionen auf dieselbe Anforderung, jede mit
/// eigenem Benutzer, eigenem Dienst und eigener Datenbankverbindung auf
/// dieselbe SQLite-Datei. Eine Startschranke sorgt dafür, dass beide die
/// Anforderung geladen haben, bevor eine speichert - ohne feste Wartezeit.
/// Erwartung: Der Concurrency-Token (Status) greift, genau eine Aktion gewinnt,
/// die andere bekommt <see cref="GleichzeitigkeitskonfliktException"/> mit
/// Audit-Eintrag <see cref="AuditKategorie.ZugriffVerweigert"/>.
/// </summary>
public sealed class GleichzeitigkeitTests : IDisposable
{
    private readonly string _dateiPfad = Path.Combine(Path.GetTempPath(), $"industriedashboard-test-{Guid.NewGuid():N}.db");
    private readonly DbContextOptions<AppDbContext> _optionenOhneSchranke;

    public GleichzeitigkeitTests()
    {
        _optionenOhneSchranke = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite($"Data Source={_dateiPfad};Pooling=False")
            .Options;

        using var db = new AppDbContext(_optionenOhneSchranke);
        db.Database.Migrate();
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        File.Delete(_dateiPfad);
    }

    [Fact]
    public async Task FreigebenUndAblehnenGleichzeitig_GenauEineAktionGewinnt()
    {
        var uhr = new SteuerbareUhr();
        var schreiber = new AuditLogSchreiber(new Factory(_optionenOhneSchranke));
        var schranke = new Startschranke(teilnehmer: 2);
        var optionenMitSchranke = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite($"Data Source={_dateiPfad};Pooling=False")
            .AddInterceptors(new WarteVorDemErstenSpeichern(schranke))
            .Options;

        int anforderungId;
        await using (var db = new AppDbContext(_optionenOhneSchranke))
        {
            var anforderung = new KontrolleingriffAnforderung
            {
                MaschineId = 1,
                Beschreibung = "Gleichzeitigkeit",
                AngefordertVon = Instandhaltung1.Anzeigename,
                AngefordertVonKennung = Instandhaltung1.Kennung.Wert,
                Status = KontrolleingriffStatus.Angefordert
            };
            db.KontrolleingriffAnforderungen.Add(anforderung);
            await db.SaveChangesAsync();
            anforderungId = anforderung.Id;
        }

        var freigebende = new TestBenutzerKontext();
        freigebende.Setzen(Instandhaltung2, Rolle.Instandhaltung);
        var ablehnende = new TestBenutzerKontext();
        ablehnende.Setzen(Instandhaltung3, Rolle.Instandhaltung);

        var dienstFreigabe = NeuerDienst(optionenMitSchranke, freigebende, schreiber, uhr);
        var dienstAblehnung = NeuerDienst(optionenMitSchranke, ablehnende, schreiber, uhr);

        var freigabe = Task.Run(() => dienstFreigabe.FreigebenAsync(anforderungId));
        var ablehnung = Task.Run(() => dienstAblehnung.AblehnenAsync(anforderungId, "Gleichzeitig"));

        var ergebnisse = new[]
        {
            await Record.ExceptionAsync(() => freigabe),
            await Record.ExceptionAsync(() => ablehnung)
        };

        Assert.Equal(1, ergebnisse.Count(e => e is null));
        var verlierer = Assert.Single(ergebnisse, e => e is not null);
        Assert.IsType<GleichzeitigkeitskonfliktException>(verlierer);

        await using var pruefDb = new AppDbContext(_optionenOhneSchranke);
        var endstand = await pruefDb.KontrolleingriffAnforderungen.SingleAsync(a => a.Id == anforderungId);
        var erwarteterStatus = ergebnisse[0] is null ? KontrolleingriffStatus.Freigegeben : KontrolleingriffStatus.Abgelehnt;
        Assert.Equal(erwarteterStatus, endstand.Status);

        var audit = await pruefDb.AuditLogEintraege.ToListAsync();
        Assert.Single(audit, e => e.Kategorie == AuditKategorie.Kontrolleingriff);
        var verweigerung = Assert.Single(audit, e => e.Kategorie == AuditKategorie.ZugriffVerweigert);
        Assert.Contains("gleichzeitig", verweigerung.Begruendung, StringComparison.OrdinalIgnoreCase);
    }

    private static KontrolleingriffService NeuerDienst(
        DbContextOptions<AppDbContext> optionen, TestBenutzerKontext benutzer, AuditLogSchreiber schreiber, SteuerbareUhr uhr) =>
        new(new Factory(optionen),
            benutzer,
            new LesezugriffPruefer(benutzer, schreiber, uhr, NullLogger<LesezugriffPruefer>.Instance),
            new FakeMaschinenDatenQuelle(),
            uhr,
            NullLogger<KontrolleingriffService>.Instance);

    private sealed class Factory : IDbContextFactory<AppDbContext>
    {
        private readonly DbContextOptions<AppDbContext> _optionen;

        public Factory(DbContextOptions<AppDbContext> optionen) => _optionen = optionen;

        public AppDbContext CreateDbContext() => new(_optionen);
    }

    /// <summary>Lässt alle Teilnehmer erst weiter, wenn alle angekommen sind; danach ist sie offen.</summary>
    private sealed class Startschranke
    {
        private readonly int _teilnehmer;
        private readonly TaskCompletionSource _offen = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _angekommen;

        public Startschranke(int teilnehmer) => _teilnehmer = teilnehmer;

        public Task AnkommenAsync(CancellationToken ct)
        {
            if (Interlocked.Increment(ref _angekommen) >= _teilnehmer)
            {
                _offen.TrySetResult();
            }

            // Kein festes Warten: nur eine Obergrenze, damit ein Fehler den Testlauf nicht blockiert.
            return _offen.Task.WaitAsync(TimeSpan.FromSeconds(30), ct);
        }
    }

    private sealed class WarteVorDemErstenSpeichern : SaveChangesInterceptor
    {
        private readonly Startschranke _schranke;

        public WarteVorDemErstenSpeichern(Startschranke schranke) => _schranke = schranke;

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            await _schranke.AnkommenAsync(cancellationToken);
            return result;
        }
    }
}
