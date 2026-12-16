using System.Security.Principal;
using IndustrieDashboard.Core.Autorisierung;
using IndustrieDashboard.Core.Enums;
using IndustrieDashboard.Core.Interfaces;
using IndustrieDashboard.Core.Models;
using Microsoft.Extensions.Logging;

namespace IndustrieDashboard.Identity.Windows;

/// <summary>
/// Windows-Anbieter von <see cref="IBenutzerKontext"/> (Spezifikation A7):
/// Kennung ist die SID der aktuellen Windows-Anmeldung, Anzeigename das
/// Format <c>DOMAENE\benutzer</c>. Rollen werden einmal bei der Erzeugung aus
/// den konfigurierten Gruppen ermittelt (<see cref="IGruppenPruefer"/>) und
/// bleiben für die Lebensdauer der Instanz fest - Änderungen an der
/// Gruppenmitgliedschaft wirken erst nach einem Neustart der Anwendung.
/// Deshalb wechselt der Benutzer hier nie zur Laufzeit: <see cref="BenutzerGewechselt"/>
/// wird nie ausgelöst.
///
/// Braucht zum Protokollieren der Anmeldung nur <see cref="IAuditLogSchreiber"/>
/// (ohne Rechteprüfung) - nicht den Leser, der selbst vom Benutzerkontext abhängt.
/// </summary>
public sealed class WindowsBenutzerKontext : IBenutzerKontext
{
    public Benutzer AktuellerBenutzer { get; }

    public IReadOnlySet<Rolle> Rollen { get; }

    /// <summary>
    /// Je konfigurierter Rolle, ob die Gruppe aufgelöst und die Rolle vergeben
    /// wurde - Grundlage sowohl für den Anmeldung-Audit-Eintrag als auch für
    /// einen Hinweis in der Kopfzeile, falls gar keine Rolle vergeben wurde.
    /// </summary>
    public IReadOnlyList<RollenErmittlungsDetail> Rollenermittlung { get; }

    /// <summary>
    /// Mindestens eine konfigurierte Gruppe ließ sich nicht auflösen (oder war
    /// zu breit). Dann fehlt dem Benutzer womöglich eine Rolle, die er haben
    /// sollte - anders als "keine Rolle", wo alles fehlerfrei geprüft wurde.
    /// </summary>
    public bool RollenermittlungFehlerhaft => Rollenermittlung.Any(d => d.IstAufloesungsfehler);

    public event EventHandler? BenutzerGewechselt
    {
        add { }
        remove { }
    }

    public WindowsBenutzerKontext(
        Benutzer aktuellerBenutzer,
        IGruppenPruefer gruppenPruefer,
        RollenGruppenOptions rollenGruppen,
        IAuditLogSchreiber auditLogSchreiber,
        ILogger<WindowsBenutzerKontext> logger)
    {
        AktuellerBenutzer = aktuellerBenutzer;
        Rollenermittlung = ErmittleRollenDetails(gruppenPruefer, rollenGruppen, logger);
        Rollen = Rollenermittlung.Where(d => d.Vergeben).Select(d => d.Rolle).ToHashSet();

        ProtokolliereAnmeldungAsync(auditLogSchreiber).GetAwaiter().GetResult();
    }

    public bool HatBerechtigung(Berechtigung berechtigung) => RollenBerechtigungen.Hat(Rollen, berechtigung);

    /// <summary>
    /// Baut den Kontext für die aktuelle Windows-Anmeldung
    /// (<see cref="WindowsIdentity.GetCurrent"/>): einziger Berührungspunkt
    /// mit der echten Windows-API in diesem Typ. Rollen werden noch
    /// innerhalb dieser Methode (und damit vor dem Entsorgen der Identität)
    /// vollständig ermittelt - der Rest des Typs arbeitet nur noch mit der
    /// bereits extrahierten <see cref="Benutzer"/>-Kennung und ist dadurch
    /// ohne echte Windows-Anmeldung testbar.
    /// </summary>
    public static WindowsBenutzerKontext AusAktuellerAnmeldung(
        RollenGruppenOptions rollenGruppen,
        IAuditLogSchreiber auditLogSchreiber,
        ILogger<WindowsBenutzerKontext> logger)
    {
        using var identity = WindowsIdentity.GetCurrent();
        var sid = identity.User?.Value
            ?? throw new InvalidOperationException("Die SID der aktuellen Windows-Anmeldung konnte nicht ermittelt werden.");

        var benutzer = new Benutzer(new BenutzerKennung(sid), identity.Name);
        var gruppenPruefer = new WindowsGruppenPruefer(identity);
        return new WindowsBenutzerKontext(benutzer, gruppenPruefer, rollenGruppen, auditLogSchreiber, logger);
    }

    /// <summary>
    /// Ob ein Gruppenname qualifiziert ist (<c>DOMÄNE\Gruppe</c> bzw.
    /// <c>RECHNER\Gruppe</c>). Nur qualifizierte Namen sind eindeutig.
    /// </summary>
    public static bool IstQualifiziert(string gruppenname)
    {
        var trenner = gruppenname.IndexOf('\\');
        return trenner > 0 && trenner < gruppenname.Length - 1;
    }

