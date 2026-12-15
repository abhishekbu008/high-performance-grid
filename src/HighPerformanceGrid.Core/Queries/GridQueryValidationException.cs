namespace HighPerformanceGrid.Core.Queries;

/// <summary>
/// Thrown when a GridQuerySpec fails allowlist/validation rules.
/// The API layer maps this to HTTP 400 with the structured error list.
/// </summary>
public sealed class GridQueryValidationException : Exception
{
    public IReadOnlyList<string> Errors { get; }

    public GridQueryValidationException(IReadOnlyList<string> errors)
        : base("Grid query validation failed: " + string.Join(" ", errors))
    {
        Errors = errors;
    }
}