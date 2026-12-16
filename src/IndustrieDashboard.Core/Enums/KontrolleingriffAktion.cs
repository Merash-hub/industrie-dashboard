namespace IndustrieDashboard.Core.Enums;

/// <summary>Zustandsändernde Aktionen auf einer Kontrolleingriff-Anforderung (für die Positivliste der Statusübergänge).</summary>
public enum KontrolleingriffAktion
{
    /// <summary>Freigabe durch eine andere Person als die anfordernde (Normalfall).</summary>
    Fremdfreigabe,

    /// <summary>Freigabe durch die anfordernde Person selbst, nur im Zeugenpfad nach Zeugenbestätigung.</summary>
    Selbstfreigabe,

    Ablehnen,
    Zurueckziehen,
    FreigabeMitZeugeAnfordern,
    AlsZeugeBestaetigen
}
