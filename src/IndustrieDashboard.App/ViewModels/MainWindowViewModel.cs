using System.Collections.ObjectModel;
using IndustrieDashboard.Core.Interfaces;
using IndustrieDashboard.Identity.Windows;
using IndustrieDashboard.Shared.Modules;
using IndustrieDashboard.Shared.Mvvm;
using Microsoft.Extensions.DependencyInjection;

namespace IndustrieDashboard.App.ViewModels;

/// <summary>
/// ViewModel der Shell (MainWindow). Kennt nur die Liste der Module und deren
/// Metadaten - welche fachlichen Views dahinterstecken, ist der Shell egal
/// (siehe IAppModule.ErzeugeStartView).
///
/// Navigation nach Leserechten: Angezeigt werden nur Module, für die der
/// Benutzer mindestens eine der <see cref="IAppModule.AnzeigeBerechtigungen"/>
/// hat (<see cref="ModulFreigabe"/>). Ohne Rolle gibt es keine Module, nur eine
/// Hinweisseite. Beim Benutzerwechsel (Prototyp) wird neu bewertet; ist das
/// aktuelle Modul nicht mehr erlaubt, wird weg navigiert. Die Dienste prüfen
/// beim Lesen zusätzlich selbst.
///
/// Kopfzeile mit Anzeigename und Rollen (Spezifikation A10), dazu eine
/// deutliche Warnung, wenn Rollen wegen eines Fehlers nicht ermittelt werden konnten.
/// </summary>
public class MainWindowViewModel : ViewModelBase, IDisposable
{
    public const string KeineRolleText = "Keine Rolle zugewiesen. Bitte an die IT wenden.";

    public const string RollenFehlerText = "Rollen konnten nicht ermittelt werden, bitte IT verständigen.";

    private readonly IServiceProvider _serviceProvider;
    private readonly IBenutzerKontext _benutzerKontext;
    private readonly WindowsBenutzerKontext? _windowsBenutzerKontext;
    private readonly IReadOnlyList<NavigationEintrag> _alleEintraege;
    private object? _aktuelleAnsicht;
    private NavigationEintrag? _ausgewaehlterEintrag;
    private IServiceScope? _aktuellerModulScope;

    public MainWindowViewModel(
        IServiceProvider serviceProvider,
        IReadOnlyList<IAppModule> module,
        IBenutzerKontext benutzerKontext,
        WindowsBenutzerKontext? windowsBenutzerKontext = null)
    {
        _serviceProvider = serviceProvider;
        _benutzerKontext = benutzerKontext;
        _windowsBenutzerKontext = windowsBenutzerKontext;

        _alleEintraege = module
            .OrderBy(m => m.Reihenfolge)
            .Select(m => new NavigationEintrag(m))
            .ToList();

        AktualisiereNavigation();

        _benutzerKontext.BenutzerGewechselt += OnBenutzerGewechselt;
    }

    /// <summary>Nur die für den aktuellen Benutzer erlaubten Module.</summary>
    public ObservableCollection<NavigationEintrag> NavigationEintraege { get; } = new();

    public string AngemeldeterBenutzer => _benutzerKontext.AktuellerBenutzer.Anzeigename;

    public string RollenAnzeige => _benutzerKontext.Rollen.Count == 0
        ? KeineRolleHinweis()
        : string.Join(", ", _benutzerKontext.Rollen.Select(r => r.ToString()).OrderBy(r => r));

    /// <summary>
    /// Mindestens eine Rollengruppe ließ sich nicht auflösen. Getrennt vom Fall
    /// "keine Rolle": Dort wurde fehlerfrei geprüft und der Benutzer ist in
    /// keiner Gruppe; hier fehlt womöglich eine Rolle wegen eines Fehlers.
    /// </summary>
    public bool RollenFehlerVorhanden => _windowsBenutzerKontext?.RollenermittlungFehlerhaft == true;

    public string RollenFehlerHinweis => RollenFehlerVorhanden ? RollenFehlerText : string.Empty;

    /// <summary>
    /// Ist für den Windows-Anbieter keine einzige Rolle vergeben, nennt der
    /// Hinweis zusätzlich, welche Windows-Gruppen dafür geprüft wurden -
    /// das hilft beim Einrichten, ohne selbst eine Schutzfunktion zu sein
    /// (Härtung, auf Wunsch von Steven).
    /// </summary>
    private string KeineRolleHinweis()
    {
        if (_windowsBenutzerKontext is null)
        {
            return "Keine Rolle zugewiesen";
        }

        var geprueft = _windowsBenutzerKontext.Rollenermittlung
            .Where(d => d.Gruppenname is not null)
            .Select(d => $"{d.Rolle}: {d.Gruppenname}")
            .ToList();

        return geprueft.Count == 0
            ? "Keine Rolle zugewiesen (keine Windows-Gruppen konfiguriert)"
            : $"Keine Rolle zugewiesen - geprüfte Windows-Gruppen: {string.Join("; ", geprueft)}";
    }