    private static IReadOnlyList<RollenErmittlungsDetail> ErmittleRollenDetails(
        IGruppenPruefer gruppenPruefer, RollenGruppenOptions rollenGruppen, ILogger logger)
    {
        var details = new List<RollenErmittlungsDetail>();

        foreach (var (rolle, gruppenname) in rollenGruppen.AlleZuordnungen())
        {
            if (string.IsNullOrWhiteSpace(gruppenname))
            {
                details.Add(new RollenErmittlungsDetail(rolle, null, false, "Keine Gruppe konfiguriert"));
                continue;
            }

            if (!IstQualifiziert(gruppenname))
            {
                // Nicht verboten (bestehende Installationen laufen weiter), aber
                // mehrdeutig: Windows sucht den Namen selbst, eine gleichnamige
                // Gruppe an anderer Stelle könnte gemeint sein.
                logger.LogWarning(
                    "Windows-Gruppe '{Gruppenname}' für Rolle {Rolle} ist nicht qualifiziert. Empfohlen: 'DOMÄNE\\Gruppe' bzw. 'RECHNER\\Gruppe', damit der Name eindeutig ist.",
                    gruppenname, rolle);
            }

            var ergebnis = gruppenPruefer.Pruefe(gruppenname);

            if (ergebnis.IstMitglied)
            {
                details.Add(new RollenErmittlungsDetail(rolle, gruppenname, true, null, ergebnis.GruppenSid));
            }
            else if (ergebnis.Aufloesungsfehler is not null)
            {
                // Fail closed: Eine nicht aufloesbare (oder zu breite) Gruppe
                // vergibt die Rolle nicht, sie wird nur protokolliert -
                // niemals "im Zweifel erlauben".
                logger.LogWarning(
                    "Windows-Gruppe '{Gruppenname}' für Rolle {Rolle} konnte nicht aufgelöst werden ({Grund}); die Rolle wird nicht vergeben.",
                    gruppenname, rolle, ergebnis.Aufloesungsfehler);
                details.Add(new RollenErmittlungsDetail(rolle, gruppenname, false, ergebnis.Aufloesungsfehler, ergebnis.GruppenSid, IstAufloesungsfehler: true));
            }
            else
            {
                details.Add(new RollenErmittlungsDetail(rolle, gruppenname, false, "Keine Mitgliedschaft", ergebnis.GruppenSid));
            }
        }

        return details;
    }

    /// <summary>
    /// Schreibt einen Audit-Eintrag der Kategorie <see cref="AuditKategorie.Anmeldung"/>
    /// mit Kennung, Anzeigename, vergebenen Rollen und je Rolle dem konfigurierten
    /// Gruppennamen, der aufgelösten Gruppen-SID und dem Auflösungsergebnis. Die
    /// SID macht nachvollziehbar, wenn ein Gruppenname in der Konfiguration auf
    /// eine andere Gruppe umgeleitet wurde.
    /// </summary>
    private async Task ProtokolliereAnmeldungAsync(IAuditLogSchreiber auditLogSchreiber)
    {
        var vergebeneRollen = Rollenermittlung.Where(d => d.Vergeben).Select(d => d.Rolle.ToString()).ToList();

        var zeilen = Rollenermittlung.Select(d => d.Gruppenname is null
            ? $"{d.Rolle}: keine Gruppe konfiguriert"
            : $"{d.Rolle}: Gruppe '{d.Gruppenname}' (SID {d.GruppenSid ?? "nicht aufgelöst"}) - " +
              (d.Vergeben ? "Rolle vergeben" : $"NICHT vergeben ({d.Grund})"));

        await auditLogSchreiber.ProtokolliereAsync(new AuditLogEintrag
        {
            Benutzer = AktuellerBenutzer.Anzeigename,
            BenutzerKennung = AktuellerBenutzer.Kennung.Wert,
            Kategorie = AuditKategorie.Anmeldung,
            Aktion = "Windows-Anmeldung",
            Zielobjekt = "Rollenermittlung",
            NeuerWert = vergebeneRollen.Count > 0 ? string.Join(", ", vergebeneRollen) : "Keine Rolle zugewiesen",
            Begruendung = string.Join("; ", zeilen)
        });
    }
}

/// <summary>
/// Ergebnis der Rollenermittlung für eine einzelne Rolle (siehe <see cref="WindowsBenutzerKontext.Rollenermittlung"/>).
/// <see cref="IstAufloesungsfehler"/> unterscheidet "Gruppe nicht auflösbar/zu breit" von "kein Mitglied".
/// </summary>
public sealed record RollenErmittlungsDetail(
    Rolle Rolle,
    string? Gruppenname,
    bool Vergeben,
    string? Grund,
    string? GruppenSid = null,
    bool IstAufloesungsfehler = false);
