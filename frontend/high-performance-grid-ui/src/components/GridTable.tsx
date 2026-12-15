import type { GridColumnMeta, GridMetadata, GridRow, SortState } from '../types';

interface GridTableProps {
  metadata: GridMetadata | null;
  rows: GridRow[];
  sort: SortState | null;
  loading: boolean;
  onSort: (column: string) => void;
}

function prettyKey(key: string): string {
  const spaced = key.replace(/([a-z])([A-Z])/g, '$1 $2');
  return spaced.charAt(0).toUpperCase() + spaced.slice(1);
}

function formatCell(column: GridColumnMeta, row: GridRow): string {
  const value = (row as unknown as Record<string, unknown>)[column.key];
  if (value === null || value === undefined) return '—';

  switch (column.type) {
    case 'int64':
      return String(value);
    case 'decimal':
      return Number(value).toFixed(2);
    case 'datetime':
      return new Date(String(value)).toLocaleString();
    default:
      return String(value);
  }
}

export default function GridTable({ metadata, rows, sort, loading, onSort }: GridTableProps) {
  if (metadata === null) {
    return <div className="grid-placeholder">Loading grid metadata…</div>;
  }

  const showEmpty = rows.length === 0 && !loading;

  return (
    <div className="grid-scroll">
      <table className="grid-table">
        <thead>
          <tr>
            {metadata.columns.map((column) => (
              <th
                key={column.key}
                className={column.sortable ? 'sortable' : undefined}
                onClick={column.sortable ? () => onSort(column.key) : undefined}
                title={column.sortable ? 'Click to sort (asc → desc → off)' : undefined}
              >
                {prettyKey(column.key)}
                {sort?.column === column.key && (
                  <span className="sort-arrow">{sort.direction === 'asc' ? ' ▲' : ' ▼'}</span>
                )}
              </th>
            ))}
          </tr>
        </thead>
        <tbody>
          {showEmpty && (
            <tr>
              <td colSpan={metadata.columns.length}>No rows match the current query.</td>
            </tr>
          )}
          {rows.map((row) => (
            <tr key={row.registrationId}>
              {metadata.columns.map((column) => (
                <td
                  key={column.key}
                  className={column.type === 'int64' || column.type === 'decimal' ? 'numeric' : undefined}
                >
                  {formatCell(column, row)}
                </td>
              ))}
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}