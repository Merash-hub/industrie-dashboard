using IndustrieDashboard.Core.Enums;
using IndustrieDashboard.Core.Exceptions;
using IndustrieDashboard.Core.Interfaces;
using IndustrieDashboard.Core.Models;
using IndustrieDashboard.Core.Regeln;
using IndustrieDashboard.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace IndustrieDashboard.Infrastructure.Services;

/// <summary>
/// Referenzimplementierung des Vier-Augen-Prinzips und des Zeugenpfads
/// (Spezifikation A6). Wer handelt, kommt ausschließlich aus dem injizierten
/// <see cref="IBenutzerKontext"/> - der Dienst vertraut dabei nie einem von
/// außen übergebenen Namen, sonst ließe sich die Prüfung über die Oberfläche
/// umgehen ("Zero Trust: explizit prüfen"). Jede Zustandsänderung und jede
/// Verweigerung landet in derselben Transaktion wie der zugehörige
/// Audit-Eintrag: Anforderung und Audit-Eintrag werden über denselben
/// <see cref="AppDbContext"/> verfolgt und mit einem gemeinsamen
/// <c>SaveChangesAsync</c> gespeichert, was EF Core intern bereits atomar in
/// einer Transaktion ausführt.
///
/// Reihenfolge in jeder Methode: Zuerst die Berechtigung prüfen, dann die
/// Eingaben (Textlänge, maxAnzahl), erst danach die Anforderung per Id laden.
/// So erfährt eine Person ohne Berechtigung weder, ob eine Anforderungsnummer
/// existiert, noch etwas über die Eingaberegeln (Härtung). Erlaubte
/// Statusübergänge stehen als Positivliste in <see cref="KontrolleingriffUebergaenge"/>.
/// </summary>
public class KontrolleingriffService : IKontrolleingriffService
{
    private static readonly TimeSpan StandardZeugenBestaetigungGueltigkeit = TimeSpan.FromMinutes(15);

    /// <summary>Lesen der Anforderungen: mindestens eines dieser Rechte.</summary>
    private static readonly Berechtigung[] LeseBerechtigungen =
    {
        Berechtigung.KontrolleingriffAnfordern,
        Berechtigung.KontrolleingriffFreigeben,
        Berechtigung.KontrolleingriffAblehnen,
        Berechtigung.KontrolleingriffAlsZeugeBestaetigen
    };

    /// <summary>Härtung: Freitext-Felder werden abgelehnt, nicht abgeschnitten, wenn sie das überschreiten.</summary>
    private const int MaxLaengeText = 500;

    /// <summary>Härtung: Der Pflichtgrund für die Freigabe mit Zeuge muss inhaltlich sein, nicht nur nicht-leer.</summary>
    private const int MindestlaengeAusnahmeGrund = 5;

    private readonly IDbContextFactory<AppDbContext> _dbContextFactory;
    private readonly IBenutzerKontext _benutzerKontext;
    private readonly LesezugriffPruefer _lesezugriffPruefer;
    private readonly IMaschinenDatenQuelle _maschinenDatenQuelle;
    private readonly TimeProvider _zeit;
    private readonly ILogger<KontrolleingriffService> _logger;
    private readonly TimeSpan _zeugenBestaetigungGueltigkeit;

    public KontrolleingriffService(
        IDbContextFactory<AppDbContext> dbContextFactory,
        IBenutzerKontext benutzerKontext,
        LesezugriffPruefer lesezugriffPruefer,
        IMaschinenDatenQuelle maschinenDatenQuelle,
        TimeProvider zeit,
        ILogger<KontrolleingriffService> logger,
        TimeSpan? zeugenBestaetigungGueltigkeit = null)
    {
        _dbContextFactory = dbContextFactory;
        _benutzerKontext = benutzerKontext;
        _lesezugriffPruefer = lesezugriffPruefer;
        _maschinenDatenQuelle = maschinenDatenQuelle;
        _zeit = zeit;
        _logger = logger;
        _zeugenBestaetigungGueltigkeit = zeugenBestaetigungGueltigkeit ?? StandardZeugenBestaetigungGueltigkeit;
    }

    private DateTime JetztUtc => _zeit.GetUtcNow().UtcDateTime;

