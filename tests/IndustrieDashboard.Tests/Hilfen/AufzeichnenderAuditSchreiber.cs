using IndustrieDashboard.Core.Interfaces;
using IndustrieDashboard.Core.Models;

namespace IndustrieDashboard.Tests.Hilfen;

/// <summary>Audit-Schreiber ohne Datenbank; kann auf Wunsch einen Schreibfehler simulieren.</summary>
public sealed class AufzeichnenderAuditSchreiber : IAuditLogSchreiber
{
    public List<AuditLogEintrag> Eintraege { get; } = new();

    public bool SchreibenSchlaegtFehl { get; set; }

    public Task ProtokolliereAsync(AuditLogEintrag eintrag, CancellationToken ct = default)
    {
        if (SchreibenSchlaegtFehl)
        {
            throw new IOException("Simulierter Schreibfehler (Test).");
        }

        Eintraege.Add(eintrag);
        return Task.CompletedTask;
    }
}
