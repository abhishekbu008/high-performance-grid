namespace HighPerformanceGrid.Api.Requests;

/// <summary>
/// Query-string binding for GET /api/registrations. Repeated keys and
/// comma-separated values both work for the array properties:
///   ?sort=organizationName&amp;sort=-registrationDate
///   ?filter=status:Equals:Active&amp;filter=childCount:GreaterThanOrEqual:2
///   ?searchColumns=mainEntityName,organizationName
/// Keyset pagination: pass AfterDate + AfterId taken from the last row of
/// the previous page (default ordering only).
/// </summary>
public sealed class GridQueryRequest
{
    public string? Search { get; set; }
    public string[]? SearchColumns { get; set; }
    public string[]? Sort { get; set; }
    public string[]? Filter { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 20;
    public bool IncludeTotal { get; set; }
    public DateTime? AfterDate { get; set; }
    public long? AfterId { get; set; }
}