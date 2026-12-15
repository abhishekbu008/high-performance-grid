# Indexing strategy

Every index lives in `database/indexes/01_create_indexes.sql` (idempotent
`IF NOT EXISTS` guards, purpose comments inline). Principles applied:

1. **Equality columns before range/sort columns** in composites.
2. **Covering `INCLUDE` columns** so hot grid reads answer from the index alone.
3. **Prefix search only** (`LIKE 'term%'` can seek; `'%term'` cannot). The
   global search ORs one LIKE per searchable column — **every OR branch needs
   a usable index** or the optimizer degrades to scans (the CategoryName fix
   below). Full-text is the substring-search upgrade path, but the FT engine
   does not exist on Linux SQL Server — optional scripts + porting guide:
   [`full-text-search.md`](full-text-search.md).
4. Index the **read model**, not the source tables, for grid queries — the grid
   is what the API actually scans.

## Index inventory

### Read model (`RegistrationGrid`)

| Index | Columns | Purpose |
|---|---|---|
| `IX_RegistrationGrid_MainEntityId` | `MainEntityId` | Entity-scoped reads after an entity update |
| `IX_RegistrationGrid_OrganizationId_RegistrationDate` | `(OrganizationId, RegistrationDate)` INCLUDE `MainEntityName, ProviderName, Status, ChildCount, TransactionTotal` | Org-filtered grid pages answered from the index alone (no key lookups) |
| `IX_RegistrationGrid_Status_RegistrationDate` | `(Status, RegistrationDate)` INCLUDE `MainEntityName, OrganizationName` | Status-filtered pages in date order — the classic "filter + sort" grid pattern |
| `IX_RegistrationGrid_RegistrationDate` | `RegistrationDate` INCLUDE `Status, MainEntityName` | Default ordering + **keyset seeks** (`RegistrationDate DESC, RegistrationId DESC`; the clustered PK supplies RegistrationId as tiebreaker) |
| `IX_RegistrationGrid_MainEntityName` | `MainEntityName` | Prefix search on entity name |
| `IX_RegistrationGrid_OrganizationName` | `OrganizationName` | Prefix search on organization name |
| `IX_RegistrationGrid_ProviderName` | `ProviderName` | Prefix search on provider name |
| `IX_RegistrationGrid_CategoryName` | `CategoryName` | Prefix search on category name — **completes the searchable set so the global-search OR is fully seekable** (index union instead of 13 scans; ~2 s → 2–18 ms for selective terms at 1M rows) |

The keyset index is the load-bearing one: measured 0.85 ms/page flat at 1M rows
versus ~1 s for deep OFFSET pages ([`performance-results.md`](performance-results.md)).

### Source tables

| Index | Columns | Purpose |
|---|---|---|
| `IX_MainEntity_CategoryId` | `CategoryId` | Category EXISTS filtering |
| `IX_MainEntity_Name` | `Name` | Prefix search on entity name |
| `IX_Category_Name` / `IX_Organization_Name` / `IX_Provider_Name` | `Name` | Reference lookups by name |
| `IX_OrganizationProvider_OrganizationId` | `(OrganizationId)` INCLUDE `ProviderId` | Org → providers without key lookups |
| `IX_OrganizationProvider_ProviderId` | `(ProviderId)` INCLUDE `OrganizationId` | Provider → orgs without key lookups |
| `IX_ChildRecord_MainEntityId` | `(MainEntityId)` INCLUDE `Amount` | Aggregate maintenance reads from the index alone |
| `IX_TransactionRecord_MainEntityId` | `(MainEntityId)` INCLUDE `Amount` | Same covering pattern for transactions |
| `IX_MainEntityRegistration_MainEntityId` | `MainEntityId` | Registrations by entity (EXISTS filtering) |
| `IX_MainEntityRegistration_OrganizationId` | `OrganizationId` | Registrations by org; org reassignment |
| `IX_MainEntityRegistration_ProviderId` | `ProviderId` | Registrations by provider; provider assign/unassign |
| `IX_MainEntityRegistration_RegistrationDate` | `(RegistrationDate)` INCLUDE `Status` | Date-ordered source queries / keyset on source |
| `IX_MainEntityRegistration_Status_RegistrationDate` | `(Status, RegistrationDate)` | Status + date source queries (equality first) |

## Measured behavior at 1M rows

- Keyset seek (default ordering): **0.80 ms** — pure index seek + 51-row fetch.
- Date-range filter (~1 month of a 2-year spread): **5.96 ms** — index range scan.
- Status equality (~25% of rows): **24.4 ms** — large result set dominates.
- `mainEntityName ASC` sort: **90.9 ms** — sort column is indexed but the full
  ordering still touches many rows.
- 5-column prefix search: **131.6 ms** → **35.9 ms** after adding
  `IX_RegistrationGrid_CategoryName`. An unindexed OR branch forced scans
  (13 scans / 28,460 logical reads for a 1-match term, ~1.9–2.1 s via the API);
  with every branch indexed SQL Server uses an index union and selective terms
  answer in 2–18 ms ([`full-text-search.md`](full-text-search.md)).
- Deep OFFSET page: **999.5 ms** — SQL Server scans and discards
  `OFFSET × PageSize` rows; this is the cost keyset pagination eliminates.