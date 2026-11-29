using System.Globalization;
using System.Text.RegularExpressions;
using GreenHedges.HomeServer.Utilities.Models;

namespace GreenHedges.HomeServer.Utilities.Services.Statements;

/// <summary>
/// Reads South East Water's statements, in the layout used since mid-2020 (see the design notes, "Water bills"): the
/// header's statement date and period; the meter reads (whole m³, a "calculated" one the supplier's estimate); each
/// service's usage and standing charge lines under its heading ("Tap water", "Down the drain") and its subtotal; the
/// share of the water used that waste water is charged on; the total; and the payments since the last statement.
/// Pure.
/// </summary>
public sealed partial class SouthEastWaterStatementParser : IStatementParser
{
    public Supplier Supplier => Supplier.SouthEastWater;

    /// <summary>The charges, header and reads start right of this (about 208 points across); the service headings left of it (about 65).</summary>
    public const double ChargesFrom = 200;

    /// <summary>A line starting left of this is the explanations down the left (about 33 across): only its words right of <see cref="ChargesFrom"/> are kept.</summary>
    public const double SidebarBefore = 50;

    public IReadOnlyList<string> Lines(StatementText text) =>
        text.Lines(line => line.Where(w => w.Left >= ChargesFrom || line[0].Left >= SidebarBefore));

    /// <summary>A statement, not the supplier's "water use report": its address, a statement date and total charges.</summary>
    public bool Recognises(IReadOnlyList<string> lines) =>
        lines.Any(l => l.Contains("southeastwater.co.uk", StringComparison.Ordinal))
        && lines.Any(l => l.StartsWith("Statement date:", StringComparison.Ordinal))
        && lines.Any(l => l.StartsWith("Total charges", StringComparison.Ordinal));

    /// <summary>A meter read being read: its date and value can be on the next line, and "(calculated)" on its own.</summary>
    private sealed class ReadDraft(bool latest)
    {
        public bool Latest { get; } = latest;
        public DateOnly? Date;
        public decimal? Value;
        public bool Calculated;

        public MeterRead? ToRead() => Date is { } d && Value is { } v ? new MeterRead(v, d, Calculated ? ReadKind.Estimated : ReadKind.Actual) : null;
    }

    public StatementReading Parse(IReadOnlyList<string> lines)
    {
        var problems = new List<string>();
        var warnings = new List<string>();
        DateOnly? statementDate = null, from = null, to = null;
        decimal? total = null, share = null;
        var serviceTotals = new Dictionary<ChargeService, decimal>();
        var charges = new List<StatementCharge>();
        var payments = new List<StatementCharge>();
        var reads = new List<ReadDraft>();
        ReadDraft? read = null;
        ChargeService? service = null;
        var inPayments = false;

        foreach (var line in lines)
        {
            if (StatementDateLine().Match(line) is { Success: true } date) { statementDate = ParseDate(date.Groups["date"].Value); continue; }
            if (Period().Match(line) is { Success: true } period)
            {
                (from, to) = (ParseDate(period.Groups["from"].Value), ParseDate(period.Groups["to"].Value));
                continue;
            }

            // The payments since the last statement, between their heading and the balance before this one.
            if (line.StartsWith("Your recent payments", StringComparison.Ordinal)) { inPayments = true; continue; }
            if (line.StartsWith("Account balance before this bill", StringComparison.Ordinal)) { inPayments = false; continue; }
            if (inPayments)
            {
                if (Payment().Match(line) is { Success: true } paid)
                {
                    var on = ParseDate(paid.Groups["date"].Value);
                    payments.Add(new StatementCharge(null, ChargeKind.Payment, "Payment", on, on, -Number(paid.Groups["amount"].Value)));
                }
                continue;
            }

            // Meter reads: "Previous reading 12 May 30 1000 -", or "Previous read", then "12 May 30 1000 -", then "(calculated)".
            if (ReadStart().Match(line) is { Success: true } start)
            {
                read = new ReadDraft(start.Groups["which"].Value == "Latest");
                reads.Add(read);
                ReadInto(read, line);
                continue;
            }
            if (read is not null && service is null)
            {
                if (line == "(calculated)") { read.Calculated = true; continue; }
                if (read.Date is null && ReadValues().Match(line) is { Success: true }) { ReadInto(read, line); continue; }
            }

            if (line == "Tap water") { service = ChargeService.TapWater; read = null; continue; }
            if (line == "Down the drain") { service = ChargeService.WasteWater; read = null; continue; }
            if (Superscripts().IsMatch(line) || line.StartsWith("Charge Type", StringComparison.Ordinal)) continue;

            if (Share().Match(line) is { Success: true } percent) { share = Number(percent.Groups["share"].Value); continue; }
            if (TotalCharges().Match(line) is { Success: true } sum) { total = Signed(sum); service = null; continue; }
            if (service is not { } current) continue;

            if (Subtotal().Match(line) is { Success: true } subtotal) { serviceTotals[current] = Signed(subtotal); continue; }
            if (Usage().Match(line) is { Success: true } usage)
            {
                charges.Add(new StatementCharge(UtilityType.Water, ChargeKind.Usage, "Usage charge",
                    ParseDate(usage.Groups["from"].Value), ParseDate(usage.Groups["to"].Value), Signed(usage),
                    Units: Number(usage.Groups["units"].Value), UnitRate: Number(usage.Groups["rate"].Value), Service: current));
                continue;
            }
            if (Standing().Match(line) is { Success: true } standing)
            {
                var (first, last) = (ParseDate(standing.Groups["from"].Value), ParseDate(standing.Groups["to"].Value));
                var days = last.DayNumber - first.DayNumber + 1;
                var amount = Signed(standing);
                // Printed as a lump for the six months: its daily share worked out.
                charges.Add(new StatementCharge(UtilityType.Water, ChargeKind.StandingCharge, "Standing charge", first, last, amount,
                    Days: days, StandingCharge: days > 0 ? Math.Round(amount * 100 / days, 3) : null, Service: current));
                continue;
            }
            if (AnyAmount().Match(line) is { Success: true } other)
            {
                var (first, last) = to is { } t ? (t, t) : (DateOnly.MinValue, DateOnly.MinValue);
                charges.Add(new StatementCharge(UtilityType.Water, ChargeKind.Other, other.Groups["body"].Value, first, last, Signed(other), Service: current));
            }
        }

        if (from is null || to is null) problems.Add("Its period (\"Period: …\") couldn't be found.");
        if (statementDate is null) problems.Add("Its statement date couldn't be found.");
        if (total is null) problems.Add("Its total charges couldn't be found.");
        if (from is null || to is null || statementDate is null) return new StatementReading(null, problems, warnings);

        charges = ReadToRead(charges);
        charges = WithReads(charges, reads.FirstOrDefault(r => !r.Latest)?.ToRead(), reads.FirstOrDefault(r => r.Latest)?.ToRead());

        var contents = new StatementContents(Supplier, statementDate.Value, from.Value, to.Value, [], [.. charges, .. payments],
            total is { } t2 ? new Dictionary<UtilityType, decimal> { [UtilityType.Water] = t2 } : new Dictionary<UtilityType, decimal>(),
            [], [], serviceTotals, share);
        return new StatementReading(contents, problems, warnings);
    }

