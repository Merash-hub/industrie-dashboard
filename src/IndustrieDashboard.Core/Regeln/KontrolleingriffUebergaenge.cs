using IndustrieDashboard.Core.Enums;

namespace IndustrieDashboard.Core.Regeln;

/// <summary>
/// Positivliste: Aus welchem Status ist welche Aktion erlaubt? Alles, was hier
/// nicht steht, ist verboten (fail closed). Ein neuer Status ist damit
/// automatisch für keine Aktion freigegeben. <see cref="KontrolleingriffStatus.Ausgefuehrt"/>,
/// <see cref="KontrolleingriffStatus.Freigegeben"/>, <see cref="KontrolleingriffStatus.Abgelehnt"/>
/// und <see cref="KontrolleingriffStatus.Zurueckgezogen"/> sind Endzustände.
/// Einzige Quelle sowohl für den Dienst (Erzwingung) als auch für die
/// Oberfläche (welche Schaltfläche aktiv ist).
/// </summary>
public static class KontrolleingriffUebergaenge
{
    private static readonly IReadOnlyDictionary<KontrolleingriffAktion, IReadOnlySet<KontrolleingriffStatus>> ErlaubteAusgangsstatus =
        new Dictionary<KontrolleingriffAktion, IReadOnlySet<KontrolleingriffStatus>>
        {
            [KontrolleingriffAktion.Fremdfreigabe] = Menge(
                KontrolleingriffStatus.Angefordert,
                KontrolleingriffStatus.ZeugeAngefragt,
                KontrolleingriffStatus.ZeugeBestaetigt),
            [KontrolleingriffAktion.Selbstfreigabe] = Menge(KontrolleingriffStatus.ZeugeBestaetigt),
            [KontrolleingriffAktion.Ablehnen] = Menge(
                KontrolleingriffStatus.Angefordert,
                KontrolleingriffStatus.ZeugeAngefragt,
                KontrolleingriffStatus.ZeugeBestaetigt),
            [KontrolleingriffAktion.Zurueckziehen] = Menge(
                KontrolleingriffStatus.Angefordert,
                KontrolleingriffStatus.ZeugeAngefragt),
            [KontrolleingriffAktion.FreigabeMitZeugeAnfordern] = Menge(KontrolleingriffStatus.Angefordert),
            [KontrolleingriffAktion.AlsZeugeBestaetigen] = Menge(KontrolleingriffStatus.ZeugeAngefragt),
        };

    /// <summary>Status, in denen eine Anforderung noch nicht entschieden ist ("offen").</summary>
    public static readonly IReadOnlySet<KontrolleingriffStatus> OffeneStatus = Menge(
        KontrolleingriffStatus.Angefordert,
        KontrolleingriffStatus.ZeugeAngefragt,
        KontrolleingriffStatus.ZeugeBestaetigt);

    public static bool IstErlaubt(KontrolleingriffAktion aktion, KontrolleingriffStatus status) =>
        ErlaubteAusgangsstatus.TryGetValue(aktion, out var erlaubt) && erlaubt.Contains(status);

    public static IReadOnlySet<KontrolleingriffStatus> ErlaubtAus(KontrolleingriffAktion aktion) =>
        ErlaubteAusgangsstatus.TryGetValue(aktion, out var erlaubt) ? erlaubt : new HashSet<KontrolleingriffStatus>();

    private static IReadOnlySet<KontrolleingriffStatus> Menge(params KontrolleingriffStatus[] status) => status.ToHashSet();
}