    public async Task<KontrolleingriffAnforderung> AnfordernAsync(int maschineId, string beschreibung, CancellationToken ct = default)
    {
        await using var db = await _dbContextFactory.CreateDbContextAsync(ct);
        var aktueller = _benutzerKontext.AktuellerBenutzer;
        var zielobjekt = $"Maschine #{maschineId}";

        if (!_benutzerKontext.HatBerechtigung(Berechtigung.KontrolleingriffAnfordern))
        {
            throw await VerweigereAsync(db, "Kontrolleingriff angefordert", zielobjekt,
                "Keine Berechtigung, einen Kontrolleingriff anzufordern.",
                grund => new NichtBerechtigtException(grund), ct);
        }

        PruefeLaenge(beschreibung, nameof(beschreibung), "Die Beschreibung");

        var jetzt = JetztUtc;
        var anforderung = new KontrolleingriffAnforderung
        {
            MaschineId = maschineId,
            Beschreibung = beschreibung,
            AngefordertVon = aktueller.Anzeigename,
            AngefordertVonKennung = aktueller.Kennung.Wert,
            AngefordertAm = jetzt,
            Status = KontrolleingriffStatus.Angefordert
        };

        db.KontrolleingriffAnforderungen.Add(anforderung);
        db.AuditLogEintraege.Add(new AuditLogEintrag
        {
            Zeitstempel = jetzt,
            Benutzer = aktueller.Anzeigename,
            BenutzerKennung = aktueller.Kennung.Wert,
            Kategorie = AuditKategorie.Kontrolleingriff,
            Aktion = "Kontrolleingriff angefordert",
            Zielobjekt = zielobjekt,
            NeuerWert = beschreibung
        });
        // Anlegen ist ein reines INSERT: kein bestehender Concurrency-Token,
        // an dem ein Konflikt auftreten könnte.
        await db.SaveChangesAsync(ct);

        return anforderung;
    }

