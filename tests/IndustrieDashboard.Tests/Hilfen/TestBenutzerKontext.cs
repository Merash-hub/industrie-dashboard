using IndustrieDashboard.Core.Autorisierung;
using IndustrieDashboard.Core.Enums;
using IndustrieDashboard.Core.Interfaces;
using IndustrieDashboard.Core.Models;

namespace IndustrieDashboard.Tests.Hilfen;

/// <summary>
/// Frei steuerbarer <see cref="IBenutzerKontext"/> für Tests: erlaubt, im
/// Unterschied zum Prototyp-Anbieter, beliebige Kombinationen aus Kennung,
/// Anzeigename und Rollen (auch keine Rolle, auch gleiche Anzeigenamen) und
/// läuft auch in Release-Builds.
/// </summary>
public sealed class TestBenutzerKontext : IBenutzerKontext
{
    public Benutzer AktuellerBenutzer { get; private set; } = new(new BenutzerKennung("proto:unset"), "Unset");

    public IReadOnlySet<Rolle> Rollen { get; private set; } = new HashSet<Rolle>();

    public event EventHandler? BenutzerGewechselt;

    public int AnzahlAbonnenten => BenutzerGewechselt?.GetInvocationList().Length ?? 0;

    public bool HatBerechtigung(Berechtigung berechtigung) => RollenBerechtigungen.Hat(Rollen, berechtigung);

    public void Setzen(Benutzer benutzer, params Rolle[] rollen)
    {
        AktuellerBenutzer = benutzer;
        Rollen = rollen.ToHashSet();
        BenutzerGewechselt?.Invoke(this, EventArgs.Empty);
    }
}
