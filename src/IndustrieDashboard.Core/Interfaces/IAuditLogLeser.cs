using IndustrieDashboard.Core.Models;

namespace IndustrieDashboard.Core.Interfaces;

/// <summary>
/// Liest den Audit-Trail. Nur mit der Berechtigung
/// <see cref="Enums.Berechtigung.AuditLogLesen"/>; sonst Verweigerung mit
/// Audit-Eintrag <see cref="Enums.AuditKategorie.ZugriffVerweigert"/> und
/// <see cref="Exceptions.NichtBerechtigtException"/> (fail closed).
/// </summary>
public interface IAuditLogLeser
{
    /// <summary>Neueste Einträge zuerst. <paramref name="maxAnzahl"/> muss zwischen 1 und 500 liegen.</summary>
    Task<IReadOnlyList<AuditLogEintrag>> GetEintraegeAsync(int maxAnzahl = 200, CancellationToken ct = default);
}
