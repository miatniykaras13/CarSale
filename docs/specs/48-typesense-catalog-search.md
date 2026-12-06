# Search Auto Catalog with Typesense

**Issue** · [CarSale #48](https://github.com/miatniykaras13/CarSale/issues/48)

**Status** · Draft

## User scenarios and testing

### Find a car configuration by name (P1)

A seller who knows the vehicle name can find matching configurations without entering each specification as a separate filter.

**Independent check** · Start the stack with seeded data and call the public search through API Gateway without an access token.

- **Given** a catalog with Volkswagen Passat configurations, **when** a seller searches for `Volkswagen Pass`, **then** the results include Passat configurations and their catalog IDs.
- **Given** the same catalog, **when** a seller searches for `Volkwagen Passat`, **then** the results include Volkswagen Passat configurations.
- **Given** a seeded Passat with the matching specifications, **when** a seller searches for `vOLKSwagen pASSat b5 tDi dIEsEl mANuAl fWd sEdAn`, **then** the results include that configuration and match the results for the same query in lowercase.
- **Given** two configurations with the same brand, model, and generation but different engines, transmissions, drive types, or body types, **when** a seller searches for that vehicle, **then** the results show both IDs and their differing specifications so the seller can choose from the list.
- **Given** multiple matching configurations, **when** the seller fetches successive pages from an unchanged catalog, **then** results follow relevance order with a stable tie-breaker and each configuration appears at most once.
- **Given** a result, **when** the seller opens its ID via `GET /api/cars/{id}`, **then** Auto Catalog returns the corresponding configuration with its full details.

### Reflect catalog changes in search (P1)

A catalog administrator can maintain the catalog through the existing API. Search reflects committed changes, including changes to the specification names shown in results.

**Independent check** · In a disposable stack, rename a seeded brand or model using the existing admin API. Once the index refreshes, search for the new name and verify the corresponding configurations carry it. Delete a configuration, then verify its ID disappears from the search results. Repeat with a parent deletion that cascades to configurations.

- **Given** a change to an engine or another specification shown in the results, **when** the indexer publishes a snapshot with that change, **then** the updated value appears for each affected configuration.
- **Given** a create, rename, and delete committed before the same catalog snapshot, **when** the indexer publishes that snapshot, **then** all three changes appear in the same index version.
- **Given** a catalog change committed after the indexer takes its snapshot, **when** a later cycle publishes a snapshot that includes the change, **then** search reflects the change.

### Recover the search index (P1)

An operator can restore search from the current catalog after a Typesense outage or loss of the search collection.

**Independent check** · Stop Typesense, commit a catalog change, and check that the search returns `503` while catalog reads and writes work. Restore Typesense and verify the committed change appears in search. Repeat with an empty Typesense data volume and the existing PostgreSQL data.

### Edge cases

- A missing or whitespace-only `q` produces a `400` validation response. Leading and trailing whitespace is trimmed for a valid query.
- A page number below 1 or a page size outside 1–100 produces a `400` validation response.
- A valid query with zero matches produces `200` with an empty result page.
- Search returns `503` while Typesense is unreachable or before the initial index is ready.
- After a temporary connection failure, the search index converges to the current catalog, including deletions committed during the outage.

## Requirements

### Functional requirements

- **FR-001** · Expose public `GET /api/cars/search` through API Gateway and document it in Auto Catalog's OpenAPI. Accept `q`, `pageNumber` (default 1), and `pageSize` (default 5, maximum 100).
- **FR-002** · Use Typesense to match `q` case-insensitively across all text specifications returned in search: brand, model, generation, engine name, fuel type, transmission type, drive type, and body type. A single query may combine words from multiple specifications. Support partial final words and common single-character typos in names. Order results by relevance with a stable tie-breaker.
- **FR-003** · Return one result per matching configuration. Include its catalog GUID (`id`), brand, model, generation, transmission type, drive type, and body type names, plus an engine summary with its name, fuel type name, and horsepower. Full details, including engine volume, are available at `GET /api/cars/{id}`. The existing `/api/cars` list retains its filters, sorting, pagination defaults, and response contract and uses the shared maximum page size of 100.
- **FR-004** · Populate the search index from PostgreSQL, including existing databases and seeded configurations. Each indexed document represents a configuration and uses its catalog ID.
- **FR-005** · Refresh the index after committed changes to the configuration set or any field returned by search, including changes to shared specifications. Remove deleted configurations, including those removed by cascading deletes. Repeated refreshes produce a single document per configuration.
- **FR-006** · Keep PostgreSQL as the source of truth. Catalog reads and writes remain available during a Typesense outage. Once Typesense becomes available, rebuild or reconcile the index using current PostgreSQL data.
- **FR-007** · Include Typesense in the local Compose stack. Compose waits for the Typesense `/health` endpoint to return `200` before starting Auto Catalog. After startup, Auto Catalog handles Typesense outages as described in FR-006. Auto Catalog connects to Typesense server-side with deployment-provided credentials. Enable an operator to diagnose indexing failures from Auto Catalog logs.

### Key entities

- **Car configuration** · A catalog record with a stable GUID and references to its brand, model, generation, and other vehicle specifications.
- **Search document** · A rebuildable projection of one configuration, keyed by its catalog GUID. It provides the searchable text from FR-002 and the display values from FR-003 so Auto Catalog can build the search response directly from Typesense.

## Search index refresh and recovery

Auto Catalog runs a background indexer after PostgreSQL initialization and seeding. The proposed refresh cadence is 30 seconds, with one rebuild at a time per catalog. Measure commit-to-search latency in the local stack against SC-002.

1. **Read the catalog.** Take a consistent PostgreSQL snapshot of the configuration IDs and the fields in FR-003, including values from shared specification tables. If the projection is read in multiple queries, use a single `REPEATABLE READ` transaction. Each cycle includes the changes committed before its snapshot. A change committed after that point can appear in the next cycle.
2. **Build the inactive collection.** Search uses the Typesense alias `cars`, which points to either `cars_a` or `cars_b`. Resolve the current alias target before choosing the inactive collection. If the alias is missing, use `cars_a` for the first build. Recreate the chosen collection and bulk-import one document per configuration, using its catalog GUID as the document ID. A full snapshot also removes configurations deleted directly or by a cascade. The indexer may skip the rebuild if it has verified that the snapshot matches an existing active collection.
3. **Publish the completed collection.** Check the import result for every document before switching `cars` to the new collection. Queries use the previously published collection during a regular rebuild. After a successful switch, the former active collection can be reused in a later cycle. The index uses at most two physical collections. The previous version is available for rollback until its collection is reused.
4. **Recover from failures.** If the import fails, keep the current alias target, log the failure, and retry with a fresh PostgreSQL snapshot. If the alias update result is uncertain, resolve the alias before reusing either collection. While Typesense is unreachable or a complete active collection is unavailable, the search route returns `503`. Catalog reads and writes continue through PostgreSQL. If Typesense data is lost, the indexer builds and publishes the index from the current catalog.

## Success criteria

- **SC-001** · Seeded prefix, typo, and mixed-case queries find the expected configurations, and their IDs resolve to the matching full catalog records.
- **SC-002** · In a healthy local stack, a committed create, update to a field returned by search, or delete appears in search within 60 seconds.
- **SC-003** · With Typesense stopped, search returns `503` and direct catalog reads and writes succeed. After restarting Typesense, search reflects changes made during the outage. With an empty Typesense volume, search repopulates from the existing PostgreSQL database.

## Scope and assumptions

- **In scope** · Public configuration search, initial indexing, refresh and recovery, local Compose setup, API documentation, and verification of existing catalog routes.
- **Out of scope** · Advertisement text search ([#88](https://github.com/miatniykaras13/CarSale/issues/88)), the RabbitMQ transactional outbox ([#90](https://github.com/miatniykaras13/CarSale/issues/90)), frontend search UI, and transliteration.
- **Assumptions** · Search uses its own route with relevance and pagination. Engine horsepower is a numeric display value. The 60-second freshness target applies to the healthy local stack.
- **Open questions** · Confirm the separate search route, first-release display fields, and proposed freshness target.

## References

- [Typesense search parameters](https://typesense.org/docs/30.0/api/search.html)
- [Synchronizing data into Typesense](https://typesense.org/docs/guide/syncing-data-into-typesense.html)
- [Typesense collection aliases](https://typesense.org/docs/30.0/api/collection-alias.html)
- [Typesense bulk document import](https://typesense.org/docs/30.0/api/documents.html#index-multiple-documents)
- [PostgreSQL transaction isolation](https://www.postgresql.org/docs/17/transaction-iso.html)