    public async Task<KontrolleingriffAnforderung> FreigebenAsync(int anforderungId, CancellationToken ct = default)
    {
        const string aktion = "Kontrolleingriff freigegeben";
        await using var db = await _dbContextFactory.CreateDbContextAsync(ct);
        var aktueller = _benutzerKontext.AktuellerBenutzer;

        if (!_benutzerKontext.HatBerechtigung(Berechtigung.KontrolleingriffFreigeben))
        {
            throw await VerweigereAsync(db, aktion, $"Anforderung #{anforderungId}",
                "Keine Berechtigung zum Freigeben (nur Instandhaltung).",
                grund => new NichtBerechtigtException(grund), ct);
        }

        var anforderung = await LadeAsync(db, anforderungId, ct);
        var zielobjekt = $"Maschine #{anforderung.MaschineId}";
        var istSelbstfreigabe = IstEigene(anforderung, aktueller);
        var art = istSelbstfreigabe ? KontrolleingriffAktion.Selbstfreigabe : KontrolleingriffAktion.Fremdfreigabe;

        if (!KontrolleingriffUebergaenge.IstErlaubt(art, anforderung.Status))
        {
            if (istSelbstfreigabe && anforderung.Status is KontrolleingriffStatus.Angefordert or KontrolleingriffStatus.ZeugeAngefragt)
            {
                // Zeugenpfad (A6): Selbstfreigabe erst nach Zeugenbestätigung.
                throw await VerweigereAsync(db, aktion, zielobjekt,
                    "Vier-Augen-Prinzip verletzt: Selbstfreigabe ist nur nach Zeugenbestätigung möglich (siehe 'Freigabe mit Zeuge').",
                    grund => new VierAugenVerletzungException(grund), ct);
            }

            var hinweis = istSelbstfreigabe
                ? "Selbstfreigabe ist nur im Status 'ZeugeBestaetigt' möglich."
                : "Die Anforderung ist bereits abgeschlossen.";
            throw await VerweigereAsync(db, aktion, zielobjekt,
                $"Anforderung #{anforderungId} kann im Status {anforderung.Status} nicht freigegeben werden. {hinweis}",
                grund => new InvalidOperationException(grund), ct);
        }

        if (istSelbstfreigabe
            && (anforderung.ZeugeBestaetigtAm is null
                || JetztUtc - anforderung.ZeugeBestaetigtAm.Value > _zeugenBestaetigungGueltigkeit))
        {
            throw await VerweigereAsync(db, aktion, zielobjekt,
                "Die Zeugenbestätigung ist abgelaufen; die Selbstfreigabe muss erneut mit Zeuge angefordert werden.",
                grund => new VierAugenVerletzungException(grund), ct);
        }

        var vorherigerStatus = anforderung.Status;
        var jetzt = JetztUtc;
        anforderung.Status = KontrolleingriffStatus.Freigegeben;
        anforderung.FreigegebenVon = aktueller.Anzeigename;
        anforderung.FreigegebenVonKennung = aktueller.Kennung.Wert;
        anforderung.FreigegebenAm = jetzt;

        if (istSelbstfreigabe)
        {
            db.AuditLogEintraege.Add(new AuditLogEintrag
            {
                Zeitstempel = jetzt,
                Benutzer = aktueller.Anzeigename,
                BenutzerKennung = aktueller.Kennung.Wert,
                Kategorie = AuditKategorie.FreigabeMitZeuge,
                Aktion = "Kontrolleingriff freigegeben (Zeugenpfad, Alleinbesetzung)",
                Zielobjekt = zielobjekt,
                AlterWert = vorherigerStatus.ToString(),
                NeuerWert =
                    $"Freigegeben. AngefordertVonKennung={anforderung.AngefordertVonKennung}; " +
                    $"FreigegebenVonKennung={anforderung.FreigegebenVonKennung}; ZeugeKennung={anforderung.ZeugeKennung}",
                Begruendung = anforderung.AusnahmeGrund,
                GegengezeichnetVon = $"Zeuge: {anforderung.ZeugeAnzeigename} ({anforderung.ZeugeKennung})"
            });
        }
        else
        {
            // Fremdfreigabe ist auch während des Zeugenpfads zulässig (z. B. die
            // nächste Schicht gibt frei). Der Zeugenpfad ist damit erledigt; eine
            // spätere Zeugenbestätigung wird verweigert (Status ist dann Endzustand).
            var erledigtZeugenpfad = vorherigerStatus is KontrolleingriffStatus.ZeugeAngefragt
                or KontrolleingriffStatus.ZeugeBestaetigt;
            db.AuditLogEintraege.Add(new AuditLogEintrag
            {
                Zeitstempel = jetzt,
                Benutzer = aktueller.Anzeigename,
                BenutzerKennung = aktueller.Kennung.Wert,
                Kategorie = AuditKategorie.Kontrolleingriff,
                Aktion = aktion,
                Zielobjekt = zielobjekt,
                AlterWert = vorherigerStatus.ToString(),
                NeuerWert = erledigtZeugenpfad
                    ? "Freigegeben durch andere Person; Zeugenpfad damit erledigt"
                    : "Freigegeben",
                GegengezeichnetVon = aktueller.Anzeigename
            });
        }

        return await SpeichereMitGleichzeitigkeitsschutzAsync(db, anforderung, aktion, zielobjekt, ct);
    }

