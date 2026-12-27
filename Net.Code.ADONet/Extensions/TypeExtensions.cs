namespace Net.Code.ADONet;

internal static class TypeExtensions
{
    extension(Type type)
    {
        public Type GetUnderlyingType()
            => Nullable.GetUnderlyingType(type) ?? type;
    }

    // Only public, non-static, non-indexer accessors. A public property can have a non-public getter
    // (e.g. { private get; set; }); such accessors are skipped.
    internal static bool IsReadable(PropertyInfo p)
        => p.GetMethod is { IsPublic: true, IsStatic: false } && p.GetIndexParameters().Length == 0;
}
