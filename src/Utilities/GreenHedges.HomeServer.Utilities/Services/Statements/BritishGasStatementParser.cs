using System.Globalization;
using System.Text.RegularExpressions;
using GreenHedges.HomeServer.Utilities.Models;

namespace GreenHedges.HomeServer.Utilities.Services.Statements;

/// <summary>
/// Reads British Gas's monthly statements for a gas and electricity account (the layout used since 2024; see the
/// design notes, "The statements"). The header gives the period, the statement date and each fuel's tariff; after
/// "Your account in detail", each fuel's section has its charges, each starting with a date or a date range (the end
/// date starting the next line) and ending with an amount, and the lines after a charge are its details (kWh at a
/// rate, gas units and calorific value, meter reads, days at a standing charge). Pure.
/// </summary>
public sealed partial class BritishGasStatementParser : IStatementParser
{
    public Supplier Supplier => Supplier.BritishGas;

    /// <summary>
    /// The sidebar ("Did you know?", usage comparisons) starts at about 420 points across an A4 page (598 wide); the
    /// charges' amounts never start right of about 380.
    /// </summary>
    public const double CutOff = 400;

    /// <summary>The words left of <see cref="CutOff"/>.</summary>
    public IReadOnlyList<string> Lines(StatementText text) => text.Lines(CutOff);

    public bool Recognises(IReadOnlyList<string> lines) =>
        lines.Any(l => l.Contains("British Gas", StringComparison.Ordinal)) && lines.Any(l => l.StartsWith("Covering:", StringComparison.Ordinal));

    private enum Section { Header, None, Gas, Electricity, Payments, End }

    /// <summary>A charge being read: its end date and details can come on the lines after.</summary>
    private sealed class Draft(UtilityType? utility, ChargeKind kind, string description, DateOnly from, decimal amount)
    {
        public UtilityType? Utility { get; } = utility;
        public ChargeKind Kind { get; set; } = kind;
        public string Description { get; } = description;
        public DateOnly From { get; } = from;
        public DateOnly To { get; set; } = from;
        public decimal Amount { get; } = amount;
        public decimal? Units, UnitRate, StandingCharge, GasUnits, PrintedCalorificValue;
        public int? Days;
        public MeterRead? StartRead, EndRead;

        public StatementCharge ToCharge() => new(Utility, Kind, Description, From, To, Amount, Units, UnitRate, Days,
            StandingCharge, GasUnits, PrintedCalorificValue, StartRead, EndRead);
    }

