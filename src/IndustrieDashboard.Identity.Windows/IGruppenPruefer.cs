namespace IndustrieDashboard.Identity.Windows;

/// <summary>
/// Prüft Mitgliedschaft in einer (lokalen oder Domänen-)Windows-Gruppe für
/// genau eine Identität, hinter einer austauschbaren Schnittstelle, damit
/// <see cref="WindowsBenutzerKontext"/> ohne echte Windows-Gruppen getestet
/// werden kann (Spezifikation A7/A11).
/// </summary>
public interface IGruppenPruefer
{
    /// <summary>
    /// Prüft, ob die Identität Mitglied der Gruppe <paramref name="gruppenname"/>
    /// ist. Lässt sich die Gruppe nicht zu einer SID auflösen (z. B. Schreibfehler
    /// in der Konfiguration, Gruppe existiert nicht) oder ist sie zu breit, ist
    /// <see cref="GruppenPruefErgebnis.IstMitglied"/> <c>false</c> und
    /// <see cref="GruppenPruefErgebnis.Aufloesungsfehler"/> enthält die
    /// Begründung - niemals "im Zweifel erlauben" (Spezifikation A7).
    /// </summary>
    GruppenPruefErgebnis Pruefe(string gruppenname);
}

/// <summary>
/// Ergebnis einer Gruppenprüfung. <see cref="GruppenSid"/> ist die aufgelöste
/// SID der Gruppe (auch bei fehlender Mitgliedschaft, damit im Anmelde-Audit
/// nachvollziehbar ist, auf welche Gruppe ein Name tatsächlich zeigt).
/// </summary>
public sealed record GruppenPruefErgebnis(bool IstMitglied, string? GruppenSid, string? Aufloesungsfehler)
{
    public static GruppenPruefErgebnis Fehler(string grund, string? gruppenSid = null) => new(false, gruppenSid, grund);
}
