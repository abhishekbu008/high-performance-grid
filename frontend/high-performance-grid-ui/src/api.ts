import type { GridMetadata, GridRow, PagedResult } from './types';

/** Thrown for any non-2xx response; message carries the API's structured error. */
export class ApiError extends Error {
  readonly status: number;

  constructor(message: string, status: number) {
    super(message);
    this.status = status;
  }
}

async function getJson<T>(url: string, signal?: AbortSignal): Promise<T> {
  const response = await fetch(url, { signal });

  if (!response.ok) {
    // The API maps validation failures to 400 { errors: [...] } and procedure
    // domain errors to 400 { error }; surface those messages to the user.
    let message = `Request failed (${response.status})`;
    try {
      const body: unknown = await response.json();
      if (body !== null && typeof body === 'object') {
        const record = body as Record<string, unknown>;
        if (Array.isArray(record.errors)) message = record.errors.join(' ');
        else if (typeof record.error === 'string') message = record.error;
      }
    } catch {
      // Non-JSON error body — keep the default message.
    }
    throw new ApiError(message, response.status);
  }

  return (await response.json()) as T;
}

export function fetchMetadata(signal?: AbortSignal): Promise<GridMetadata> {
  return getJson<GridMetadata>('/api/metadata/filters', signal);
}

export interface GridQueryParams {
  search?: string;
  /** Search scope: only these columns are searched. Omitted/empty = server defaults (global). */
  searchColumns?: string[];
  sort?: string[];
  filter?: string[];
  page?: number;
  pageSize?: number;
  includeTotal?: boolean;
  afterDate?: string;
  afterId?: number;
}

export function fetchGridPage(params: GridQueryParams, signal?: AbortSignal): Promise<PagedResult<GridRow>> {
  const query = new URLSearchParams();

  if (params.search) query.set('search', params.search);
  // Repeated searchColumns params (the API accepts repeated or CSV tokens).
  params.searchColumns?.forEach((column) => query.append('searchColumns', column));
  params.sort?.forEach((token) => query.append('sort', token));
  params.filter?.forEach((token) => query.append('filter', token));
  if (params.includeTotal) query.set('includeTotal', 'true');

  const isKeyset = params.afterDate !== undefined && params.afterId !== undefined;
  if (isKeyset) {
    // Pass the cursor dates through verbatim (ISO string from the previous
    // response) — re-parsing through Date would risk precision loss.
    query.set('afterDate', params.afterDate!);
    query.set('afterId', String(params.afterId));
  } else {
    query.set('page', String(params.page ?? 1));
  }

  query.set('pageSize', String(params.pageSize ?? 20));

  return getJson<PagedResult<GridRow>>(`/api/registrations?${query.toString()}`, signal);
}