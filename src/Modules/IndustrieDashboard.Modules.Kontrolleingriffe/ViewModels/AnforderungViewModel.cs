using IndustrieDashboard.Core.Enums;
using IndustrieDashboard.Core.Interfaces;
using IndustrieDashboard.Core.Models;
using IndustrieDashboard.Core.Regeln;
using IndustrieDashboard.Shared.Mvvm;

namespace IndustrieDashboard.Modules.Kontrolleingriffe.ViewModels;

/// <summary>
/// Kapselt eine <see cref="KontrolleingriffAnforderung"/> für die Anzeige und
/// berechnet, welche Aktionen der aktuell angemeldete Benutzer ausführen darf
/// (Spezifikation A6/A10). Das ist reine Oberflächen-Information: Der Dienst
/// prüft jede Aktion zusätzlich und unabhängig selbst - diese Berechnung
/// bestimmt nur, welche Schaltflächen aktiv sind und welchen Tooltip eine
/// deaktivierte Schaltfläche zeigt.
/// </summary>
public class AnforderungViewModel : ViewModelBase
{
    private readonly KontrolleingriffAnforderung _anforderung;
    private readonly IBenutzerKontext _benutzerKontext;

    private bool _darfFreigeben;
    private bool _darfAblehnen;
    private bool _darfZurueckziehen;
    private bool _darfFreigabeMitZeugeAnfordern;
    private bool _darfAlsZeugeBestaetigen;
    private string _freigabeHinweis = string.Empty;
    private string _ausnahmeGrundEingabe = string.Empty;

    private readonly string? _maschinenName;

    /// <param name="maschinenName">Name aus <see cref="IKontrolleingriffService.GetMaschinenNamenAsync"/>; <c>null</c> = Maschine unbekannt.</param>
    public AnforderungViewModel(KontrolleingriffAnforderung anforderung, IBenutzerKontext benutzerKontext, string? maschinenName = null)
    {
        _anforderung = anforderung;
        _benutzerKontext = benutzerKontext;
        _maschinenName = string.IsNullOrWhiteSpace(maschinenName) ? null : maschinenName;
        Aktualisiere();
    }

    public int Id => _anforderung.Id;

    public string NummerAnzeige => $"Anforderung Nr. {_anforderung.Id}";

    public int MaschineId => _anforderung.MaschineId;

    /// <summary>"Presse 1 (#3)", bei unbekannter Maschine "Maschine #3 (unbekannt)".</summary>
    public string MaschineAnzeige => _maschinenName is null
        ? $"Maschine #{_anforderung.MaschineId} (unbekannt)"
        : $"{_maschinenName} (#{_anforderung.MaschineId})";

    /// <summary>
    /// Art des Eingriffs. Die Anforderung speichert sie (noch) nicht als eigenes
    /// Feld; das Dashboard legt Stopps mit einer Beschreibung an, die mit
    /// "Stopp" beginnt. Alles andere heißt ehrlich "Sonstiger Eingriff".
    /// </summary>
    public string AktionAnzeige => _anforderung.Beschreibung.StartsWith("Stopp", StringComparison.Ordinal)
        ? "Stopp"
        : "Sonstiger Eingriff";

    public string Beschreibung => _anforderung.Beschreibung;

    public string AngefordertVon => _anforderung.AngefordertVon;

    /// <summary>Gespeichert wird UTC; angezeigt wird Ortszeit.</summary>
    public DateTime AngefordertAm => AlsOrtszeit(_anforderung.AngefordertAm);

    public string AngefordertAmAnzeige => AngefordertAm.ToString("dd.MM.yyyy HH:mm", System.Globalization.CultureInfo.GetCultureInfo("de-DE"));

    public KontrolleingriffStatus Status => _anforderung.Status;

    /// <summary>Zeugenpfad läuft (Zeuge angefragt oder bestätigt): dann Zeuge und Ausnahmegrund anzeigen.</summary>
    public bool IstZeugenpfad => Status is KontrolleingriffStatus.ZeugeAngefragt or KontrolleingriffStatus.ZeugeBestaetigt;

