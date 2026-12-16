using IndustrieDashboard.Core.Interfaces;
using IndustrieDashboard.Core.Models;
using IndustrieDashboard.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace IndustrieDashboard.Infrastructure.Services;

/// <summary>
/// Legt Audit-Einträge an. Ohne Rechteprüfung und ohne Abhängigkeit vom
/// Benutzerkontext (siehe <see cref="IAuditLogSchreiber"/>).
/// </summary>
public class AuditLogSchreiber : IAuditLogSchreiber
{
    private readonly IDbContextFactory<AppDbContext> _dbContextFactory;

    public AuditLogSchreiber(IDbContextFactory<AppDbContext> dbContextFactory)
    {
        _dbContextFactory = dbContextFactory;
    }

    public async Task ProtokolliereAsync(AuditLogEintrag eintrag, CancellationToken ct = default)
    {
        if (eintrag.Id != 0)
        {
            throw new InvalidOperationException(
                "Audit-Log-Einträge sind unveränderlich: ProtokolliereAsync legt ausschließlich neue Einträge an, kein Wiederverwenden eines bestehenden Eintrags.");
        }

        await using var db = await _dbContextFactory.CreateDbContextAsync(ct);
        db.AuditLogEintraege.Add(eintrag);
        await db.SaveChangesAsync(ct);
    }
}
