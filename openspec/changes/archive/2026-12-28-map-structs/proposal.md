## Why

`[MapFromDataRecord]` accepts classes and records, also `record class`, but not structs, so since 8.0 a struct can only be
read with a mapping function. For a small type and many rows, a struct saves an allocation for each row.

## What Changes

- `[MapFromDataRecord]` is allowed on a `struct` and a `record struct`, `readonly` or not. They get the same mapper and
  interfaces, so the read methods, the CRUD helpers, `BulkCopy`, the analyzer and `netsql check` accept them.
- A `ref struct` is error ADONET006.
- `SelectOne` returns the default value of a struct when there is no row. `T?` means nothing else for a type parameter that
  can be both; another method for structs is not worth it.

## Capabilities

### Modified Capabilities

- `row-mapping`: the types that get a mapper.
