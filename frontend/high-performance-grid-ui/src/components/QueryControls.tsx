import { useEffect, useState } from 'react';
import type { FilterState, GridMetadata, PaginationMode } from '../types';

interface QueryControlsProps {
  metadata: GridMetadata | null;
  mode: PaginationMode;
  searchInput: string;
  filters: FilterState[];
  pageSize: number;
  includeTotal: boolean;
  loading: boolean;
  onSearchInput: (value: string) => void;
  onModeChange: (mode: PaginationMode) => void;
  onPageSizeChange: (pageSize: number) => void;
  onIncludeTotalChange: (includeTotal: boolean) => void;
  onAddFilter: (filter: FilterState) => void;
  onRemoveFilter: (index: number) => void;
}

const NO_VALUE_OPERATORS = new Set(['IsNull', 'IsNotNull']);

function prettyKey(key: string): string {
  const spaced = key.replace(/([a-z])([A-Z])/g, '$1 $2');
  return spaced.charAt(0).toUpperCase() + spaced.slice(1);
}

export default function QueryControls(props: QueryControlsProps) {
  const { metadata, mode, searchInput, filters, pageSize, includeTotal, loading } = props;

  const [draft, setDraft] = useState<FilterState>({ column: '', operator: 'Equals', value: '' });

  // Pick the first filterable column once metadata arrives.
  useEffect(() => {
    if (metadata !== null && draft.column === '') {
      const first = metadata.columns.find((column) => column.filterable);
      if (first) setDraft((d) => ({ ...d, column: first.key }));
    }
  }, [metadata, draft.column]);

  if (metadata === null) {
    return <div className="controls-placeholder">Loading query controls…</div>;
  }

  const filterableColumns = metadata.columns.filter((column) => column.filterable);
  const valueRequired = !NO_VALUE_OPERATORS.has(draft.operator);
  const canAddFilter =
    draft.column !== '' &&
    (!valueRequired || draft.value.trim() !== '') &&
    filters.length < metadata.limits.maxFilters;

  const addFilter = () => {
    if (!canAddFilter) return;
    props.onAddFilter({ column: draft.column, operator: draft.operator, value: draft.value.trim() });
    setDraft((d) => ({ ...d, value: '' }));
  };

  return (
    <section className="controls">
      <div className="controls-row">
        <input
          type="search"
          className="search-input"
          placeholder={`Search ${metadata.defaultSearchColumns.join(', ')}…`}
          value={searchInput}
          onChange={(event) => props.onSearchInput(event.target.value)}
        />

        <div className="mode-toggle" role="group" aria-label="Pagination mode">
          <button
            type="button"
            aria-pressed={mode === 'keyset'}
            className={mode === 'keyset' ? 'active' : ''}
            onClick={() => props.onModeChange('keyset')}
          >
            Keyset
          </button>
          <button
            type="button"
            aria-pressed={mode === 'offset'}
            className={mode === 'offset' ? 'active' : ''}
            onClick={() => props.onModeChange('offset')}
          >
            Page
          </button>
        </div>

        <label className="inline-control">
          Page size
          <select
            value={pageSize}
            disabled={loading}
            onChange={(event) => props.onPageSizeChange(Number(event.target.value))}
          >
            {[10, 20, 50].filter((size) => size <= metadata.limits.maxPageSize).map((size) => (
              <option key={size} value={size}>{size}</option>
            ))}
          </select>
        </label>

        <label className="inline-control" title="Runs an extra COUNT(*) — the cost this grid avoids by default">
          <input
            type="checkbox"
            checked={includeTotal}
            onChange={(event) => props.onIncludeTotalChange(event.target.checked)}
          />
          Total count
        </label>
      </div>

      <div className="controls-row">
        <div className="filter-builder">
          <select
            value={draft.column}
            onChange={(event) => setDraft((d) => ({ ...d, column: event.target.value }))}
          >
            {filterableColumns.map((column) => (
              <option key={column.key} value={column.key}>{prettyKey(column.key)}</option>
            ))}
          </select>
          <select
            value={draft.operator}
            onChange={(event) => setDraft((d) => ({ ...d, operator: event.target.value }))}
          >
            {metadata.filterOperators.map((operator) => (
              <option key={operator} value={operator}>{operator}</option>
            ))}
          </select>
          <input
            type="text"
            className="filter-value"
            placeholder={valueRequired ? 'Value' : 'No value'}
            value={draft.value}
            disabled={!valueRequired}
            onChange={(event) => setDraft((d) => ({ ...d, value: event.target.value }))}
            onKeyDown={(event) => {
              if (event.key === 'Enter') addFilter();
            }}
          />
          <button type="button" onClick={addFilter} disabled={!canAddFilter}>Add filter</button>
        </div>

        {filters.length > 0 && (
          <ul className="filter-chips">
            {filters.map((filter, index) => (
              <li key={`${filter.column}:${filter.operator}:${index}`}>
                <code>
                  {filter.column}:{filter.operator}{filter.value ? `:${filter.value}` : ''}
                </code>
                <button type="button" aria-label="Remove filter" onClick={() => props.onRemoveFilter(index)}>
                  ×
                </button>
              </li>
            ))}
          </ul>
        )}
      </div>
    </section>
  );
}