using IndustrieDashboard.Core.Models;

namespace IndustrieDashboard.Core.Interfaces;

/// <summary>
/// Schreibt in den Audit-Trail (nur Anlegen, nie Ändern oder Löschen). Bewusst
/// OHNE Rechteprüfung: Protokolliert wird immer, auch für Benutzer ohne Rolle
/// und auch Verweigerungen. Die Anmeldung (<c>WindowsBenutzerKontext</c>,
/// <c>PrototypBenutzerKontext</c>) braucht diese Schnittstelle schon, bevor es
/// einen Benutzerkontext gibt - deshalb ist sie von <see cref="IAuditLogLeser"/>
/// getrennt und hängt selbst nicht von <see cref="IBenutzerKontext"/> ab
/// (sonst entstünde ein Abhängigkeitskreis).
/// </summary>
public interface IAuditLogSchreiber
{
    Task ProtokolliereAsync(AuditLogEintrag eintrag, CancellationToken ct = default);
}
