using IndustrieDashboard.Core.Enums;
using IndustrieDashboard.Core.Interfaces;
using IndustrieDashboard.Core.Models;
using IndustrieDashboard.Infrastructure.Data;
using IndustrieDashboard.Infrastructure.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IndustrieDashboard.Tests.Hilfen;

/// <summary>
/// Echte Dienste gegen SQLite im Arbeitsspeicher (offen gehaltene Verbindung,
/// echte Migrationen inkl. Audit-Trigger), mit steuerbarem Benutzer und
/// steuerbarer Uhr. Eine Instanz je Test.
/// </summary>
public sealed class DienstUmgebung : IDisposable
{
    private readonly SqliteConnection _verbindung;

    public DienstUmgebung()
    {
        _verbindung = new SqliteConnection("DataSource=:memory:");
        _verbindung.Open();

        Optionen = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(_verbindung).Options;

        using (var initDb = new AppDbContext(Optionen))
        {
            initDb.Database.Migrate();
        }

        DbContextFactory = new TestDbContextFactory(Optionen);
        AuditSchreiber = new AuditLogSchreiber(DbContextFactory);
        LesezugriffPruefer = new LesezugriffPruefer(BenutzerKontext, AuditSchreiber, Uhr, NullLogger<LesezugriffPruefer>.Instance);
        KontrolleingriffService = NeuerKontrolleingriffService();
        AuditLogLeser = new AuditLogLeser(DbContextFactory, LesezugriffPruefer);
        AnzeigeDienst = new MaschinenAnzeigeDienst(DatenQuelle, VerlaufsDienst, BenutzerKontext, LesezugriffPruefer);
    }

    public DbContextOptions<AppDbContext> Optionen { get; }

    public IDbContextFactory<AppDbContext> DbContextFactory { get; }

    public TestBenutzerKontext BenutzerKontext { get; } = new();

    public SteuerbareUhr Uhr { get; } = new();

    public AuditLogSchreiber AuditSchreiber { get; }

    public LesezugriffPruefer LesezugriffPruefer { get; }

    public KontrolleingriffService KontrolleingriffService { get; }

    public AuditLogLeser AuditLogLeser { get; }

    public FakeMaschinenDatenQuelle DatenQuelle { get; } = new();

    public FakeVerlaufsDienst VerlaufsDienst { get; } = new();

    public MaschinenAnzeigeDienst AnzeigeDienst { get; }

    public KontrolleingriffService NeuerKontrolleingriffService(
        IDbContextFactory<AppDbContext>? factory = null,
        IBenutzerKontext? benutzerKontext = null,
        ILogger<KontrolleingriffService>? logger = null) =>
        new(factory ?? DbContextFactory,
            benutzerKontext ?? BenutzerKontext,
            LesezugriffPruefer,
            DatenQuelle,
            Uhr,
            logger ?? NullLogger<KontrolleingriffService>.Instance);

    public void AlsBenutzer(Benutzer benutzer, params Rolle[] rollen) => BenutzerKontext.Setzen(benutzer, rollen);

    public async Task<IReadOnlyList<AuditLogEintrag>> AuditEintraegeAsync()
    {
        await using var db = await DbContextFactory.CreateDbContextAsync();
        return await db.AuditLogEintraege.OrderBy(a => a.Id).ToListAsync();
    }

    /// <summary>Legt eine Anforderung direkt in der Datenbank an (ohne Dienst), z. B. in einem bestimmten Status.</summary>
    public async Task<int> LegeAnforderungAnAsync(Benutzer anfordernd, KontrolleingriffStatus status, Action<KontrolleingriffAnforderung>? anpassen = null)
    {
        var anforderung = new KontrolleingriffAnforderung
        {
            MaschineId = 1,
            Beschreibung = "Testanforderung",
            AngefordertVon = anfordernd.Anzeigename,
            AngefordertVonKennung = anfordernd.Kennung.Wert,
            AngefordertAm = Uhr.GetUtcNow().UtcDateTime,
            Status = status
        };
        anpassen?.Invoke(anforderung);

        await using var db = await DbContextFactory.CreateDbContextAsync();
        db.KontrolleingriffAnforderungen.Add(anforderung);
        await db.SaveChangesAsync();
        return anforderung.Id;
    }

    public async Task<KontrolleingriffStatus> StatusAsync(int anforderungId)
    {
        await using var db = await DbContextFactory.CreateDbContextAsync();
        return (await db.KontrolleingriffAnforderungen.AsNoTracking().SingleAsync(a => a.Id == anforderungId)).Status;
    }

    public void Dispose()
    {
        AnzeigeDienst.Dispose();
        _verbindung.Dispose();
    }

    public sealed class TestDbContextFactory : IDbContextFactory<AppDbContext>
    {
        private readonly DbContextOptions<AppDbContext> _options;

        public TestDbContextFactory(DbContextOptions<AppDbContext> options) => _options = options;

        public AppDbContext CreateDbContext() => new(_options);
    }
}
