using System.Collections.ObjectModel;
using IndustrieDashboard.Core.Enums;
using IndustrieDashboard.Core.Interfaces;
using IndustrieDashboard.Core.Models;
using IndustrieDashboard.Shared.Events;
using IndustrieDashboard.Shared.Mvvm;

namespace IndustrieDashboard.Modules.Kontrolleingriffe.ViewModels;

/// <summary>
/// ViewModel des Kontrolleingriffe-Moduls: Anfordern/Zurückziehen,
/// Freigabe/Ablehnung nach dem Vier-Augen-Prinzip, der Zeugenpfad bei
/// Alleinbesetzung der Instandhaltung (Spezifikation A6) sowie Einsicht in
/// den Audit-Trail.
///
/// Leserechte: Die Anforderungen werden nur mit einem Kontrolleingriff-Recht
/// geladen, der Audit-Trail nur mit <see cref="Berechtigung.AuditLogLesen"/>.
/// Ohne Recht wird der Dienst gar nicht erst gefragt (keine Verweigerungs-
/// Einträge bei jeder Aktualisierung); die Dienste prüfen trotzdem selbst.
/// </summary>
public class KontrolleingriffeViewModel : ViewModelBase, IDisposable
{
    private const int MaxAuditEintraege = 100;

    private static readonly Berechtigung[] AnforderungsBerechtigungen =
    {
        Berechtigung.KontrolleingriffAnfordern,
        Berechtigung.KontrolleingriffFreigeben,
        Berechtigung.KontrolleingriffAblehnen,
        Berechtigung.KontrolleingriffAlsZeugeBestaetigen
    };

    private readonly IKontrolleingriffService _kontrolleingriffService;
    private readonly IAuditLogLeser _auditLogLeser;
    private readonly IBenutzerKontext _benutzerKontext;
    private readonly IBenutzerWechsel? _benutzerWechsel;
    private readonly IEventAggregator _eventAggregator;
    private readonly IBestaetigungsDialog _bestaetigungsDialog;

    private string _aktuellerBenutzer;
    private AnforderungViewModel? _ausgewaehlteAnforderung;
    private string _statusMeldung = string.Empty;
    private bool _initialisiert;
    private bool _darfAnforderungenSehen;
    private bool _darfAuditSehen;

    public KontrolleingriffeViewModel(
        IKontrolleingriffService kontrolleingriffService,
        IAuditLogLeser auditLogLeser,
        IBenutzerKontext benutzerKontext,
        IEventAggregator eventAggregator,
        IBestaetigungsDialog bestaetigungsDialog,
        IBenutzerWechsel? benutzerWechsel = null)
    {
        _bestaetigungsDialog = bestaetigungsDialog;
        _kontrolleingriffService = kontrolleingriffService;
        _auditLogLeser = auditLogLeser;
        _benutzerKontext = benutzerKontext;
        _benutzerWechsel = benutzerWechsel;
        _eventAggregator = eventAggregator;

        _aktuellerBenutzer = _benutzerKontext.AktuellerBenutzer.Anzeigename;
        AktualisiereRechte();

        FreigebenCommand = new AsyncRelayCommand(FreigebenAsync, p => p is AnforderungViewModel);
        AblehnenCommand = new AsyncRelayCommand(AblehnenAsync, p => p is AnforderungViewModel);
        ZurueckziehenCommand = new AsyncRelayCommand(ZurueckziehenAsync, p => p is AnforderungViewModel);
        FreigabeMitZeugeCommand = new AsyncRelayCommand(FreigabeMitZeugeAsync, p => p is AnforderungViewModel);
        AlsZeugeBestaetigenCommand = new AsyncRelayCommand(AlsZeugeBestaetigenAsync, p => p is AnforderungViewModel);
        AktualisierenCommand = new AsyncRelayCommand(AktualisierenAsync);

        _benutzerKontext.BenutzerGewechselt += OnBenutzerGewechselt;
        _eventAggregator.Subscribe<KontrolleingriffStatusGeaendertEvent>(OnKontrolleingriffStatusGeaendert);
    }

    public ObservableCollection<AnforderungViewModel> OffeneAnforderungen { get; } = new();

    public ObservableCollection<AuditLogEintrag> AuditEintraege { get; } = new();

    public AnforderungViewModel? AusgewaehlteAnforderung
    {
        get => _ausgewaehlteAnforderung;
        set => SetProperty(ref _ausgewaehlteAnforderung, value);
    }

