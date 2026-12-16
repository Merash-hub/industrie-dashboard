using System.Windows.Controls;
using System.Windows.Input;
using IndustrieDashboard.Modules.Kontrolleingriffe.ViewModels;

namespace IndustrieDashboard.Modules.Kontrolleingriffe.Views;

public partial class KontrolleingriffeView : UserControl
{
    public KontrolleingriffeView(KontrolleingriffeViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
        Loaded += async (_, _) => await viewModel.InitialisierenAsync();
    }

    /// <summary>
    /// Reine Bedienung, keine Logik: Die Audit-Tabelle liegt im Bildlaufbereich
    /// der Seite und würde das Mausrad sonst verschlucken. So scrollt das Rad
    /// auch über der Tabelle die ganze Seite.
    /// </summary>
    private void AuditTabelle_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        e.Handled = true;
        Bildlauf.ScrollToVerticalOffset(Bildlauf.VerticalOffset - e.Delta);
    }
}
