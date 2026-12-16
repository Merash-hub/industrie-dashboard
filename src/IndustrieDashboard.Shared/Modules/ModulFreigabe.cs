using IndustrieDashboard.Core.Interfaces;

namespace IndustrieDashboard.Shared.Modules;

/// <summary>Entscheidet, ob ein Modul für den aktuellen Benutzer sichtbar ist (fail closed).</summary>
public static class ModulFreigabe
{
    public static bool IstSichtbar(IAppModule modul, IBenutzerKontext benutzerKontext) =>
        benutzerKontext.Rollen.Count > 0
        && modul.AnzeigeBerechtigungen.Any(benutzerKontext.HatBerechtigung);
}