    public string ZeugeAnzeige => string.IsNullOrWhiteSpace(_anforderung.ZeugeAnzeigename)
        ? "noch nicht bestätigt"
        : _anforderung.ZeugeBestaetigtAm is { } am
            ? $"{_anforderung.ZeugeAnzeigename} (bestätigt am {AlsOrtszeit(am):dd.MM.yyyy HH:mm})"
            : _anforderung.ZeugeAnzeigename!;

    public string AusnahmeGrundAnzeige => string.IsNullOrWhiteSpace(_anforderung.AusnahmeGrund) ? "–" : _anforderung.AusnahmeGrund!;

    public string FreigebenBeschriftung => $"{AktionAnzeige} freigeben";

    public string AblehnenBeschriftung => $"{AktionAnzeige} ablehnen";

    /// <summary>
    /// Text für das Bestätigungsfenster, z. B. "Stopp an Presse 1 (#3) freigeben?"
    /// plus Nummer, anfordernde Person, Zeitpunkt, Status und ggf. Zeugenpfad.
    /// </summary>
    public string BestaetigungsFrage(string verb)
    {
        var text = $"{AktionAnzeige} an {MaschineAnzeige} {verb}?\n\n"
            + $"{NummerAnzeige}\n"
            + $"Angefordert von: {AngefordertVon} am {AngefordertAmAnzeige}\n"
            + $"Beschreibung: {Beschreibung}\n"
            + $"Status: {StatusAnzeige}";

        if (IstZeugenpfad)
        {
            text += $"\nZeuge: {ZeugeAnzeige}\nAusnahmegrund: {AusnahmeGrundAnzeige}";
        }

        return text;
    }

    private static DateTime AlsOrtszeit(DateTime zeit) => zeit.Kind switch
    {
        DateTimeKind.Local => zeit,
        // SQLite liefert Unspecified; gespeichert wird immer UTC.
        _ => DateTime.SpecifyKind(zeit, DateTimeKind.Utc).ToLocalTime()
    };

    public string StatusAnzeige => Status switch
    {
        KontrolleingriffStatus.Angefordert => "Angefordert",
        KontrolleingriffStatus.ZeugeAngefragt => "Wartet auf Zeuge",
        KontrolleingriffStatus.ZeugeBestaetigt => "Zeuge hat bestätigt",
        KontrolleingriffStatus.Freigegeben => "Freigegeben",
        KontrolleingriffStatus.Abgelehnt => "Abgelehnt",
        KontrolleingriffStatus.Zurueckgezogen => "Zurückgezogen",
        KontrolleingriffStatus.Ausgefuehrt => "Ausgeführt",
        _ => Status.ToString()
    };

    public bool DarfFreigeben
    {
        get => _darfFreigeben;
        private set => SetProperty(ref _darfFreigeben, value);
    }

    public bool DarfAblehnen
    {
        get => _darfAblehnen;
        private set => SetProperty(ref _darfAblehnen, value);
    }

    /// <summary>Nur die anfordernde Person selbst, nur solange die Anforderung noch offen ist.</summary>
    public bool DarfZurueckziehen
    {
        get => _darfZurueckziehen;
        private set => SetProperty(ref _darfZurueckziehen, value);
    }

    /// <summary>Zeugenpfad, Schritt 1 (Spezifikation A6): nur die anfordernde Instandhaltung selbst.</summary>
    public bool DarfFreigabeMitZeugeAnfordern
    {
        get => _darfFreigabeMitZeugeAnfordern;
        private set => SetProperty(ref _darfFreigabeMitZeugeAnfordern, value);
    }

    /// <summary>Zeugenpfad, Schritt 2: nur eine andere Person als die anfordernde/freigebende, mit Zeugen-Berechtigung (Schichtleitung).</summary>
    public bool DarfAlsZeugeBestaetigen
    {
        get => _darfAlsZeugeBestaetigen;
        private set => SetProperty(ref _darfAlsZeugeBestaetigen, value);
    }

