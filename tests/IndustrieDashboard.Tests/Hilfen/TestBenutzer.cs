using IndustrieDashboard.Core.Models;

namespace IndustrieDashboard.Tests.Hilfen;

/// <summary>Feste Testpersonen mit stabiler Kennung.</summary>
public static class TestBenutzer
{
    public static readonly Benutzer Bediener1 = new(new BenutzerKennung("proto:bediener1"), "Peter Bediener");
    public static readonly Benutzer Instandhaltung1 = new(new BenutzerKennung("proto:instand1"), "Thomas Krause");
    public static readonly Benutzer Instandhaltung2 = new(new BenutzerKennung("proto:instand2"), "Anna Weber");
    public static readonly Benutzer Instandhaltung3 = new(new BenutzerKennung("proto:instand3"), "Lena Vogt");
    public static readonly Benutzer Schichtleitung1 = new(new BenutzerKennung("proto:leitung1"), "Erika Leitung");
    public static readonly Benutzer Administration1 = new(new BenutzerKennung("proto:admin1"), "Max Admin");
    public static readonly Benutzer Pruefling = new(new BenutzerKennung("proto:pruefling"), "Prüfling");
}
