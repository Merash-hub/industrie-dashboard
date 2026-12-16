using IndustrieDashboard.Core.Models;

namespace IndustrieDashboard.Core.Interfaces;

/// <summary>
/// Liest Maschinendaten und die Live-Kurve für die ANZEIGE und prüft dabei die
/// Leserechte des aktuellen Benutzers. Die Überwachung selbst
/// (<see cref="IMaschinenDatenQuelle"/>, <see cref="IVerlaufsDienst"/>) läuft
/// anwendungsweit und unabhängig davon weiter; Module lesen aber nur über
/// diese Schnittstelle.
///
/// Verweigerte Lesezugriffe werfen <see cref="Exceptions.NichtBerechtigtException"/>
/// und schreiben einen Audit-Eintrag <see cref="Enums.AuditKategorie.ZugriffVerweigert"/>.
/// Die Live-Ereignisse werden ohne Berechtigung still nicht weitergegeben
/// (kein Audit-Eintrag pro Aktualisierungs-Takt).
///
/// Vorbereitet: <see cref="Enums.Berechtigung.AuswertungAnsehen"/> ist für echte
/// Auswertungen reserviert (Schichtberichte, Mittelwerte über Zeiträume, Export;
/// Spezifikation D5). Solche Methoden prüfen im Dienst über den
/// LesezugriffPruefer (Bereich "Auswertung") genau dieses Recht und brauchen einen
/// Eintrag in der Rechte-Testmatrix. Bis es sie gibt, prüft niemand dieses Recht.
/// </summary>
public interface IMaschinenAnzeigeDienst
{
    /// <summary>Braucht <see cref="Enums.Berechtigung.MaschinenAnsehen"/>.</summary>
    Task<IReadOnlyList<Maschine>> GetMaschinenAsync(CancellationToken ct = default);

    /// <summary>Live-Kurve der Durchschnittsauslastung (Arbeitsspeicher, Teil B). Braucht <see cref="Enums.Berechtigung.MaschinenAnsehen"/>.</summary>
    Task<IReadOnlyList<Anzeigepunkt>> GetAuslastungsVerlaufAsync(CancellationToken ct = default);

    /// <summary>Neuer Live-Wert; nur ausgelöst, solange der aktuelle Benutzer <see cref="Enums.Berechtigung.MaschinenAnsehen"/> hat.</summary>
    event EventHandler<MaschinenwertAktualisiertEventArgs>? WertAktualisiert;

    /// <summary>Neuer Verlaufspunkt; nur ausgelöst, solange der aktuelle Benutzer <see cref="Enums.Berechtigung.MaschinenAnsehen"/> hat.</summary>
    event EventHandler? VerlaufAktualisiert;
}
