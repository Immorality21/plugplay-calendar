namespace PlugPlay.Domain.Common;

/// <summary>A half-open instant range <c>[Start, End)</c>. Half-open is what makes
/// back-to-back appointments (10:00-10:30 and 10:30-11:00) non-overlapping.</summary>
public readonly record struct Period
{
    public Period(DateTimeOffset start, DateTimeOffset end)
    {
        if (end <= start)
        {
            throw new ArgumentException($"End ({end:O}) must be after start ({start:O}).", nameof(end));
        }

        Start = start;
        End = end;
    }

    public DateTimeOffset Start { get; }

    public DateTimeOffset End { get; }

    public TimeSpan Duration => End - Start;

    public bool Overlaps(Period other) => Start < other.End && other.Start < End;

    public bool Contains(Period other) => Start <= other.Start && other.End <= End;

    public Period Expand(TimeSpan before, TimeSpan after) => new(Start - before, End + after);
}
