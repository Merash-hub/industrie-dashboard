namespace IndustrieDashboard.App.ViewModels;

/// <summary>
/// Einfache Hinweisseite statt eines Moduls, z. B. für Benutzer ohne Rolle.
/// Zeigt bewusst keine Fachdaten.
/// </summary>
public sealed record HinweisAnsicht(string Titel, string Text);
