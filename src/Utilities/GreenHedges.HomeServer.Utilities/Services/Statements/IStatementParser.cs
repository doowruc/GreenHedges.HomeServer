namespace GreenHedges.HomeServer.Utilities.Services.Statements;

/// <summary>Reads one supplier's statements, from their lines of text. Pure.</summary>
public interface IStatementParser
{
    Supplier Supplier { get; }

    /// <summary>
    /// Where across the page (PDF points) the supplier's sidebar starts: words starting there or further right are
    /// dropped before the lines reach <see cref="Recognises"/> and <see cref="Parse"/>. Null keeps the whole page.
    /// </summary>
    double? CutOff { get; }

    /// <summary>Whether these lines are one of this supplier's statements.</summary>
    bool Recognises(IReadOnlyList<string> lines);

    /// <summary>
    /// The statement the lines give, with problems if it can't be read (no statement then) and warnings about lines
    /// it didn't recognise. The checks that its lines add up come after, in <see cref="StatementChecks"/>.
    /// </summary>
    StatementReading Parse(IReadOnlyList<string> lines);
}
