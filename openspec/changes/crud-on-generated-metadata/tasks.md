## 1. Library and generator

- [x] 1.1 `IMapToTable<T>`, `TableMapping<T>`, `TableColumn<T>`, written by the generator
- [x] 1.2 CRUD helpers and `BulkCopy` on the metadata; reflection mapping and `FromDb` removed
- [x] 1.3 Tests: metadata, statements, aliases, keys, round trips
- [x] 1.4 Compatibility suppressions for the intended breaks

## 2. Documentation

- [x] 2.1 Guides, migration guide, agent guide and release notes

## 3. Verification

- [x] 3.1 A program published with Native AOT uses every CRUD helper, without warnings from the library
- [ ] 3.2 Integration tests on all five databases in CI
- [ ] 3.3 Released in a preview and retested by the preview tester
