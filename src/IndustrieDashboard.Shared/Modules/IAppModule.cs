using IndustrieDashboard.Core.Enums;
using Microsoft.Extensions.DependencyInjection;

namespace IndustrieDashboard.Shared.Modules;

/// <summary>
/// Erweiterungspunkt für Fachmodule (Dashboard, Schichtplanung, ...). Jedes Modul
/// registriert seine eigenen Services/ViewModels und liefert Metadaten für die
/// Navigation in der Shell. Neue Module werden nur hier angemeldet
/// (siehe App.xaml.cs), der Rest der Anwendung muss nicht angepasst werden.
/// </summary>
public interface IAppModule
{
    /// <summary>Anzeigename in der Navigation, z. B. "Dashboard".</summary>
    string AnzeigeName { get; }

    /// <summary>Material-Design-Icon-Kind (siehe MaterialDesignIcons), z. B. "ViewDashboard".</summary>
    string IconKind { get; }

    /// <summary>Reihenfolge in der Navigationsleiste (aufsteigend).</summary>
    int Reihenfolge { get; }

    /// <summary>
    /// Berechtigungen, von denen der Benutzer MINDESTENS EINE haben muss, damit
    /// das Modul in der Navigation erscheint und geöffnet werden kann. Eine
    /// leere Menge bedeutet: nie sichtbar (fail closed). Welche Rolle welche
    /// Berechtigung hat, steht weiterhin nur in <c>RollenBerechtigungen</c>.
    /// Die Dienste prüfen beim Lesen zusätzlich selbst.
    /// </summary>
    IReadOnlySet<Berechtigung> AnzeigeBerechtigungen { get; }

    void RegisterServices(IServiceCollection services);

    /// <summary>Erzeugt (via DI) die Wurzel-View des Moduls für die Navigation.</summary>
    object ErzeugeStartView(IServiceProvider serviceProvider);
}
