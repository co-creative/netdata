## Decisions

- **One attribute.** `[MapFromDataRecord]` produces both interfaces. A second attribute for tables would let a type be
  readable but not writable, which nobody asked for. A type that is only read never uses its table metadata.
- **`IMapToTable<T>` extends `IMapFromDataRecord<T>`**, so a missing mapper is a compile error, as for `AsEnumerable<T>()`.
- **The metadata holds .NET names and explicit `[Table]`/`[Column]` names**, not database names: the convention belongs to
  the `Db` and is known only at run time. The statements are cached per type and convention.
- **Aliases instead of `FromDb`.** The mapper reads fixed names. Where the database's name differs (ignoring case), the
  select gives the column the name the mapper reads. That needs no guess at a .NET name from a column name.
- **A tuple for a composite key** (`ITuple`), because reading the properties of an anonymous object needs reflection. Values
  are matched by position, in the order in which the type declares its keys.