    /// <summary>Tooltip-Grund für die deaktivierte Freigeben-Schaltfläche (Spezifikation A10).</summary>
    public string FreigabeHinweis
    {
        get => _freigabeHinweis;
        private set => SetProperty(ref _freigabeHinweis, value);
    }

    /// <summary>Pflichtgrund-Eingabe für "Freigabe mit Zeuge" (z. B. "Alleinbesetzung").</summary>
    public string AusnahmeGrundEingabe
    {
        get => _ausnahmeGrundEingabe;
        set => SetProperty(ref _ausnahmeGrundEingabe, value);
    }

    /// <summary>Wird nach jedem Laden und bei jedem Benutzerwechsel neu berechnet.</summary>
    public void Aktualisiere()
    {
        var istEigene = string.Equals(
            _anforderung.AngefordertVonKennung,
            _benutzerKontext.AktuellerBenutzer.Kennung.Wert,
            StringComparison.Ordinal);

        var nochOffen = KontrolleingriffUebergaenge.OffeneStatus.Contains(Status);

        var hatFreigebenRecht = _benutzerKontext.HatBerechtigung(Berechtigung.KontrolleingriffFreigeben);
        var hatAblehnenRecht = _benutzerKontext.HatBerechtigung(Berechtigung.KontrolleingriffAblehnen);
        var hatZeugeRecht = _benutzerKontext.HatBerechtigung(Berechtigung.KontrolleingriffAlsZeugeBestaetigen);
        var hatAnfordernRecht = _benutzerKontext.HatBerechtigung(Berechtigung.KontrolleingriffAnfordern);

        // Dieselbe Positivliste wie im Dienst (KontrolleingriffUebergaenge).
        var freigabeArt = istEigene ? KontrolleingriffAktion.Selbstfreigabe : KontrolleingriffAktion.Fremdfreigabe;
        DarfFreigeben = hatFreigebenRecht && KontrolleingriffUebergaenge.IstErlaubt(freigabeArt, Status);
        DarfAblehnen = hatAblehnenRecht && !istEigene
            && KontrolleingriffUebergaenge.IstErlaubt(KontrolleingriffAktion.Ablehnen, Status);
        DarfZurueckziehen = hatAnfordernRecht && istEigene
            && KontrolleingriffUebergaenge.IstErlaubt(KontrolleingriffAktion.Zurueckziehen, Status);
        DarfFreigabeMitZeugeAnfordern = hatFreigebenRecht && istEigene
            && KontrolleingriffUebergaenge.IstErlaubt(KontrolleingriffAktion.FreigabeMitZeugeAnfordern, Status);
        DarfAlsZeugeBestaetigen = hatZeugeRecht && !istEigene
            && KontrolleingriffUebergaenge.IstErlaubt(KontrolleingriffAktion.AlsZeugeBestaetigen, Status);

        FreigabeHinweis = BerechneFreigabeHinweis(istEigene, hatFreigebenRecht, nochOffen);
    }

    private string BerechneFreigabeHinweis(bool istEigene, bool hatFreigebenRecht, bool nochOffen)
    {
        if (!nochOffen)
        {
            return string.Empty;
        }

        if (!hatFreigebenRecht)
        {
            return "Keine Berechtigung zum Freigeben (nur Instandhaltung).";
        }

        if (istEigene && Status != KontrolleingriffStatus.ZeugeBestaetigt)
        {
            return Status == KontrolleingriffStatus.ZeugeAngefragt
                ? "Eigene Anforderung: Freigabe erst nach Zeugenbestätigung (oder durch eine andere Person der Instandhaltung)."
                : "Eigene Anforderung: Freigabe durch eine andere Person nötig (bei Alleinbesetzung: 'Freigabe mit Zeuge').";
        }

        return string.Empty;
    }
}
