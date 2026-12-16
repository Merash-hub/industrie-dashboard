using System.Collections.ObjectModel;
using System.Windows;
using IndustrieDashboard.Core.Enums;
using IndustrieDashboard.Core.Interfaces;
using IndustrieDashboard.Shared.Events;
using IndustrieDashboard.Shared.Mvvm;
using LiveChartsCore;
using LiveChartsCore.SkiaSharpView;

namespace IndustrieDashboard.Modules.Dashboard.ViewModels;

/// <summary>
/// ViewModel der Dashboard-Startseite. Zeigt den aktuellen Zustand aller
/// Maschinen als Kacheln (braucht <see cref="Berechtigung.MaschinenAnsehen"/>),
/// die Live-Kurve der Durchschnittsauslastung (ebenfalls
/// <see cref="Berechtigung.MaschinenAnsehen"/>) und bietet "Stopp anfordern"
/// als Kontrolleingriff nach dem Vier-Augen-Prinzip.
///
/// Liest ausschließlich über <see cref="IMaschinenAnzeigeDienst"/>, der die
/// Rechte selbst prüft. Ohne Recht fragt das ViewModel den Dienst gar nicht
/// erst (keine Verweigerungs-Einträge bei jedem Takt), sondern zeigt einen Hinweis.
/// </summary>
public class DashboardViewModel : ViewModelBase, IDisposable
{
    /// <summary>Fester Hinweis neben dem Knopf: Die Anforderung ist kein Not-Halt.</summary>
    public const string KeinNotHaltHinweis = "Kein Not-Halt. Not-Halt nur an der Maschine.";

    private readonly IMaschinenAnzeigeDienst _anzeigeDienst;
    private readonly IKontrolleingriffService _kontrolleingriffService;
    private readonly IBenutzerKontext _benutzerKontext;
    private readonly IEventAggregator _eventAggregator;
    private readonly ObservableCollection<double> _auslastungsVerlauf = new();

    private MaschineViewModel? _ausgewaehlteMaschine;
    private string _statusMeldung = string.Empty;
    private bool _initialisiert;

    public DashboardViewModel(
        IMaschinenAnzeigeDienst anzeigeDienst,
        IKontrolleingriffService kontrolleingriffService,
        IBenutzerKontext benutzerKontext,
        IEventAggregator eventAggregator)
    {
        _anzeigeDienst = anzeigeDienst;
        _kontrolleingriffService = kontrolleingriffService;
        _benutzerKontext = benutzerKontext;
        _eventAggregator = eventAggregator;

        AuslastungsSerien = new ObservableCollection<ISeries>
        {
            new LineSeries<double>
            {
                Values = _auslastungsVerlauf,
                Name = "Ø Auslastung",
                Fill = null,
                GeometrySize = 4
            }
        };

        StoppAnfordernCommand = new AsyncRelayCommand(
            StoppAnfordernAsync,
            () => AusgewaehlteMaschine is not null && DarfKontrolleingriffAnfordern);

        _anzeigeDienst.WertAktualisiert += OnWertAktualisiert;
        _anzeigeDienst.VerlaufAktualisiert += OnVerlaufAktualisiert;
        _benutzerKontext.BenutzerGewechselt += OnBenutzerGewechselt;
    }

    public ObservableCollection<MaschineViewModel> Maschinen { get; } = new();

    public ObservableCollection<ISeries> AuslastungsSerien { get; }

