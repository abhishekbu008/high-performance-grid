import { useEffect, useRef, useState } from 'react';
import { ApiError, fetchGridPage, fetchMetadata } from './api';
import type { GridQueryParams } from './api';
import type { FilterState, GridMetadata, GridRow, PaginationMode, QueryState, SortState } from './types';
import GridTable from './components/GridTable';
import QueryControls from './components/QueryControls';

const INITIAL_QUERY: QueryState = {
  mode: 'keyset',
  search: '',
  searchColumns: [],
  filters: [],
  sort: null,
  page: 1,
  pageSize: 20,
  includeTotal: false,
  cursor: null,
};

function buildParams(query: QueryState): GridQueryParams {
  const params: GridQueryParams = {
    pageSize: query.pageSize,
    includeTotal: query.includeTotal || undefined,
  };

  if (query.search.trim()) params.search = query.search.trim();

  // Empty selection = global search (server defaults); never send an empty list.
  if (query.searchColumns.length > 0) params.searchColumns = [...query.searchColumns];

  if (query.sort) {
    params.sort = [query.sort.direction === 'desc' ? `-${query.sort.column}` : query.sort.column];
  }

  for (const filter of query.filters) {
    const takesValue = filter.operator !== 'IsNull' && filter.operator !== 'IsNotNull';
    const token = takesValue && filter.value
      ? `${filter.column}:${filter.operator}:${filter.value}`
      : `${filter.column}:${filter.operator}`;
    params.filter = [...(params.filter ?? []), token];
  }

  if (query.mode === 'keyset' && query.cursor) {
    params.afterDate = query.cursor.afterDate;
    params.afterId = query.cursor.afterId;
  } else {
    params.page = query.page;
  }

  return params;
}
export default function App() {
  const [metadata, setMetadata] = useState<GridMetadata | null>(null);
  const [query, setQuery] = useState<QueryState>(INITIAL_QUERY);
  const [searchInput, setSearchInput] = useState('');
  const [rows, setRows] = useState<GridRow[]>([]);
  const [totalCount, setTotalCount] = useState<number | null>(null);
  const [hasNextPage, setHasNextPage] = useState(false);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [notice, setNotice] = useState<string | null>(null);
  const [elapsedMs, setElapsedMs] = useState<number | null>(null);

  // Set right before a "load more" so the fetch effect appends instead of resets.
  const appendRef = useRef(false);

  // Metadata once on mount (drives columns, operators, limits).
  useEffect(() => {
    fetchMetadata()
      .then(setMetadata)
      .catch((err: unknown) =>
        setError(err instanceof ApiError ? err.message : 'Failed to load grid metadata.'));
  }, []);

  // Debounced search commit (350 ms); no-op when unchanged.
  useEffect(() => {
    const timer = setTimeout(() => {
      const trimmed = searchInput.trim();
      setQuery((q) => (q.search === trimmed ? q : { ...q, search: trimmed, page: 1, cursor: null }));
    }, 350);
    return () => clearTimeout(timer);
  }, [searchInput]);

  // Auto-dismiss notices.
  useEffect(() => {
    if (!notice) return;
    const timer = setTimeout(() => setNotice(null), 6000);
    return () => clearTimeout(timer);
  }, [notice]);

  // Single fetch effect: runs on every query change; in-flight requests are
  // aborted via the cleanup so late responses can never clobber newer ones.
  useEffect(() => {
    const controller = new AbortController();
    const append = appendRef.current;
    appendRef.current = false;

    setLoading(true);
    setError(null);
    const started = performance.now();

    fetchGridPage(buildParams(query), controller.signal)
      .then((paged) => {
        if (controller.signal.aborted) return;
        setRows((previous) => (append ? [...previous, ...paged.items] : paged.items));
        setTotalCount(paged.totalCount);
        setHasNextPage(paged.hasNextPage);
        setElapsedMs(Math.round(performance.now() - started));
      })
      .catch((err: unknown) => {
        if (controller.signal.aborted) return;
        setError(err instanceof ApiError ? err.message : 'Unexpected error loading the grid.');
      })
      .finally(() => {
        if (!controller.signal.aborted) setLoading(false);
      });

    return () => controller.abort();
  }, [query]);
  const handleSort = (column: string) => {
    let sort: SortState | null;
    if (!query.sort || query.sort.column !== column) sort = { column, direction: 'asc' };
    else if (query.sort.direction === 'asc') sort = { column, direction: 'desc' };
    else sort = null;

    if (query.mode === 'keyset' && sort) {
      // Keyset pagination is only defined for the default ordering.
      setNotice('Switched to page mode — keyset pagination requires the default ordering.');
      setQuery({ ...query, mode: 'offset', sort, page: 1, cursor: null });
    } else {
      setQuery({ ...query, sort, page: 1, cursor: null });
    }
  };

  const handleModeChange = (mode: PaginationMode) => {
    if (mode === query.mode) return;
    if (mode === 'keyset' && query.sort) {
      setNotice('Sort cleared — keyset pagination requires the default ordering.');
      setQuery({ ...query, mode, sort: null, page: 1, cursor: null });
    } else {
      setQuery({ ...query, mode, page: 1, cursor: null });
    }
  };

  const handleLoadMore = () => {
    const last = rows[rows.length - 1];
    if (!last || !hasNextPage || loading) return;
    appendRef.current = true;
    setQuery((q) => ({ ...q, cursor: { afterDate: last.registrationDate, afterId: last.registrationId } }));
  };

  const handlePageChange = (page: number) => setQuery((q) => ({ ...q, page, cursor: null }));

  const handleAddFilter = (filter: FilterState) =>
    setQuery((q) => ({ ...q, filters: [...q.filters, filter], page: 1, cursor: null }));

  const handleRemoveFilter = (index: number) =>
    setQuery((q) => ({ ...q, filters: q.filters.filter((_, i) => i !== index), page: 1, cursor: null }));

  const handleSearchColumnsChange = (searchColumns: string[]) =>
    setQuery((q) => {
      const unchanged = q.searchColumns.length === searchColumns.length
        && q.searchColumns.every((column, index) => column === searchColumns[index]);
      return unchanged ? q : { ...q, searchColumns, page: 1, cursor: null };
    });

  const statusText = loading
    ? 'Loading…'
    : `${rows.length} row${rows.length === 1 ? '' : 's'}` +
      (totalCount !== null ? ` of ${totalCount}` : '') +
      (elapsedMs !== null ? ` · ${elapsedMs} ms` : '');

  return (
    <div className="app">
      <header className="app-header">
        <div>
          <h1>HighPerformanceGrid</h1>
          <p className="app-subtitle">
            Server-side grid over the denormalized <code>RegistrationGrid</code> read model
          </p>
        </div>
        <span className={`mode-badge mode-${query.mode}`}>
          {query.mode === 'keyset' ? 'Keyset pagination' : 'Offset pagination'}
        </span>
      </header>

      {error !== null && <div className="banner banner-error">{error}</div>}
      {notice !== null && <div className="banner banner-notice">{notice}</div>}

      <QueryControls
        metadata={metadata}
        mode={query.mode}
        searchInput={searchInput}
        searchColumns={query.searchColumns}
        filters={query.filters}
        pageSize={query.pageSize}
        includeTotal={query.includeTotal}
        loading={loading}
        onSearchInput={setSearchInput}
        onSearchColumnsChange={handleSearchColumnsChange}
        onModeChange={handleModeChange}
        onPageSizeChange={(pageSize) => setQuery((q) => ({ ...q, pageSize, page: 1, cursor: null }))}
        onIncludeTotalChange={(includeTotal) => setQuery((q) => ({ ...q, includeTotal }))}
        onAddFilter={handleAddFilter}
        onRemoveFilter={handleRemoveFilter}
      />

      <GridTable metadata={metadata} rows={rows} sort={query.sort} loading={loading} onSort={handleSort} />

      <footer className="grid-footer">
        <span className="status-strip">{statusText}</span>
        {query.mode === 'keyset' ? (
          <button type="button" className="load-more" onClick={handleLoadMore} disabled={loading || !hasNextPage}>
            Load more
          </button>
        ) : (
          <span className="pager">
            <button type="button" onClick={() => handlePageChange(query.page - 1)} disabled={loading || query.page <= 1}>
              Previous
            </button>
            <span className="pager-page">Page {query.page}</span>
            <button type="button" onClick={() => handlePageChange(query.page + 1)} disabled={loading || !hasNextPage}>
              Next
            </button>
          </span>
        )}
      </footer>
    </div>
  );
}