    private static void ReadInto(ReadDraft read, string line)
    {
        if (line.Contains("(calculated)", StringComparison.Ordinal)) read.Calculated = true;
        if (ReadValues().Match(line) is { Success: true } values)
        {
            read.Date = ParseDate(values.Groups["date"].Value);
            read.Value = Number(values.Groups["value"].Value);
        }
    }

    /// <summary>
    /// A usage line ending the day before the next of its service starts (a period split at 31 March) is made to end
    /// where that one starts, so every usage line runs read to read.
    /// </summary>
    private static List<StatementCharge> ReadToRead(List<StatementCharge> charges)
    {
        var result = charges.ToList();
        for (var i = 0; i < result.Count; i++)
        {
            if (result[i].Kind != ChargeKind.Usage) continue;
            var next = result.Skip(i + 1).FirstOrDefault(c => c.Kind == ChargeKind.Usage && c.Service == result[i].Service);
            if (next is not null && result[i].To.AddDays(1) == next.From) result[i] = result[i] with { To = next.From };
        }
        return result;
    }

    /// <summary>Tap water's first usage line runs from the previous read, its last to the latest.</summary>
    private static List<StatementCharge> WithReads(List<StatementCharge> charges, MeterRead? previous, MeterRead? latest)
    {
        var tap = charges.Select((c, i) => (c, i)).Where(x => x.c is { Kind: ChargeKind.Usage, Service: ChargeService.TapWater }).Select(x => x.i).ToList();
        if (tap.Count == 0) return charges;
        var result = charges.ToList();
        result[tap[0]] = result[tap[0]] with { StartRead = previous };
        result[tap[^1]] = result[tap[^1]] with { EndRead = latest };
        return result;
    }

    private static decimal Signed(Match match)
    {
        var amount = Number(match.Groups["amount"].Value);
        return match.Groups["cr"].Success ? -amount : amount;
    }

    private static decimal Number(string text) => decimal.Parse(text.Replace(",", ""), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);

    private static DateOnly ParseDate(string text) => DateOnly.ParseExact(text, ["d MMM yy", "d MMM yyyy"], CultureInfo.InvariantCulture);

    private const string Date = @"\d{1,2} [A-Z][a-z]{2} \d{2}(?:\d{2})?";
    private const string Amount = @"£(?<amount>\d[\d,]*\.\d{2})(?: (?<cr>cr|CR))?";

    [GeneratedRegex($@"^Statement date: (?<date>{Date})$")]
    private static partial Regex StatementDateLine();

    [GeneratedRegex($@"^Period: (?<from>{Date}) - (?<to>{Date})$")]
    private static partial Regex Period();

    [GeneratedRegex($@"(?<date>{Date}) {Amount}$")]
    private static partial Regex Payment();

    [GeneratedRegex(@"^(?<which>Previous|Latest) read(?:ing)?\b")]
    private static partial Regex ReadStart();

    [GeneratedRegex($@"(?<date>{Date}) (?<value>\d[\d,]*(?:\.\d+)?) (?:-|\d[\d.,]*m)$")]
    private static partial Regex ReadValues();

    [GeneratedRegex(@"^3(?: 3)*$")]
    private static partial Regex Superscripts();

    [GeneratedRegex(@"calculated at (?<share>\d+(?:\.\d+)?)% of the water used")]
    private static partial Regex Share();

    [GeneratedRegex($@"^Total charges {Amount}$")]
    private static partial Regex TotalCharges();

    [GeneratedRegex($@"^Subtotal {Amount}$")]
    private static partial Regex Subtotal();

    [GeneratedRegex($@"^Usage Charge \((?<from>{Date}) - (?<to>{Date})\) (?<units>\d[\d,]*(?:\.\d+)?)m (?<rate>\d+(?:\.\d+)?)p per m {Amount}$")]
    private static partial Regex Usage();

    [GeneratedRegex($@"^Standing Charge \((?<from>{Date}) - (?<to>{Date})\) {Amount}$")]
    private static partial Regex Standing();

    [GeneratedRegex($@"^(?<body>.+?) {Amount}$")]
    private static partial Regex AnyAmount();
}