    public StatementReading Parse(IReadOnlyList<string> lines)
    {
        var problems = new List<string>();
        var warnings = new List<string>();
        DateOnly? statementDate = null, coveringFrom = null, coveringTo = null;
        var tariffUtilities = new List<(UtilityType Utility, string Name)>();
        var tariffEnds = new List<DateOnly?>();
        var exitFees = new List<decimal?>();
        var drafts = new List<Draft>();
        var fuelTotals = new Dictionary<UtilityType, decimal>();
        var vat = new List<StatementVat>();
        var vatChanges = new List<VatChange>();

        var section = Section.Header;
        var inAdjustments = false;
        Draft? last = null;            // the charge the detail lines belong to
        Draft? awaitingEnd = null;     // a charge whose range's end date starts the next line
        var skippedAwaitingEnd = false; // a subtotal's range: its end date is skipped too

        foreach (var line in lines)
        {
            if (section == Section.End) break;
            var text = line;

            // The end date of the range on the line before starts this line; the rest can be details or a total.
            if (awaitingEnd is not null || skippedAwaitingEnd)
            {
                var end = LeadingDate().Match(text);
                if (end.Success)
                {
                    if (awaitingEnd is not null) awaitingEnd.To = ParseDate(end.Groups["date"].Value);
                    text = text[end.Length..].Trim();
                }
                else if (awaitingEnd is not null)
                    problems.Add($"The charge \"{awaitingEnd.Description}\" from {Show(awaitingEnd.From)} has no end date.");
                awaitingEnd = null;
                skippedAwaitingEnd = false;
                if (text.Length == 0) continue;
            }

            if (section == Section.Header)
            {
                ReadHeader(text);
                if (text == "Your account in detail") section = Section.None;
                else if (VatLine().Match(text) is { Success: true } summaryVat) vat.Add(Vat(summaryVat));
                continue;
            }

            if (Heading(text) is { } heading)
            {
                section = heading;
                inAdjustments = false;
                last = null;
                continue;
            }
            if (text.StartsWith("Adjustments before VAT", StringComparison.Ordinal))
            {
                inAdjustments = true;
                continue;
            }

            if (FuelTotal().Match(text) is { Success: true } total)
            {
                fuelTotals[total.Groups["fuel"].Value == "gas" ? UtilityType.Gas : UtilityType.Electricity] = Signed(total);
                continue;
            }
            if (VatLine().Match(text) is { Success: true } vatLine)
            {
                vat.Add(Vat(vatLine));
                continue;
            }
            if (VatChanged().Match(text) is { Success: true } vatChange && UtilityOf(section) is { } changed)
            {
                vatChanges.Add(new VatChange(changed, ParseDate(vatChange.Groups["date"].Value), Number(vatChange.Groups["rate"].Value)));
                continue;
            }

            if (ChargeLine().Match(text) is { Success: true } charge)
            {
                var body = charge.Groups["body"].Value;
                var range = charge.Groups["range"].Success;
                if (body is "Subtotal" or "Gas and electricity costs")
                {
                    skippedAwaitingEnd = range;
                    last = null;
                    continue;
                }

                var kind = section == Section.Payments ? ChargeKind.Payment : KindOf(body, inAdjustments);
                var utility = kind == ChargeKind.Payment ? null : UtilityOf(section);
                if (utility is null && kind != ChargeKind.Payment)
                {
                    warnings.Add($"A line outside a gas or electricity section was skipped: \"{body}\".");
                    continue;
                }

                var draft = new Draft(utility, kind, body, ParseDate(charge.Groups["date"].Value), Signed(charge));
                drafts.Add(draft);
                last = draft;
                if (range) awaitingEnd = draft;
                ReadDetails(draft, body);
                continue;
            }

            // Not a charge: a detail of the one before, or a note ("You were previously charged…") to pass over.
            if (last is not null) ReadDetails(last, text);
        }

        if (awaitingEnd is not null)
            problems.Add($"The charge \"{awaitingEnd.Description}\" from {Show(awaitingEnd.From)} has no end date.");
        if (coveringFrom is null || coveringTo is null) problems.Add("Its period (\"Covering: …\") couldn't be found.");
        if (statementDate is null) problems.Add("Its statement date couldn't be found.");
        if (coveringFrom is null || coveringTo is null || statementDate is null) return new StatementReading(null, problems, warnings);

        var tariffs = tariffUtilities
            .Select((t, i) => new StatementTariff(t.Utility, t.Name, i < tariffEnds.Count ? tariffEnds[i] : null, i < exitFees.Count ? exitFees[i] : null))
            .ToList();
        var statement = new StatementContents(Supplier, statementDate.Value, coveringFrom.Value, coveringTo.Value, tariffs,
            drafts.Select(d => d.ToCharge()).ToList(), fuelTotals, vat, vatChanges);
        return new StatementReading(statement, problems, warnings);

        void ReadHeader(string text)
        {
            if (Covering().Match(text) is { Success: true } covering)
            {
                coveringFrom = ParseDate(covering.Groups["from"].Value);
                coveringTo = ParseDate(covering.Groups["to"].Value);
            }
            else if (StatementDateLine().Match(text) is { Success: true } date)
                statementDate = ParseDate(date.Groups["date"].Value);
            else if (text.StartsWith("Your gas tariff:", StringComparison.Ordinal) || text.StartsWith("Your electricity tariff:", StringComparison.Ordinal))
                tariffUtilities.AddRange(TariffName().Matches(text).Select(m =>
                    (m.Groups["fuel"].Value == "gas" ? UtilityType.Gas : UtilityType.Electricity, m.Groups["name"].Value.Trim())));
            else if (text.StartsWith("Tariff ends:", StringComparison.Ordinal))
                tariffEnds.AddRange(TariffEnds().Matches(text).Select(m => TryParseDate(m.Groups["date"].Value)));
            else if (text.StartsWith("Exit fee:", StringComparison.Ordinal))
                exitFees.AddRange(ExitFee().Matches(text).Select(m => (decimal?)Number(m.Groups["amount"].Value)));
        }
    }

    /// <summary>A charge's details, from its own line or the lines after it.</summary>
    private static void ReadDetails(Draft draft, string text)
    {
        if (KwhAtRate().Match(text) is { Success: true } kwh)
        {
            draft.Units = Number(kwh.Groups["kwh"].Value);
            draft.UnitRate = Number(kwh.Groups["rate"].Value);
        }
        if (GasUnits().Match(text) is { Success: true } gas)
        {
            draft.GasUnits = Number(gas.Groups["units"].Value);
            draft.PrintedCalorificValue = Number(gas.Groups["cv"].Value);
        }
        if (DaysAtRate().Match(text) is { Success: true } days)
        {
            draft.Days = int.Parse(days.Groups["days"].Value, CultureInfo.InvariantCulture);
            draft.StandingCharge = Number(days.Groups["rate"].Value);
        }
        if (Read().Match(text) is { Success: true } read)
        {
            var meterRead = new MeterRead(Number(read.Groups["value"].Value), ParseDate(read.Groups["date"].Value),
                Enum.Parse<ReadKind>(read.Groups["kind"].Value));
            if (draft.StartRead is null) draft.StartRead = meterRead;
            else draft.EndRead = meterRead;
        }
    }

