using GreenHedges.HomeServer.Utilities.Models;
using GreenHedges.HomeServer.Utilities.Services.Bills;
using GreenHedges.HomeServer.Utilities.Services.Statements;
using static GreenHedges.HomeServer.Utilities.Tests.Infrastructure.TestStatement;

namespace GreenHedges.HomeServer.Utilities.Tests.Unit;

/// <summary>Planning the import of uploaded statements: what happens to each, and their meter reads against the readings.</summary>
public class StatementImportPlanTests
{
    private static readonly BritishGasStatementParser Parser = new();

    /// <summary>The made-up 2024 statement, read and checked as the reader does.</summary>
    private static StatementReading Read(List<string> lines)
    {
        var reading = Parser.Parse(lines);
        var (problems, warnings) = StatementChecks.Check(reading.Statement!);
        return reading with { Problems = [.. reading.Problems, .. problems], Warnings = [.. reading.Warnings, .. warnings] };
    }

    private static readonly StatementReading March = Read(Statement2024());
    private static readonly StatementReading April = Read(Dated(Statement2024(), "5 May 2030", "5 Apr 2030 - 4 May 2030"));

    private static readonly HashSet<(Supplier, DateOnly, DateOnly, DateOnly)> Nothing = [];
    private static readonly Dictionary<(UtilityType, DateOnly), decimal> NoReadings = [];

    private static List<UploadPlan> Plan(IReadOnlySet<(Supplier, DateOnly, DateOnly, DateOnly)> existing,
        IReadOnlyDictionary<(UtilityType, DateOnly), decimal> readings, params StatementReading[] uploads) =>
        StatementImporter.Plan(uploads.Select((r, i) => (i + 1, $"statement{i + 1}.pdf", r)), existing, readings);

    [Fact]
    public void New_statements_that_add_up_are_to_import()
    {
        Assert.Equal([UploadStatus.ToImport, UploadStatus.ToImport], Plan(Nothing, NoReadings, March, April).Select(p => p.Status));
    }

    [Fact]
    public void A_statement_already_here_is_left_alone_by_its_supplier_date_and_period()
    {
        var existing = new HashSet<(Supplier, DateOnly, DateOnly, DateOnly)> { (Supplier.BritishGas, new(2030, 4, 5), new(2030, 3, 5), new(2030, 4, 4)) };

        Assert.Equal([UploadStatus.AlreadyIn, UploadStatus.ToImport], Plan(existing, NoReadings, March, April).Select(p => p.Status));
    }

    [Fact]
    public void The_same_statement_twice_in_one_upload_is_imported_once()
    {
        Assert.Equal([UploadStatus.ToImport, UploadStatus.Duplicate, UploadStatus.ToImport],
            Plan(Nothing, NoReadings, March, March, April).Select(p => p.Status));
    }

    [Fact]
    public void A_re_issued_statement_covering_the_same_period_later_is_a_different_statement()
    {
        var reissued = Read(Dated(Statement2024(), "20 Apr 2030", "5 Mar 2030 - 4 Apr 2030"));

        Assert.Equal([UploadStatus.ToImport, UploadStatus.ToImport], Plan(Nothing, NoReadings, March, reissued).Select(p => p.Status));
    }

    [Fact]
    public void A_statement_that_cant_be_imported_is_refused_and_isnt_counted_as_seen()
    {
        var broken = Read(Statement2024().Where(l => l != "06 Mar 30 - Standing charge £7.54").ToList());

        var plans = Plan(Nothing, NoReadings, broken, March);

        Assert.Equal([UploadStatus.Refused, UploadStatus.ToImport], plans.Select(p => p.Status));
        Assert.NotEmpty(plans[0].Reading.Problems);
    }

    [Fact]
    public void Actual_and_initial_reads_are_checked_against_the_readings_here_to_one_decimal_place_and_estimated_ones_arent()
    {
        // The made-up statement: gas actual 1000.0 on 5 Mar, estimated 1037.1 on 4 Apr; electricity initial 5000.0 on 5 Mar, actual 5300.0 on 4 Apr.
        var readings = new Dictionary<(UtilityType, DateOnly), decimal>
        {
            [(UtilityType.Gas, new(2030, 3, 5))] = 1000.049m,          // within the statement's rounding
            [(UtilityType.Gas, new(2030, 4, 4))] = 1040m,              // estimated on the statement: not checked
            [(UtilityType.Electricity, new(2030, 4, 4))] = 5300.2m     // differs
        };

        var checks = Plan(Nothing, readings, March).Single().ReadChecks;

        Assert.Equal(
        [
            (UtilityType.Electricity, new DateOnly(2030, 3, 5), (decimal?)null, (bool?)null),
            (UtilityType.Electricity, new DateOnly(2030, 4, 4), 5300.2m, false),
            (UtilityType.Gas, new DateOnly(2030, 3, 5), 1000.049m, true)
        ], checks.Select(c => (c.Utility, c.Read.Date, c.Reading, c.Matches)));
    }

    [Fact]
    public void A_read_shared_by_two_lines_is_checked_once()
    {
        string[] gas =
        [
            "Your gas usage",
            "05 Mar 30 - 100.0 kWh at 5p per kWh £5.00",
            "20 Mar 30 1000.0 - Actual read 05 Mar 30",
            "1009.0 - Actual read 20 Mar 30",
            "20 Mar 30 - 100.0 kWh at 6p per kWh £6.00",
            "04 Apr 30* 1009.0 - Actual read 20 Mar 30",
            "1018.0 - Actual read 04 Apr 30",
            "Total gas costs (excluding VAT) £11.00"
        ];

        var checks = Plan(Nothing, NoReadings, Read(Lines(Header(), gas))).Single().ReadChecks;

        Assert.Equal([new DateOnly(2030, 3, 5), new DateOnly(2030, 3, 20), new DateOnly(2030, 4, 4)], checks.Select(c => c.Read.Date));
    }
}
