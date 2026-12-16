namespace IndustrieDashboard.Shared.Mvvm;

/// <summary>
/// Ja/Nein-Rückfrage vor folgenreichen Aktionen (z. B. Freigeben oder
/// Ablehnen eines Kontrolleingriffs). Als Schnittstelle, damit ViewModels
/// ohne Fenster testbar bleiben; die App liefert die echte Umsetzung.
/// </summary>
public interface IBestaetigungsDialog
{
    /// <summary>Liefert <c>true</c> nur, wenn die Person ausdrücklich "Ja" wählt.</summary>
    bool Bestaetige(string titel, string frage);
}
