using System.Windows;
using IndustrieDashboard.Shared.Mvvm;

namespace IndustrieDashboard.App.Views;

/// <summary>Ja/Nein-Rückfrage als Windows-Meldungsfenster; vorausgewählt ist "Nein".</summary>
public sealed class MessageBoxBestaetigungsDialog : IBestaetigungsDialog
{
    public bool Bestaetige(string titel, string frage)
    {
        var besitzer = Application.Current?.MainWindow;
        var ergebnis = besitzer is null
            ? MessageBox.Show(frage, titel, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No)
            : MessageBox.Show(besitzer, frage, titel, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
        return ergebnis == MessageBoxResult.Yes;
    }
}
