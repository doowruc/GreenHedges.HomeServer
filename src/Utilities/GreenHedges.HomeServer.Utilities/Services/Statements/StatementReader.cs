namespace GreenHedges.HomeServer.Utilities.Services.Statements;

/// <summary>
/// Reads a statement PDF: finds the supplier's parser that recognises it, reads it, and checks it
/// (<see cref="StatementChecks"/>).
/// </summary>
public static class StatementReader
{
    /// <summary>One per supplier whose statements can be read.</summary>
    public static IReadOnlyList<IStatementParser> Parsers { get; } = [new BritishGasStatementParser(), new SouthEastWaterStatementParser()];

    public static StatementReading Read(byte[] pdf)
    {
        StatementText text;
        try
        {
            text = StatementText.Read(pdf);
        }
        catch (Exception)
        {
            return new StatementReading(null, ["It isn't a PDF that can be read."], []);
        }
        return Read(text);
    }

    public static StatementReading Read(StatementText text)
    {
        foreach (var parser in Parsers)
        {
            var lines = parser.Lines(text);
            if (!parser.Recognises(lines)) continue;

            StatementReading reading;
            try
            {
                reading = parser.Parse(lines);
            }
            catch (Exception e) when (e is FormatException or OverflowException)
            {
                // Something shaped like a date or a number that isn't one ("31 Feb 30"): refused, not a failure.
                return new StatementReading(null, [$"Part of it couldn't be read: {e.Message}"], []);
            }
            if (reading.Statement is null) return reading;
            var (problems, warnings) = StatementChecks.Check(reading.Statement);
            return new StatementReading(reading.Statement, [.. reading.Problems, .. problems], [.. reading.Warnings, .. warnings]);
        }
        return new StatementReading(null, ["It isn't a statement from a supplier this app can read."], []);
    }
}