    /// <summary>A line's kind in a gas or electricity section, from its words.</summary>
    private static ChargeKind KindOf(string body, bool inAdjustments) => body switch
    {
        _ when body.StartsWith("Cancelled", StringComparison.Ordinal)
            || body.StartsWith("Revised charges from previous", StringComparison.Ordinal) => ChargeKind.Cancellation,
        _ when body.StartsWith("Standing charge", StringComparison.Ordinal) => ChargeKind.StandingCharge,
        _ when body.StartsWith("Revised charge based on meter read", StringComparison.Ordinal) || KwhAtRate().IsMatch(body) => ChargeKind.Usage,
        _ when inAdjustments => ChargeKind.Credit,
        _ => ChargeKind.Other
    };

    private static Section? Heading(string text) => text switch
    {
        "Your gas usage" => Section.Gas,
        "Your electricity usage" => Section.Electricity,
        "Payments" => Section.Payments,
        "Your new balance" => Section.End,
        _ when text.StartsWith("Your total energy costs", StringComparison.Ordinal) => Section.None,
        _ => null
    };

    private static UtilityType? UtilityOf(Section section) => section switch
    {
        Section.Gas => UtilityType.Gas,
        Section.Electricity => UtilityType.Electricity,
        _ => null
    };

    /// <summary>An amount, negative for a credit: "£1.23 CR", or "-£ 1.23" on the summary (where "-" is a charge and "+" a credit).</summary>
    private static decimal Signed(Match match)
    {
        var amount = Number(match.Groups["amount"].Value);
        return match.Groups["cr"].Success || match.Groups["sign"].Value == "+" ? -amount : amount;
    }

    private static StatementVat Vat(Match match) => new(Number(match.Groups["rate"].Value), Signed(match));

    private static decimal Number(string text) => decimal.Parse(text.Replace(",", ""), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);

    private static readonly string[] DateFormats = ["d MMM yy", "d MMM yyyy"];

    private static DateOnly ParseDate(string text) => DateOnly.ParseExact(text, DateFormats, CultureInfo.InvariantCulture);

    private static DateOnly? TryParseDate(string text) =>
        DateOnly.TryParseExact(text, DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date : null;

    private static string Show(DateOnly date) => date.ToString("d MMM yyyy", CultureInfo.GetCultureInfo("en-GB"));

    private const string Date = @"\d{1,2} [A-Z][a-z]{2} \d{2}(?:\d{2})?";
    private const string Amount = @"(?<sign>[-+])?£ ?(?<amount>\d[\d,]*\.\d{2})(?: (?<cr>CR))?";

    [GeneratedRegex($@"^(?<date>{Date})\*?(?= |$)")]
    private static partial Regex LeadingDate();

    [GeneratedRegex($@"^(?<date>{Date})\*?(?<range> -)? (?<body>.+?) {Amount}$")]
    private static partial Regex ChargeLine();

    [GeneratedRegex($@"^Covering: (?<from>{Date}) - (?<to>{Date})$")]
    private static partial Regex Covering();

    [GeneratedRegex($@"^Statement date: (?<date>{Date})$")]
    private static partial Regex StatementDateLine();

    [GeneratedRegex(@"Your (?<fuel>gas|electricity) tariff: (?<name>.+?)(?= Your (?:gas|electricity) tariff:|$)")]
    private static partial Regex TariffName();

    [GeneratedRegex(@"Tariff ends: (?<date>.+?)(?= Tariff ends:|$)")]
    private static partial Regex TariffEnds();

    [GeneratedRegex(@"Exit fee: £(?<amount>\d[\d,]*\.\d{2})")]
    private static partial Regex ExitFee();

    [GeneratedRegex($@"^Total (?<fuel>gas|electricity) costs \((?:excl\.|excluding) VAT\) {Amount}$")]
    private static partial Regex FuelTotal();

    [GeneratedRegex($@"^(?:Total )?VAT at (?<rate>\d+(?:\.\d+)?)% {Amount}$")]
    private static partial Regex VatLine();

    [GeneratedRegex($@"^\* ?The VAT rate changed to (?<rate>\d+(?:\.\d+)?)% on (?<date>{Date})$")]
    private static partial Regex VatChanged();

    [GeneratedRegex(@"(?<kwh>\d[\d,]*(?:\.\d+)?) kWh at (?<rate>\d+(?:\.\d+)?)p per kWh")]
    private static partial Regex KwhAtRate();

    [GeneratedRegex(@"Calculated for (?<units>\d[\d,]*(?:\.\d+)?) gas units at (?<cv>\d+(?:\.\d+)?) calorific value")]
    private static partial Regex GasUnits();

    [GeneratedRegex(@"(?<days>\d+) days? at (?<rate>\d+(?:\.\d+)?)p per day")]
    private static partial Regex DaysAtRate();

    [GeneratedRegex($@"(?<value>\d+(?:\.\d+)?) - (?<kind>Actual|Estimated|Initial) read (?<date>{Date})")]
    private static partial Regex Read();
}
