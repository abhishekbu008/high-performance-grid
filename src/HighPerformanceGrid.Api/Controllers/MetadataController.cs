using HighPerformanceGrid.Core.Catalog;
using HighPerformanceGrid.Core.Queries;
using Microsoft.AspNetCore.Mvc;

namespace HighPerformanceGrid.Api.Controllers;

/// <summary>
/// Self-describing metadata for the grid UI: the column allowlist, filter
/// operators, hard limits and default sort - clients render headers/filters
/// from this without hard-coding the catalog. GridColumnDefinition's
/// SqlExpression is deliberately NOT exposed (internal SQL detail).
/// </summary>
[ApiController]
[Route("api/metadata")]
public sealed class MetadataController : ControllerBase
{
    [HttpGet("filters")]
    public IActionResult GetGridMetadata()
    {
        return Ok(new
        {
            columns = GridColumnCatalog.All.Select(c => new
            {
                key = c.Key,
                type = c.Type.ToString().ToLowerInvariant(),
                searchable = c.Searchable,
                sortable = c.Sortable,
                filterable = c.Filterable,
                defaultSearch = GridColumnCatalog.DefaultSearchColumns.Contains(c.Key, StringComparer.OrdinalIgnoreCase)
            }),
            defaultSearchColumns = GridColumnCatalog.DefaultSearchColumns,
            filterOperators = Enum.GetNames<GridFilterOperator>(),
            sortDirections = new[] { "ascending", "descending" },
            defaultSort = new[]
            {
                new { column = "registrationDate", direction = "descending" },
                new { column = "registrationId", direction = "descending" }
            },
            limits = new
            {
                maxPageSize = GridQuerySpecValidator.MaxPageSize,
                maxFilters = GridQuerySpecValidator.MaxFilters,
                maxSorts = GridQuerySpecValidator.MaxSorts,
                maxSearchColumns = GridQuerySpecValidator.MaxSearchColumns,
                maxSearchLength = GridQuerySpecValidator.MaxSearchLength
            }
        });
    }
}