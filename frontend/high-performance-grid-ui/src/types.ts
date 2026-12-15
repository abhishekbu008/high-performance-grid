/// <reference types="vite/client" />

/** One grid row — mirrors Core's GridRowDto (camelCase over the wire). */
export interface GridRow {
  registrationId: number;
  mainEntityId: number;
  organizationId: number;
  providerId: number | null;
  categoryId: number;
  mainEntityName: string;
  categoryName: string;
  organizationName: string;
  providerName: string | null;
  status: string;
  /** ISO-8601 string; kept as a string so keyset cursors round-trip without precision loss. */
  registrationDate: string;
  childCount: number;
  transactionTotal: number;
}

/** Mirrors Core's PagedResult<T> (hasNextPage is computed server-side). */
export interface PagedResult<T> {
  items: T[];
  page: number;
  pageSize: number;
  totalCount: number | null;
  hasNextPage: boolean;
}

export type GridColumnType = 'string' | 'int64' | 'decimal' | 'datetime';

/** Mirrors the API's /api/metadata/filters column entries (no SqlExpression — never exposed). */
export interface GridColumnMeta {
  key: string;
  type: GridColumnType;
  searchable: boolean;
  sortable: boolean;
  filterable: boolean;
  defaultSearch: boolean;
}

/** Mirrors the API's /api/metadata/filters envelope. */
export interface GridMetadata {
  columns: GridColumnMeta[];
  defaultSearchColumns: string[];
  filterOperators: string[];
  sortDirections: string[];
  defaultSort: { column: string; direction: string }[];
  limits: {
    maxPageSize: number;
    maxFilters: number;
    maxSorts: number;
    maxSearchColumns: number;
    maxSearchLength: number;
  };
}

export type PaginationMode = 'keyset' | 'offset';

export interface SortState {
  column: string;
  direction: 'asc' | 'desc';
}

export interface FilterState {
  column: string;
  operator: string;
  value: string;
}

/** Keyset cursor carried as raw strings from the last loaded row. */
export interface KeysetCursor {
  afterDate: string;
  afterId: number;
}

/** Full client-side query state; every control produces a new object (single fetch effect). */
export interface QueryState {
  mode: PaginationMode;
  search: string;
  /** Columns the search applies to; empty = global search (server defaults). */
  searchColumns: string[];
  filters: FilterState[];
  sort: SortState | null;
  page: number;
  pageSize: number;
  includeTotal: boolean;
  cursor: KeysetCursor | null;
}