    /// <summary>
    /// Prototyp: Setzen löst einen Benutzerwechsel über <see cref="IBenutzerWechsel"/>
    /// aus. Der tatsächliche Wert wird über <see cref="IBenutzerKontext.BenutzerGewechselt"/>
    /// zurückgemeldet (siehe <see cref="OnBenutzerGewechselt"/>).
    /// </summary>
    public string AktuellerBenutzer
    {
        get => _aktuellerBenutzer;
        set
        {
            if (value is null || value == _aktuellerBenutzer)
            {
                return;
            }

            _benutzerWechsel?.Wechsle(value);
        }
    }

    /// <summary>
    /// Leer, wenn kein Prototyp-Anbieter aktiv ist - die Benutzerwechsel-
    /// Oberfläche erscheint dann gar nicht erst (Spezifikation A8).
    /// </summary>
    public IReadOnlyList<string> VerfuegbareBenutzer => _benutzerWechsel?.VerfuegbareBenutzer ?? Array.Empty<string>();

    public bool BenutzerwechselVerfuegbar => _benutzerWechsel is not null;

    public string StatusMeldung
    {
        get => _statusMeldung;
        private set => SetProperty(ref _statusMeldung, value);
    }

    /// <summary>Mindestens ein Kontrolleingriff-Recht: Bereich "Offene Anforderungen" wird geladen und angezeigt.</summary>
    public bool DarfAnforderungenSehen
    {
        get => _darfAnforderungenSehen;
        private set
        {
            if (SetProperty(ref _darfAnforderungenSehen, value))
            {
                OnPropertyChanged(nameof(KeineAnforderungsBerechtigung));
            }
        }
    }

    public bool KeineAnforderungsBerechtigung => !DarfAnforderungenSehen;

    /// <summary>Nur mit <see cref="Berechtigung.AuditLogLesen"/>: Bereich "Audit-Trail" wird geladen und angezeigt.</summary>
    public bool DarfAuditSehen
    {
        get => _darfAuditSehen;
        private set
        {
            if (SetProperty(ref _darfAuditSehen, value))
            {
                OnPropertyChanged(nameof(KeineAuditBerechtigung));
            }
        }
    }

    public bool KeineAuditBerechtigung => !DarfAuditSehen;

    public bool OffeneAnforderungenVorhanden => OffeneAnforderungen.Count > 0;

    public bool KeineOffenenAnforderungen => DarfAnforderungenSehen && OffeneAnforderungen.Count == 0;

    public AsyncRelayCommand FreigebenCommand { get; }

    public AsyncRelayCommand AblehnenCommand { get; }

    public AsyncRelayCommand ZurueckziehenCommand { get; }

    public AsyncRelayCommand FreigabeMitZeugeCommand { get; }

    public AsyncRelayCommand AlsZeugeBestaetigenCommand { get; }

    public AsyncRelayCommand AktualisierenCommand { get; }

    /// <summary>Wird beim ersten Anzeigen der View aufgerufen (aus dem Code-Behind).</summary>
    public async Task InitialisierenAsync()
    {
        if (_initialisiert)
        {
            return;
        }

        _initialisiert = true;
        await LadenAsync();
    }

    private async Task AktualisierenAsync() => await LadenAsync();

    private void AktualisiereRechte()
    {
        DarfAnforderungenSehen = AnforderungsBerechtigungen.Any(_benutzerKontext.HatBerechtigung);
        DarfAuditSehen = _benutzerKontext.HatBerechtigung(Berechtigung.AuditLogLesen);
    }

    /// <summary>Lädt jeden Bereich nur mit seinem Recht; ohne Recht wird der Bereich geleert.</summary>
    public async Task LadenAsync()
    {
        AktualisiereRechte();

        OffeneAnforderungen.Clear();
        if (DarfAnforderungenSehen)
        {
            var offene = await _kontrolleingriffService.GetOffeneAnforderungenAsync();
            var maschinenNamen = await _kontrolleingriffService.GetMaschinenNamenAsync();
            foreach (var anforderung in offene.OrderByDescending(a => a.AngefordertAm))
            {
                maschinenNamen.TryGetValue(anforderung.MaschineId, out var name);
                OffeneAnforderungen.Add(new AnforderungViewModel(anforderung, _benutzerKontext, name));
            }
        }

        OnPropertyChanged(nameof(OffeneAnforderungenVorhanden));
        OnPropertyChanged(nameof(KeineOffenenAnforderungen));

        AuditEintraege.Clear();
        if (DarfAuditSehen)
        {
            var audit = await _auditLogLeser.GetEintraegeAsync(MaxAuditEintraege);
            foreach (var eintrag in audit)
            {
                AuditEintraege.Add(eintrag);
            }
        }
    }

    private async Task FreigebenAsync(object? parameter)
    {
        if (!NachfrageBestaetigt(parameter, "freigeben", "Kontrolleingriff freigeben"))
        {
            return;
        }

        await AktionAusfuehrenAsync(parameter, "freigegeben", "Freigeben",
            anforderungVm => _kontrolleingriffService.FreigebenAsync(anforderungVm.Id));
    }

