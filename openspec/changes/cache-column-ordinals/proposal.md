## Why

A generated mapper calls `GetOrdinal` for every column on every row. The columns of a result set do not change between its
rows, so all calls after the first row are wasted. Measured against 8.0.0 (see `design.md`), one lookup per result set
makes reading 1000 rows of 13 columns take 75% less time on PostgreSQL, 23% on SQL Server and 14% on SQLite. A single row costs
the same as before.

## What Changes

- `IMapFromDataRecord<T>` gets a second `Map`, with a default implementation:

  ```csharp
  static virtual T Map(IDataRecord record, ReadOnlySpan<int> ordinals) => T.Map(record);
  ```

- The source generator implements it, and the generic read methods look the ordinals up once per result set and call it.
- Callers change nothing: `db.Sql(sql).AsEnumerable<Product>()` gets faster after an update and a rebuild.

## Capabilities

### Modified Capabilities

- `row-mapping`: the generic read methods look up column positions once per result set.

## Impact

- **Public API:** one new interface member with a default, so 8.1. An assembly built with 8.0, or a type that implements the
  interface by hand, keeps working and keeps its lookup per row.
- **Providers:** the same results on all six; the gain depends on the provider's `GetOrdinal`. MySQL, Oracle and DB2 are not
  measured.
- **Trimming, AOT, dependencies, targets:** no change.
- **Docs:** `SOURCE_GENERATOR.md`, which says that the ordinals are looked up for every row, and the release notes.

## Non-goals

- `ProductMapper.ToProduct(record)`, also when passed as a mapping function, still looks up ordinals per row: it gets one
  record and cannot know that the next one has the same columns.
- No cache across queries. An earlier version did that, and mapped wrong values when the column order differed.
