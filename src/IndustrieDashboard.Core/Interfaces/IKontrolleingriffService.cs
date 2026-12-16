using IndustrieDashboard.Core.Models;

namespace IndustrieDashboard.Core.Interfaces;

/// <summary>
/// Verwaltet Kontrolleingriffe inkl. Vier-Augen-Freigabe und Zeugenpfad bei
/// Alleinbesetzung der Instandhaltung (Spezifikation A6). Wer handelt, ergibt
/// sich ausschließlich aus dem injizierten <see cref="IBenutzerKontext"/> -
/// nicht aus einem von außen übergebenen Namen -, damit die Prüfung im Dienst
/// nicht durch die Oberfläche umgangen werden kann. Jede Zustandsänderung wie
/// jede Verweigerung wird im Audit-Log festgehalten. Auch das Lesen ist
/// geschützt: nur mit mindestens einem der Kontrolleingriff-Rechte.
///
/// Regel: Jede neue Methode hier braucht eine Rechteprüfung im Dienst und einen
/// Eintrag in der Rechte-Testmatrix (<c>tests/.../Sicherheit/RechteMatrixTests.cs</c>).
/// </summary>
public interface IKontrolleingriffService
{
    Task<KontrolleingriffAnforderung> AnfordernAsync(int maschineId, string beschreibung, CancellationToken ct = default);

    /// <summary>
    /// Normalfall: Freigabe durch eine andere Person als die anfordernde
    /// (Instandhaltung). Im Zeugenpfad schließt dieselbe Methode auch die
    /// Selbstfreigabe der anfordernden Person ab, sofern zuvor
    /// <see cref="AlsZeugeBestaetigenAsync"/> erfolgreich war und die
    /// Bestätigung noch nicht abgelaufen ist. Eine andere Person der
    /// Instandhaltung darf auch während des Zeugenpfads freigeben (Status
    /// ZeugeAngefragt/ZeugeBestaetigt, z. B. bei Schichtübergabe); der
    /// Zeugenpfad ist damit erledigt.
    /// </summary>
    Task<KontrolleingriffAnforderung> FreigebenAsync(int anforderungId, CancellationToken ct = default);

    /// <summary>
    /// Ablehnen unterliegt denselben Vier-Augen-Regeln wie Freigeben (nur
    /// Instandhaltung, nicht die anfordernde Person selbst) - Spezifikation
    /// A6, Normalfall-Bedingungen 1 und 2 gelten für beide Aktionen gleich.
    /// </summary>
    Task<KontrolleingriffAnforderung> AblehnenAsync(int anforderungId, string? begruendung, CancellationToken ct = default);

    /// <summary>
    /// Nur die anfordernde Person selbst darf ihre eigene, noch offene
    /// Anforderung (Status <see cref="Enums.KontrolleingriffStatus.Angefordert"/>
    /// oder <see cref="Enums.KontrolleingriffStatus.ZeugeAngefragt"/>) zurückziehen.
    /// Bewusst ohne Vier-Augen-Prüfung, da es sich um eine reine Rücknahme der
    /// eigenen, noch nicht entschiedenen Anforderung handelt.
    /// </summary>
    Task<KontrolleingriffAnforderung> ZurueckziehenAsync(int anforderungId, CancellationToken ct = default);

    /// <summary>
    /// Zeugenpfad, erster Schritt: Nur für die Instandhaltung, nur für die
    /// eigene, noch offene Anforderung, nur mit Pflichtgrund (z. B.
    /// "Alleinbesetzung"). Setzt den Status auf <see cref="Enums.KontrolleingriffStatus.ZeugeAngefragt"/>.
    /// </summary>
    Task<KontrolleingriffAnforderung> FreigabeMitZeugeAnfordernAsync(int anforderungId, string ausnahmeGrund, CancellationToken ct = default);

    /// <summary>
    /// Zeugenpfad, zweiter Schritt: Bestätigung durch eine andere Person als
    /// die anfordernde/freigebende, mit der Berechtigung
    /// <see cref="Enums.Berechtigung.KontrolleingriffAlsZeugeBestaetigen"/> (Schichtleitung).
    /// Nur im Status ZeugeAngefragt; nach einer Fremdfreigabe wird die
    /// Bestätigung verweigert (mit Audit-Eintrag).
    /// </summary>
    Task<KontrolleingriffAnforderung> AlsZeugeBestaetigenAsync(int anforderungId, CancellationToken ct = default);

    /// <summary>Nur mit mindestens einem Kontrolleingriff-Recht (Anfordern, Freigeben, Ablehnen, AlsZeugeBestaetigen).</summary>
    Task<IReadOnlyList<KontrolleingriffAnforderung>> GetOffeneAnforderungenAsync(CancellationToken ct = default);

    /// <summary>
    /// Liefert alle Anforderungen, absteigend nach <see cref="KontrolleingriffAnforderung.AngefordertAm"/>.
    /// Rechte wie <see cref="GetOffeneAnforderungenAsync"/>; <paramref name="maxAnzahl"/> muss zwischen 1 und 500 liegen.
    /// </summary>
    Task<IReadOnlyList<KontrolleingriffAnforderung>> GetAlleAnforderungenAsync(int maxAnzahl = 100, CancellationToken ct = default);

    /// <summary>
    /// Nur die Namen der Maschinen (Id → Name), damit eine Anforderung eindeutig
    /// beschriftet werden kann. Rechte wie <see cref="GetOffeneAnforderungenAsync"/>,
    /// bewusst ohne <see cref="Enums.Berechtigung.MaschinenAnsehen"/>: Wer über
    /// einen Eingriff entscheidet, muss wissen, welche Maschine betroffen ist.
    /// Messwerte, Status oder Verlauf liefert diese Methode nie.
    /// </summary>
    Task<IReadOnlyDictionary<int, string>> GetMaschinenNamenAsync(CancellationToken ct = default);
}
