using IndustrieDashboard.Core.Enums;
using IndustrieDashboard.Core.Exceptions;
using IndustrieDashboard.Core.Interfaces;
using IndustrieDashboard.Core.Models;
using Microsoft.Extensions.Logging;

namespace IndustrieDashboard.Infrastructure.Services;

/// <summary>
/// Gemeinsame Prüfung für lesende Dienstmethoden (fail closed): Hat der
/// aktuelle Benutzer keine der genannten Berechtigungen, wird ein Audit-Eintrag
/// <see cref="AuditKategorie.ZugriffVerweigert"/> geschrieben und
/// <see cref="NichtBerechtigtException"/> geworfen.
///
/// Gegen ein Fluten des Audit-Logs: Dieselbe Verweigerung (gleiche Kennung,
/// gleicher Bereich) wird höchstens einmal je <see cref="Unterdrueckungsfenster"/>
/// protokolliert. Verweigert wird trotzdem jedes Mal. Normalerweise kommt es
/// gar nicht so weit, weil die Oberfläche ohne Recht nicht liest und die
/// Live-Ereignisse still filtert; das Fenster ist die Absicherung, falls doch
/// (z. B. ein Fehler, der in schneller Folge liest).
///
/// Lässt sich der Verweigerungs-Eintrag nicht schreiben, bleibt der Zugriff
/// verweigert; der Fehler geht als Error ins Log und es kommt
/// <see cref="AuditSchreibfehlerException"/>.
/// </summary>
public sealed class LesezugriffPruefer
{
    public static readonly TimeSpan Unterdrueckungsfenster = TimeSpan.FromMinutes(1);

    private readonly IBenutzerKontext _benutzerKontext;
    private readonly IAuditLogSchreiber _auditLogSchreiber;
    private readonly TimeProvider _zeit;
    private readonly ILogger<LesezugriffPruefer> _logger;
    private readonly object _sperre = new();
    private readonly Dictionary<(string Kennung, string Bereich), DateTimeOffset> _zuletztProtokolliert = new();

    public LesezugriffPruefer(
        IBenutzerKontext benutzerKontext,
        IAuditLogSchreiber auditLogSchreiber,
        TimeProvider zeit,
        ILogger<LesezugriffPruefer> logger)
    {
        _benutzerKontext = benutzerKontext;
        _auditLogSchreiber = auditLogSchreiber;
        _zeit = zeit;
        _logger = logger;
    }

    /// <summary>Erlaubt, wenn der Benutzer mindestens eine der <paramref name="mindestensEine"/> hat.</summary>
    public async Task PruefeAsync(string bereich, CancellationToken ct, params Berechtigung[] mindestensEine)
    {
        if (mindestensEine.Length > 0 && mindestensEine.Any(_benutzerKontext.HatBerechtigung))
        {
            return;
        }

        var benutzer = _benutzerKontext.AktuellerBenutzer;
        var grund = $"Keine Berechtigung zum Lesen ({bereich}); benötigt: {string.Join(" oder ", mindestensEine)}.";
        var jetzt = _zeit.GetUtcNow();
        var schluessel = (benutzer.Kennung.Wert, bereich);

        lock (_sperre)
        {
            if (_zuletztProtokolliert.TryGetValue(schluessel, out var zuletzt) && jetzt - zuletzt < Unterdrueckungsfenster)
            {
                throw new NichtBerechtigtException(grund);
            }
        }

        try
        {
            await _auditLogSchreiber.ProtokolliereAsync(new AuditLogEintrag
            {
                Zeitstempel = jetzt.UtcDateTime,
                Benutzer = benutzer.Anzeigename,
                BenutzerKennung = benutzer.Kennung.Wert,
                Kategorie = AuditKategorie.ZugriffVerweigert,
                Aktion = $"{bereich} lesen",
                Zielobjekt = bereich,
                Begruendung = grund
            }, ct);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex,
                "Verweigerter Lesezugriff ({Bereich}) von {Kennung} konnte nicht im Audit-Log gespeichert werden",
                bereich, benutzer.Kennung.Wert);
            throw new AuditSchreibfehlerException(grund, ex);
        }

        lock (_sperre)
        {
            _zuletztProtokolliert[schluessel] = jetzt;
        }

        throw new NichtBerechtigtException(grund);
    }
}
