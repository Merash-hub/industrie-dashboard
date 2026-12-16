namespace IndustrieDashboard.Core.Exceptions;

/// <summary>
/// Eine Aktion wurde verweigert, und zusätzlich konnte der Audit-Eintrag für
/// diese Verweigerung nicht gespeichert werden (z. B. Datenbank gesperrt oder
/// voll). Die Aktion bleibt verweigert (fail closed); der technische Fehler
/// steht in <see cref="Exception.InnerException"/> und im Log.
/// </summary>
public sealed class AuditSchreibfehlerException : Exception
{
    public AuditSchreibfehlerException(string verweigerungsGrund, Exception innerException)
        : base(
            $"Aktion verweigert: {verweigerungsGrund} Zusätzlich konnte die Verweigerung nicht im Audit-Log " +
            "gespeichert werden. Bitte die IT verständigen.",
            innerException)
    {
        VerweigerungsGrund = verweigerungsGrund;
    }

    public string VerweigerungsGrund { get; }
}
