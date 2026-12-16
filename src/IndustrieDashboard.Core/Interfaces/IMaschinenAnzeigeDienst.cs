using IndustrieDashboard.Core.Models;

namespace IndustrieDashboard.Core.Interfaces;

/// <summary>
/// Liest Maschinendaten und Auswertungen für die ANZEIGE und prüft dabei die
/// Leserechte des aktuellen Benutzers. Die Überwachung selbst
/// (<see cref="IMaschinenDatenQuelle"/>, <see cref="IVerlaufsDienst"/>) läuft
/// anwendungsweit und unabhängig davon weiter; Module lesen aber nur über
/// diese Schnittstelle.
///
/// Verweigerte Lesezugriffe werfen <see cref="Exceptions.NichtBerechtigtException"/>
/// und schreiben einen Audit-Eintrag <see cref="Enums.AuditKategorie.ZugriffVerweigert"/>.
/// Die Live-Ereignisse werden ohne Berechtigung still nicht weitergegeben
/// (kein Audit-Eintrag pro Aktualisierungs-Takt).
/// </summary>
public interface IMaschinenAnzeigeDienst
{
    /// <summary>Braucht <see cref="Enums.Berechtigung.MaschinenAnsehen"/>.</summary>
    Task<IReadOnlyList<Maschine>> GetMaschinenAsync(CancellationToken ct = default);

    /// <summary>Verlauf der Durchschnittsauslastung. Braucht <see cref="Enums.Berechtigung.AuswertungAnsehen"/>.</summary>
    Task<IReadOnlyList<Anzeigepunkt>> GetAuslastungsVerlaufAsync(CancellationToken ct = default);

    /// <summary>Neuer Live-Wert; nur ausgelöst, solange der aktuelle Benutzer <see cref="Enums.Berechtigung.MaschinenAnsehen"/> hat.</summary>
    event EventHandler<MaschinenwertAktualisiertEventArgs>? WertAktualisiert;

    /// <summary>Neuer Verlaufspunkt; nur ausgelöst, solange der aktuelle Benutzer <see cref="Enums.Berechtigung.AuswertungAnsehen"/> hat.</summary>
    event EventHandler? VerlaufAktualisiert;
}