    public MaschineViewModel? AusgewaehlteMaschine
    {
        get => _ausgewaehlteMaschine;
        set
        {
            if (SetProperty(ref _ausgewaehlteMaschine, value))
            {
                StoppAnfordernCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public string StatusMeldung
    {
        get => _statusMeldung;
        private set => SetProperty(ref _statusMeldung, value);
    }

    /// <summary>Die Live-Kurve sind Maschinendaten: nur mit <see cref="Berechtigung.MaschinenAnsehen"/> (AuswertungAnsehen ist für echte Auswertungen reserviert).</summary>
    public bool DarfLiveVerlaufSehen => _benutzerKontext.HatBerechtigung(Berechtigung.MaschinenAnsehen);

    public bool KeinLiveVerlaufRecht => !DarfLiveVerlaufSehen;

    public bool DarfKontrolleingriffAnfordern => _benutzerKontext.HatBerechtigung(Berechtigung.KontrolleingriffAnfordern);

    /// <summary>Tooltip am Knopf "Stopp anfordern" (Spezifikation A10).</summary>
    public string StoppAnfordernHinweis => DarfKontrolleingriffAnfordern
        ? "Fordert einen Stopp der ausgewählten Maschine an. Wirksam erst nach Freigabe durch eine zweite Person. " + KeinNotHaltHinweis
        : "Keine Berechtigung, einen Kontrolleingriff anzufordern.";

    public AsyncRelayCommand StoppAnfordernCommand { get; }

    /// <summary>Wird beim ersten Anzeigen der View aufgerufen (aus dem Code-Behind).</summary>
    public async Task InitialisierenAsync()
    {
        if (_initialisiert)
        {
            return;
        }

        _initialisiert = true;

        if (_benutzerKontext.HatBerechtigung(Berechtigung.MaschinenAnsehen))
        {
            var maschinen = await _anzeigeDienst.GetMaschinenAsync();
            foreach (var maschine in maschinen)
            {
                Maschinen.Add(new MaschineViewModel(maschine));
            }
        }

        // Start/Stopp der Überwachung und der Verlaufserfassung laufen auf
        // Anwendungsebene (siehe App.xaml.cs) - beides sind geteilte Singleton-
        // Dienste, die dieses kurzlebige ViewModel nicht steuern darf. Den
        // bisherigen Verlauf hier zu lesen genügt, damit ein zweites, nach
        // einem Modulwechsel neu erzeugtes DashboardViewModel sofort den
        // bisherigen Verlauf sieht, statt bei null anzufangen (Spezifikation Teil B).
        await AktualisiereVerlaufAsync();
    }

    private async Task StoppAnfordernAsync()
    {
        if (AusgewaehlteMaschine is null)
        {
            return;
        }

        try
        {
            var anforderung = await _kontrolleingriffService.AnfordernAsync(
                AusgewaehlteMaschine.Id,
                $"Stopp für '{AusgewaehlteMaschine.Name}' angefordert (Prototyp-Demo, kein Not-Halt)");

            StatusMeldung = $"Stopp angefordert (Kontrolleingriff #{anforderung.Id}) – wartet auf Freigabe durch eine zweite Person (Vier-Augen-Prinzip).";

            _eventAggregator.Publish(new KontrolleingriffStatusGeaendertEvent(
                anforderung.Id, AusgewaehlteMaschine.Id, anforderung.Status));
        }
        catch (Exception ex)
        {
            StatusMeldung = $"Fehler beim Anfordern des Stopps: {ex.Message}";
        }
    }

    private void OnWertAktualisiert(object? sender, MaschinenwertAktualisiertEventArgs e)
    {
        // Der Timer der simulierten Datenquelle läuft auf einem Threadpool-Thread;
        // UI-Updates müssen auf den Dispatcher-Thread der WPF-Anwendung.
        Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            var maschine = Maschinen.FirstOrDefault(m => m.Id == e.MaschineId);
            maschine?.Aktualisieren(e.NeuerWert, e.Status);
        });
    }

    /// <summary>
    /// Der Dienst läuft auf einem Threadpool-Thread (Timer); der Wechsel auf
    /// den UI-Thread geschieht bewusst hier im ViewModel, nicht im Dienst
    /// (Spezifikation Teil B).
    /// </summary>
    private void OnVerlaufAktualisiert(object? sender, EventArgs e)
    {
        Application.Current?.Dispatcher.BeginInvoke(async () =>
        {
            try
            {
                await AktualisiereVerlaufAsync();
            }
            catch (Exception ex)
            {
                StatusMeldung = $"Verlauf konnte nicht aktualisiert werden: {ex.Message}";
            }
        });
    }

    private async Task AktualisiereVerlaufAsync()
    {
        if (!DarfLiveVerlaufSehen)
        {
            _auslastungsVerlauf.Clear();
            return;
        }

        var verlauf = await _anzeigeDienst.GetAuslastungsVerlaufAsync();
        _auslastungsVerlauf.Clear();
        foreach (var punkt in verlauf)
        {
            _auslastungsVerlauf.Add(Math.Round(punkt.Mittelwert, 1));
        }
    }

    private async void OnBenutzerGewechselt(object? sender, EventArgs e)
    {
        OnPropertyChanged(nameof(DarfKontrolleingriffAnfordern));
        OnPropertyChanged(nameof(StoppAnfordernHinweis));
        OnPropertyChanged(nameof(DarfLiveVerlaufSehen));
        OnPropertyChanged(nameof(KeinLiveVerlaufRecht));
        StoppAnfordernCommand.RaiseCanExecuteChanged();

        try
        {
            await AktualisiereVerlaufAsync();
        }
        catch (Exception ex)
        {
            StatusMeldung = $"Verlauf konnte nicht aktualisiert werden: {ex.Message}";
        }
    }

    public void Dispose()
    {
        _anzeigeDienst.WertAktualisiert -= OnWertAktualisiert;
        _anzeigeDienst.VerlaufAktualisiert -= OnVerlaufAktualisiert;
        _benutzerKontext.BenutzerGewechselt -= OnBenutzerGewechselt;
    }
}