    public async Task<KontrolleingriffAnforderung> AblehnenAsync(int anforderungId, string? begruendung, CancellationToken ct = default)
    {
        const string aktion = "Kontrolleingriff abgelehnt";
        await using var db = await _dbContextFactory.CreateDbContextAsync(ct);
        var aktueller = _benutzerKontext.AktuellerBenutzer;

        if (!_benutzerKontext.HatBerechtigung(Berechtigung.KontrolleingriffAblehnen))
        {
            throw await VerweigereAsync(db, aktion, $"Anforderung #{anforderungId}",
                "Keine Berechtigung zum Ablehnen (nur Instandhaltung).",
                grund => new NichtBerechtigtException(grund), ct);
        }

        PruefeLaenge(begruendung, nameof(begruendung), "Die Begründung");

        var anforderung = await LadeAsync(db, anforderungId, ct);
        var zielobjekt = $"Maschine #{anforderung.MaschineId}";

        if (!KontrolleingriffUebergaenge.IstErlaubt(KontrolleingriffAktion.Ablehnen, anforderung.Status))
        {
            throw await VerweigereAsync(db, aktion, zielobjekt,
                $"Anforderung #{anforderungId} kann im Status {anforderung.Status} nicht abgelehnt werden (bereits abgeschlossen).",
                grund => new InvalidOperationException(grund), ct);
        }

        if (IstEigene(anforderung, aktueller))
        {
            throw await VerweigereAsync(db, aktion, zielobjekt,
                "Vier-Augen-Prinzip verletzt: Anfordernde und ablehnende Person müssen unterschiedlich sein.",
                grund => new VierAugenVerletzungException(grund), ct);
        }

        var vorherigerStatus = anforderung.Status;
        anforderung.Status = KontrolleingriffStatus.Abgelehnt;

        db.AuditLogEintraege.Add(new AuditLogEintrag
        {
            Zeitstempel = JetztUtc,
            Benutzer = aktueller.Anzeigename,
            BenutzerKennung = aktueller.Kennung.Wert,
            Kategorie = AuditKategorie.Kontrolleingriff,
            Aktion = aktion,
            Zielobjekt = zielobjekt,
            AlterWert = vorherigerStatus.ToString(),
            NeuerWert = "Abgelehnt",
            Begruendung = begruendung
        });

        return await SpeichereMitGleichzeitigkeitsschutzAsync(db, anforderung, aktion, zielobjekt, ct);
    }

    public async Task<KontrolleingriffAnforderung> ZurueckziehenAsync(int anforderungId, CancellationToken ct = default)
    {
        const string aktion = "Kontrolleingriff zurückgezogen";
        await using var db = await _dbContextFactory.CreateDbContextAsync(ct);
        var aktueller = _benutzerKontext.AktuellerBenutzer;

        if (!_benutzerKontext.HatBerechtigung(Berechtigung.KontrolleingriffAnfordern))
        {
            throw await VerweigereAsync(db, aktion, $"Anforderung #{anforderungId}",
                "Keine Berechtigung, einen Kontrolleingriff anzufordern bzw. zurückzuziehen.",
                grund => new NichtBerechtigtException(grund), ct);
        }

        var anforderung = await LadeAsync(db, anforderungId, ct);
        var zielobjekt = $"Maschine #{anforderung.MaschineId}";

        // Bewusst keine Vier-Augen-Prüfung: Zurückziehen ist die Rücknahme der
        // eigenen, noch nicht entschiedenen Anforderung, kein Freigeben/Ablehnen.
        if (!IstEigene(anforderung, aktueller))
        {
            throw await VerweigereAsync(db, aktion, zielobjekt,
                "Nur die anfordernde Person selbst darf ihre eigene Anforderung zurückziehen.",
                grund => new NichtBerechtigtException(grund), ct);
        }

        if (!KontrolleingriffUebergaenge.IstErlaubt(KontrolleingriffAktion.Zurueckziehen, anforderung.Status))
        {
            throw await VerweigereAsync(db, aktion, zielobjekt,
                $"Anforderung #{anforderungId} ist nicht mehr offen (Status {anforderung.Status}) und kann nicht mehr zurückgezogen werden.",
                grund => new InvalidOperationException(grund), ct);
        }

        var vorherigerStatus = anforderung.Status;
        anforderung.Status = KontrolleingriffStatus.Zurueckgezogen;

        db.AuditLogEintraege.Add(new AuditLogEintrag
        {
            Zeitstempel = JetztUtc,
            Benutzer = aktueller.Anzeigename,
            BenutzerKennung = aktueller.Kennung.Wert,
            Kategorie = AuditKategorie.Kontrolleingriff,
            Aktion = aktion,
            Zielobjekt = zielobjekt,
            AlterWert = vorherigerStatus.ToString(),
            NeuerWert = "Zurückgezogen"
        });

        return await SpeichereMitGleichzeitigkeitsschutzAsync(db, anforderung, aktion, zielobjekt, ct);
    }

