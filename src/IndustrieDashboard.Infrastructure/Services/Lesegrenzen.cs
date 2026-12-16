namespace IndustrieDashboard.Infrastructure.Services;

/// <summary>Gemeinsame Grenzen für lesende Dienstmethoden.</summary>
internal static class Lesegrenzen
{
    public const int MaxAnzahlObergrenze = 500;

    /// <summary>Härtung: Ungültige Mengen werden abgelehnt, nicht stillschweigend angepasst.</summary>
    public static void PruefeMaxAnzahl(int maxAnzahl)
    {
        if (maxAnzahl is < 1 or > MaxAnzahlObergrenze)
        {
            throw new ArgumentOutOfRangeException(
                nameof(maxAnzahl), maxAnzahl, $"maxAnzahl muss zwischen 1 und {MaxAnzahlObergrenze} liegen.");
        }
    }
}
