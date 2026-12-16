using IndustrieDashboard.Core.Enums;
using IndustrieDashboard.Modules.Kontrolleingriffe.ViewModels;
using IndustrieDashboard.Modules.Kontrolleingriffe.Views;
using IndustrieDashboard.Shared.Modules;
using Microsoft.Extensions.DependencyInjection;

namespace IndustrieDashboard.Modules.Kontrolleingriffe;

public class KontrolleingriffeModule : IAppModule
{
    public string AnzeigeName => "Kontrolleingriffe";

    public string IconKind => "ShieldCheckOutline";

    public int Reihenfolge => 3;

    /// <summary>
    /// Sichtbar mit einem der Kontrolleingriff-Rechte (Bereich "Anforderungen")
    /// oder mit <see cref="Berechtigung.AuditLogLesen"/> (Bereich "Audit-Trail",
    /// z. B. für die Administration). Innerhalb des Moduls wird jeder Bereich
    /// nur mit seinem eigenen Recht geladen.
    /// </summary>
    public IReadOnlySet<Berechtigung> AnzeigeBerechtigungen { get; } = new HashSet<Berechtigung>
    {
        Berechtigung.KontrolleingriffAnfordern,
        Berechtigung.KontrolleingriffFreigeben,
        Berechtigung.KontrolleingriffAblehnen,
        Berechtigung.KontrolleingriffAlsZeugeBestaetigen,
        Berechtigung.AuditLogLesen
    };

    public void RegisterServices(IServiceCollection services)
    {
        services.AddTransient<KontrolleingriffeViewModel>();
        services.AddTransient<KontrolleingriffeView>();
    }

    public object ErzeugeStartView(IServiceProvider serviceProvider)
    {
        return serviceProvider.GetRequiredService<KontrolleingriffeView>();
    }
}