    public async Task<KontrolleingriffAnforderung> FreigabeMitZeugeAnfordernAsync(int anforderungId, string ausnahmeGrund, CancellationToken ct = default)
    {
        const string aktion = "Freigabe mit Zeuge angefordert";
        await using var db = await _dbContextFactory.CreateDbContextAsync(ct);
        var aktueller = _benutzerKontext.AktuellerBenutzer;

        if (!_benutzerKontext.HatBerechtigung(Berechtigung.KontrolleingriffFreigeben))
        {
            throw await VerweigereAsync(db, aktion, $"Anforderung #{anforderungId}",
                "Keine Berechtigung zum Freigeben; nur Instandhaltung darf den Zeugenpfad nutzen.",
                grund => new NichtBerechtigtException(grund), ct);
        }

        var anforderung = await LadeAsync(db, anforderungId, ct);
        var zielobjekt = $"Maschine #{anforderung.MaschineId}";

        if (!IstEigene(anforderung, aktueller))
        {
            throw await VerweigereAsync(db, aktion, zielobjekt,
                "Der Zeugenpfad gilt nur für die Selbstfreigabe der eigenen Anforderung.",
                grund => new VierAugenVerletzungException(grund), ct);
        }

        if (!KontrolleingriffUebergaenge.IstErlaubt(KontrolleingriffAktion.FreigabeMitZeugeAnfordern, anforderung.Status))
        {
            throw await VerweigereAsync(db, aktion, zielobjekt,
                $"Anforderung #{anforderungId} ist nicht mehr im Status 'Angefordert' (aktuell: {anforderung.Status}).",
                grund => new InvalidOperationException(grund), ct);
        }

        // Pflichtgrund-Prüfungen bewusst alle als VierAugenVerletzung: Sie
        // gehören zusammen zur Integrität des Zeugenpfads (ein Grund muss da
        // UND inhaltlich UND nicht überlang sein), nicht zu allgemeiner
        // Eingabevalidierung.
        var getrimmterGrund = ausnahmeGrund?.Trim() ?? string.Empty;

        if (getrimmterGrund.Length < MindestlaengeAusnahmeGrund)
        {
            throw await VerweigereAsync(db, aktion, zielobjekt,
                $"Für die Freigabe mit Zeuge ist ein Grund mit mindestens {MindestlaengeAusnahmeGrund} Zeichen Pflicht (z. B. 'Alleinbesetzung').",
                grund => new VierAugenVerletzungException(grund), ct);
        }

        if (getrimmterGrund.Length > MaxLaengeText)
        {
            throw await VerweigereAsync(db, aktion, zielobjekt,
                $"Der Grund für die Freigabe mit Zeuge darf höchstens {MaxLaengeText} Zeichen lang sein.",
                grund => new VierAugenVerletzungException(grund), ct);
        }

        anforderung.Status = KontrolleingriffStatus.ZeugeAngefragt;
        anforderung.AusnahmeGrund = getrimmterGrund;

        db.AuditLogEintraege.Add(new AuditLogEintrag
        {
            Zeitstempel = JetztUtc,
            Benutzer = aktueller.Anzeigename,
            BenutzerKennung = aktueller.Kennung.Wert,
            Kategorie = AuditKategorie.Kontrolleingriff,
            Aktion = aktion,
            Zielobjekt = zielobjekt,
            Begruendung = getrimmterGrund
        });

        return await SpeichereMitGleichzeitigkeitsschutzAsync(db, anforderung, aktion, zielobjekt, ct);
    }

