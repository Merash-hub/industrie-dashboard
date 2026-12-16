using IndustrieDashboard.Core.Enums;
using IndustrieDashboard.Core.Interfaces;
using IndustrieDashboard.Core.Models;
using IndustrieDashboard.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace IndustrieDashboard.Infrastructure.Services;

/// <summary>
/// Liest den Audit-Trail nur mit <see cref="Berechtigung.AuditLogLesen"/>
/// (fail closed). Reihenfolge: zuerst Berechtigung, dann Eingaben prüfen.
/// </summary>
public class AuditLogLeser : IAuditLogLeser
{
    private readonly IDbContextFactory<AppDbContext> _dbContextFactory;
    private readonly LesezugriffPruefer _lesezugriffPruefer;

    public AuditLogLeser(IDbContextFactory<AppDbContext> dbContextFactory, LesezugriffPruefer lesezugriffPruefer)
    {
        _dbContextFactory = dbContextFactory;
        _lesezugriffPruefer = lesezugriffPruefer;
    }

    public async Task<IReadOnlyList<AuditLogEintrag>> GetEintraegeAsync(int maxAnzahl = 200, CancellationToken ct = default)
    {
        await _lesezugriffPruefer.PruefeAsync("Audit-Log", ct, Berechtigung.AuditLogLesen);
        Lesegrenzen.PruefeMaxAnzahl(maxAnzahl);

        await using var db = await _dbContextFactory.CreateDbContextAsync(ct);
        return await db.AuditLogEintraege
            .AsNoTracking()
            .OrderByDescending(a => a.Zeitstempel)
            .Take(maxAnzahl)
            .ToListAsync(ct);
    }
}