    public object? AktuelleAnsicht
    {
        get => _aktuelleAnsicht;
        private set => SetProperty(ref _aktuelleAnsicht, value);
    }

    public NavigationEintrag? AusgewaehlterEintrag
    {
        get => _ausgewaehlterEintrag;
        set
        {
            // Nur erlaubte Einträge lassen sich auswählen (fail closed), auch
            // wenn jemand die Eigenschaft direkt setzt.
            if (value is not null && !NavigationEintraege.Contains(value))
            {
                return;
            }

            if (SetProperty(ref _ausgewaehlterEintrag, value) && value is not null)
            {
                WechsleModul(value);
            }
        }
    }

    /// <summary>
    /// Bringt die Navigation auf den Stand der aktuellen Rechte. Die Liste wird
    /// nur um Einträge ergänzt bzw. gekürzt (nicht neu aufgebaut), damit ein
    /// weiterhin erlaubtes Modul geöffnet bleibt und nicht neu erzeugt wird.
    /// </summary>
    private void AktualisiereNavigation()
    {
        var erlaubt = _alleEintraege
            .Where(e => ModulFreigabe.IstSichtbar(e.Modul, _benutzerKontext))
            .ToList();

        foreach (var eintrag in NavigationEintraege.Where(e => !erlaubt.Contains(e)).ToList())
        {
            NavigationEintraege.Remove(eintrag);
        }

        for (var i = 0; i < erlaubt.Count; i++)
        {
            if (i >= NavigationEintraege.Count || !ReferenceEquals(NavigationEintraege[i], erlaubt[i]))
            {
                NavigationEintraege.Insert(i, erlaubt[i]);
            }
        }

        if (_ausgewaehlterEintrag is not null && erlaubt.Contains(_ausgewaehlterEintrag))
        {
            return;
        }

        if (erlaubt.Count > 0)
        {
            AusgewaehlterEintrag = erlaubt[0];
            return;
        }

        _ausgewaehlterEintrag = null;
        OnPropertyChanged(nameof(AusgewaehlterEintrag));
        ZeigeHinweis();
    }

    private void ZeigeHinweis()
    {
        var text = _benutzerKontext.Rollen.Count == 0 && RollenFehlerVorhanden
            ? RollenFehlerText
            : _benutzerKontext.Rollen.Count == 0
                ? KeineRolleText
                : "Für Ihre Rolle ist kein Modul freigegeben. Bitte an die IT wenden.";

        var vorherigerScope = _aktuellerModulScope;
        _aktuellerModulScope = null;
        AktuelleAnsicht = new HinweisAnsicht("Kein Zugriff", text);
        vorherigerScope?.Dispose();
    }

    /// <summary>
    /// Jeder Modulwechsel bekommt einen eigenen DI-Scope. Die View (und damit
    /// transitiv ihr ViewModel) wird aus diesem Scope aufgelöst; wird der
    /// vorherige Scope danach verworfen, disposed der Container automatisch
    /// alle IDisposable-Instanzen, die er erzeugt hat. Ohne das sammeln sich
    /// bei jedem Moduswechsel tote Abonnements an Singleton-Diensten wie dem
    /// EventAggregator oder dem Benutzerkontext an, weil das alte ViewModel
    /// sonst nie Dispose() bekommt.
    /// </summary>
    private void WechsleModul(NavigationEintrag eintrag)
    {
        var vorherigerScope = _aktuellerModulScope;

        _aktuellerModulScope = _serviceProvider.CreateScope();
        AktuelleAnsicht = eintrag.Modul.ErzeugeStartView(_aktuellerModulScope.ServiceProvider);

        vorherigerScope?.Dispose();
    }

    private void OnBenutzerGewechselt(object? sender, EventArgs e)
    {
        OnPropertyChanged(nameof(AngemeldeterBenutzer));
        OnPropertyChanged(nameof(RollenAnzeige));
        OnPropertyChanged(nameof(RollenFehlerVorhanden));
        OnPropertyChanged(nameof(RollenFehlerHinweis));
        AktualisiereNavigation();
    }

    /// <summary>Wird beim Beenden der Anwendung über den DI-Container aufgerufen (siehe App.xaml.cs).</summary>
    public void Dispose()
    {
        _benutzerKontext.BenutzerGewechselt -= OnBenutzerGewechselt;
        _aktuellerModulScope?.Dispose();
    }
}