    public async Task<KontrolleingriffAnforderung> AlsZeugeBestaetigenAsync(int anforderungId, CancellationToken ct = default)
    {
        const string aktion = "Als Zeuge bestätigt";
        await using var db = await _dbContextFactory.CreateDbContextAsync(ct);
        var aktueller = _benutzerKontext.AktuellerBenutzer;

        if (!_benutzerKontext.HatBerechtigung(Berechtigung.KontrolleingriffAlsZeugeBestaetigen))
        {
            throw await VerweigereAsync(db, aktion, $"Anforderung #{anforderungId}",
                "Keine Berechtigung, als Zeuge zu bestätigen (nur Schichtleitung).",
                grund => new NichtBerechtigtException(grund), ct);
        }

        var anforderung = await LadeAsync(db, anforderungId, ct);
        var zielobjekt = $"Maschine #{anforderung.MaschineId}";

        if (!KontrolleingriffUebergaenge.IstErlaubt(KontrolleingriffAktion.AlsZeugeBestaetigen, anforderung.Status))
        {
            var zusatz = anforderung.Status == KontrolleingriffStatus.Freigegeben
                ? " Die Anforderung wurde bereits durch eine andere Person freigegeben; eine Zeugenbestätigung ist nicht mehr nötig."
                : string.Empty;
            throw await VerweigereAsync(db, aktion, zielobjekt,
                $"Keine offene Zeugenanfrage (aktueller Status: {anforderung.Status}).{zusatz}",
                grund => new InvalidOperationException(grund), ct);
        }

        if (IstEigene(anforderung, aktueller))
        {
            throw await VerweigereAsync(db, aktion, zielobjekt,
                "Der Zeuge muss eine andere Person sein als die anfordernde und freigebende Person.",
                grund => new VierAugenVerletzungException(grund), ct);
        }

        var jetzt = JetztUtc;
        anforderung.Status = KontrolleingriffStatus.ZeugeBestaetigt;
        anforderung.ZeugeKennung = aktueller.Kennung.Wert;
        anforderung.ZeugeAnzeigename = aktueller.Anzeigename;
        anforderung.ZeugeBestaetigtAm = jetzt;

        db.AuditLogEintraege.Add(new AuditLogEintrag
        {
            Zeitstempel = jetzt,
            Benutzer = aktueller.Anzeigename,
            BenutzerKennung = aktueller.Kennung.Wert,
            Kategorie = AuditKategorie.ZeugeBestaetigt,
            Aktion = aktion,
            Zielobjekt = zielobjekt,
            Begruendung = anforderung.AusnahmeGrund
        });

        return await SpeichereMitGleichzeitigkeitsschutzAsync(db, anforderung, aktion, zielobjekt, ct);
    }

