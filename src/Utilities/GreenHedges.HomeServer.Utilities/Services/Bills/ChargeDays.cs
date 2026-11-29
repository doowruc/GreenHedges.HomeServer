using GreenHedges.HomeServer.Utilities.Services.Statements;

namespace GreenHedges.HomeServer.Utilities.Services.Bills;

/// <summary>
/// Which days a statement line's amount is for, as the statements count them (checked: spreading every line this way
/// and applying each day's VAT rate gives each real statement's printed VAT to the penny):
/// <list type="bullet">
/// <item>energy runs <b>read to read</b>: from its first date up to, not including, its last (the next line's first);</item>
/// <item>a standing charge counts <b>both ends</b>, and so does a cancellation that gives its days (a cancelled
/// standing charge); a cancellation without (cancelled energy) runs read to read;</item>
/// <item>a credit is on its day; any other line runs from its first date to its last;</item>
/// <item>a payment isn't for any days.</item>
/// </list>
/// Pure.
/// </summary>
public static class ChargeDays
{
    /// <summary>The first and last day, both included; null for a payment.</summary>
    public static (DateOnly From, DateOnly To)? Of(StatementCharge line) => line.Kind switch
    {
        ChargeKind.Payment => null,
        ChargeKind.Credit => (line.From, line.From),
        ChargeKind.Energy => ReadToRead(line.From, line.To),
        ChargeKind.Cancellation when line.Days is null => ReadToRead(line.From, line.To),
        _ => (line.From, line.To)
    };

    /// <summary>From the day of one read up to, not including, the day of the next (a single day if they're the same).</summary>
    public static (DateOnly From, DateOnly To) ReadToRead(DateOnly from, DateOnly to) => (from, to > from ? to.AddDays(-1) : from);
}