    private async Task AblehnenAsync(object? parameter)
    {
        if (!NachfrageBestaetigt(parameter, "ablehnen", "Kontrolleingriff ablehnen"))
        {
            return;
        }

        await AktionAusfuehrenAsync(parameter, "abgelehnt", "Ablehnen",
            anforderungVm => _kontrolleingriffService.AblehnenAsync(anforderungVm.Id, begruendung: null));
    }

    /// <summary>Ja/Nein-Rückfrage mit der Zusammenfassung der Karte; bei "Nein" passiert nichts.</summary>
    private bool NachfrageBestaetigt(object? parameter, string verb, string titel)
    {
        if (parameter is not AnforderungViewModel anforderungVm)
        {
            return false;
        }

        if (_bestaetigungsDialog.Bestaetige(titel, anforderungVm.BestaetigungsFrage(verb)))
        {
            return true;
        }

        StatusMeldung = $"Abgebrochen: {anforderungVm.NummerAnzeige} wurde nicht {(verb == "freigeben" ? "freigegeben" : "abgelehnt")}.";
        return false;
    }

    private async Task ZurueckziehenAsync(object? parameter) =>
        await AktionAusfuehrenAsync(parameter, "zurückgezogen", "Zurückziehen",
            anforderungVm => _kontrolleingriffService.ZurueckziehenAsync(anforderungVm.Id));

    private async Task FreigabeMitZeugeAsync(object? parameter) =>
        await AktionAusfuehrenAsync(parameter, "mit Zeuge angefordert", "Freigabe mit Zeuge anfordern",
            anforderungVm => _kontrolleingriffService.FreigabeMitZeugeAnfordernAsync(anforderungVm.Id, anforderungVm.AusnahmeGrundEingabe));

    private async Task AlsZeugeBestaetigenAsync(object? parameter) =>
        await AktionAusfuehrenAsync(parameter, "als Zeuge bestätigt", "Zeugenbestätigung",
            anforderungVm => _kontrolleingriffService.AlsZeugeBestaetigenAsync(anforderungVm.Id));

    private async Task AktionAusfuehrenAsync(
        object? parameter,
        string vergangenheitsform,
        string fehlerBezeichnung,
        Func<AnforderungViewModel, Task<KontrolleingriffAnforderung>> aktion)
    {
        if (parameter is not AnforderungViewModel anforderungVm)
        {
            return;
        }

        AusgewaehlteAnforderung = anforderungVm;

        try
        {
            var anforderung = await aktion(anforderungVm);

            StatusMeldung = $"{anforderungVm.NummerAnzeige} ({anforderungVm.AktionAnzeige} an {anforderungVm.MaschineAnzeige}) {vergangenheitsform}.";

            _eventAggregator.Publish(new KontrolleingriffStatusGeaendertEvent(
                anforderung.Id, anforderung.MaschineId, anforderung.Status));

            await LadenAsync();
        }
        catch (Exception ex)
        {
            StatusMeldung = $"Fehler bei '{fehlerBezeichnung}': {ex.Message}";
        }
    }

    private async void OnKontrolleingriffStatusGeaendert(KontrolleingriffStatusGeaendertEvent evt)
    {
        try
        {
            await LadenAsync();
        }
        catch (Exception ex)
        {
            StatusMeldung = $"Fehler beim Aktualisieren nach Statusänderung: {ex.Message}";
        }
    }

    /// <summary>
    /// Prototyp-Benutzerwechsel: Rechte und Daten neu laden, damit z. B. der
    /// Audit-Trail sofort verschwindet, wenn der neue Benutzer ihn nicht lesen darf.
    /// </summary>
    private async void OnBenutzerGewechselt(object? sender, EventArgs e)
    {
        _aktuellerBenutzer = _benutzerKontext.AktuellerBenutzer.Anzeigename;
        OnPropertyChanged(nameof(AktuellerBenutzer));

        try
        {
            await LadenAsync();
        }
        catch (Exception ex)
        {
            StatusMeldung = $"Fehler beim Neuladen nach Benutzerwechsel: {ex.Message}";
        }
    }

    /// <summary>
    /// Meldet die Abonnements wieder ab, sonst sammeln sich bei jedem
    /// Moduswechsel tote Abonnenten an den Singleton-Diensten an.
    /// </summary>
    public void Dispose()
    {
        _benutzerKontext.BenutzerGewechselt -= OnBenutzerGewechselt;
        _eventAggregator.Unsubscribe<KontrolleingriffStatusGeaendertEvent>(OnKontrolleingriffStatusGeaendert);
    }
}
