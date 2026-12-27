## Why

The CRUD helpers and `BulkCopy` are the last mapping code that uses reflection. They are not safe for trimming or Native
AOT, and they read rows by other rules than `AsEnumerable<T>()`. 8.0 is the release in which breaking them is allowed.

## What Changes

- The source generator writes the table, key and columns of every `partial` `[MapFromDataRecord]` type, as
  `IMapToTable<T>`.
- **BREAKING**: the CRUD helpers and `BulkCopy` require `T : IMapToTable<T>`, and read rows with the generated mapper.
- **BREAKING**: `SelectOne` takes the key value, or a tuple for a composite key; no object with key properties.
- **BREAKING**: `MappingConvention.FromDb` is removed, with the reflection mapping that used it.

## Capabilities

### New Capabilities

None.

### Modified Capabilities

- `crud-helpers`: generated metadata, trimming and AOT, keys, column aliases.
- `mapping-validation`: the CRUD helpers use the generated mapper, so there is no separate reflection mapping.

## Impact

Library, source generator, tests, samples and documentation. `WithParameters(object)` and table-valued parameters keep
using reflection. All providers: only the select statements change, and only where the naming conventions differ.
