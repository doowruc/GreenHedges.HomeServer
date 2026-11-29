namespace GreenHedges.HomeServer.Utilities.Services.Statements;

/// <summary>Reads one supplier's statements, from their lines of text. Pure.</summary>
public interface IStatementParser
{
    Supplier Supplier { get; }

    /// <summary>
    /// The PDF's lines as this supplier's layout needs them: without its sidebar's words, which sit on the same lines
    /// as the charges. They're what <see cref="Recognises"/> and <see cref="Parse"/> are given.
    /// </summary>
    IReadOnlyList<string> Lines(StatementText text);

    /// <summary>Whether these lines are one of this supplier's statements.</summary>
    bool Recognises(IReadOnlyList<string> lines);

    /// <summary>
    /// The statement the lines give, with problems if it can't be read (no statement then) and warnings about lines
    /// it didn't recognise. The checks that its lines add up come after, in <see cref="StatementChecks"/>.
    /// </summary>
    StatementReading Parse(IReadOnlyList<string> lines);
}