    public async Task<IReadOnlyList<KontrolleingriffAnforderung>> GetOffeneAnforderungenAsync(CancellationToken ct = default)
    {
        await _lesezugriffPruefer.PruefeAsync("Kontrolleingriff-Anforderungen", ct, LeseBerechtigungen);

        await using var db = await _dbContextFactory.CreateDbContextAsync(ct);
        return await db.KontrolleingriffAnforderungen
            .AsNoTracking()
            .Where(a => a.Status == KontrolleingriffStatus.Angefordert
                || a.Status == KontrolleingriffStatus.ZeugeAngefragt
                || a.Status == KontrolleingriffStatus.ZeugeBestaetigt)
            .OrderBy(a => a.AngefordertAm)
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<KontrolleingriffAnforderung>> GetAlleAnforderungenAsync(int maxAnzahl = 100, CancellationToken ct = default)
    {
        await _lesezugriffPruefer.PruefeAsync("Kontrolleingriff-Anforderungen", ct, LeseBerechtigungen);
        Lesegrenzen.PruefeMaxAnzahl(maxAnzahl);

        await using var db = await _dbContextFactory.CreateDbContextAsync(ct);
        return await db.KontrolleingriffAnforderungen
            .AsNoTracking()
            .OrderByDescending(a => a.AngefordertAm)
            .Take(maxAnzahl)
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyDictionary<int, string>> GetMaschinenNamenAsync(CancellationToken ct = default)
    {
        await _lesezugriffPruefer.PruefeAsync("Kontrolleingriff-Anforderungen", ct, LeseBerechtigungen);

        // Nur Id und Name weitergeben, nie Messwerte oder Status (die brauchen MaschinenAnsehen).
        var maschinen = await _maschinenDatenQuelle.GetMaschinenAsync(ct);
        return maschinen
            .GroupBy(m => m.Id)
            .ToDictionary(g => g.Key, g => g.First().Name);
    }

    private static bool IstEigene(KontrolleingriffAnforderung anforderung, Benutzer benutzer) =>
        string.Equals(anforderung.AngefordertVonKennung, benutzer.Kennung.Wert, StringComparison.Ordinal);

    /// <summary>
    /// Lädt die Anforderung erst, NACHDEM die aufrufende Methode die
    /// generische Berechtigung geprüft hat (Härtung): Wer die Berechtigung
    /// nicht hat, bekommt dieselbe Verweigerung unabhängig davon, ob die Id
    /// überhaupt existiert, und kann so nicht über die Fehlermeldung
    /// vorhandene Anforderungsnummern erraten.
    /// </summary>
    private static async Task<KontrolleingriffAnforderung> LadeAsync(AppDbContext db, int anforderungId, CancellationToken ct) =>
        await db.KontrolleingriffAnforderungen.FirstOrDefaultAsync(a => a.Id == anforderungId, ct)
            ?? throw new InvalidOperationException($"Kontrolleingriff-Anforderung #{anforderungId} wurde nicht gefunden.");

    private static void PruefeLaenge(string? wert, string parameterName, string feldbezeichnung)
    {
        if (wert is not null && wert.Length > MaxLaengeText)
        {
            throw new ArgumentException($"{feldbezeichnung} darf höchstens {MaxLaengeText} Zeichen lang sein.", parameterName);
        }
    }

    /// <summary>
    /// Speichert die Änderung und fängt dabei einen Gleichzeitigkeitskonflikt
    /// ab: Hat eine andere Aktion den Status derselben Anforderung zwischen
    /// Laden und Speichern bereits geändert (Status ist Concurrency-Token,
    /// siehe AppDbContext), betrifft das UPDATE null Zeilen und EF Core wirft
    /// <see cref="DbUpdateConcurrencyException"/>. Die Verweigerung wird über
    /// einen frischen Kontext protokolliert, weil <paramref name="db"/> nach
    /// dem fehlgeschlagenen Speichern eine inkonsistente, nicht erneut
    /// speicherbare Änderung verfolgt.
    /// </summary>
    private async Task<KontrolleingriffAnforderung> SpeichereMitGleichzeitigkeitsschutzAsync(
        AppDbContext db,
        KontrolleingriffAnforderung anforderung,
        string aktion,
        string zielobjekt,
        CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
            return anforderung;
        }
        catch (DbUpdateConcurrencyException)
        {
            var grund =
                $"Anforderung #{anforderung.Id} wurde zwischenzeitlich von einer anderen Aktion geändert " +
                "(gleichzeitiger Zugriff); diese Aktion wurde nicht ausgeführt. Bitte neu laden und erneut versuchen.";

            await using var auditDb = await _dbContextFactory.CreateDbContextAsync(ct);
            throw await VerweigereAsync(auditDb, aktion, zielobjekt, grund,
                g => new GleichzeitigkeitskonfliktException(g), ct);
        }
    }

    /// <summary>
    /// Schreibt einen <see cref="AuditKategorie.ZugriffVerweigert"/>-Eintrag
    /// über denselben <paramref name="db"/>-Kontext und speichert ihn sofort,
    /// damit die Verweigerung auch dann sicher protokolliert ist, wenn direkt
    /// danach die zurückgegebene Ausnahme geworfen wird. Scheitert das
    /// Speichern, bleibt die Aktion trotzdem verweigert: Der Fehler geht als
    /// Error ins Log, und statt der fachlichen Ausnahme kommt eine
    /// <see cref="AuditSchreibfehlerException"/> mit verständlicher Meldung.
    /// </summary>
    private async Task<Exception> VerweigereAsync(
        AppDbContext db,
        string aktion,
        string zielobjekt,
        string grund,
        Func<string, Exception> ausnahmeErzeugen,
        CancellationToken ct)
    {
        var aktueller = _benutzerKontext.AktuellerBenutzer;

        try
        {
            db.AuditLogEintraege.Add(new AuditLogEintrag
            {
                Zeitstempel = JetztUtc,
                Benutzer = aktueller.Anzeigename,
                BenutzerKennung = aktueller.Kennung.Wert,
                Kategorie = AuditKategorie.ZugriffVerweigert,
                Aktion = aktion,
                Zielobjekt = zielobjekt,
                Begruendung = grund
            });
            await db.SaveChangesAsync(ct);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex,
                "Verweigerung '{Aktion}' ({Zielobjekt}) von {Kennung} konnte nicht im Audit-Log gespeichert werden. Grund der Verweigerung: {Grund}",
                aktion, zielobjekt, aktueller.Kennung.Wert, grund);
            return new AuditSchreibfehlerException(grund, ex);
        }

        return ausnahmeErzeugen(grund);
    }
}
