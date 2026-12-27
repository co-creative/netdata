using System.Globalization;

namespace Net.Code.ADONet;

using static DBNullHelper;

/// <summary>
/// Class for runtime type conversion, including DBNull.Value to/from null. Supports reference types,
/// value types and nullable value types
/// </summary>
/// <typeparam name="T"></typeparam>
public static class ConvertTo<T>
{
    // ReSharper disable once StaticFieldInGenericType
    // clearly we *want* a static field for each instantiation of this generic class...
    /// <summary>
    /// The actual conversion method. Converts an object to any type using standard casting functionality,
    /// taking into account null/nullable types and avoiding DBNull issues. This method is set as a delegate
    /// at runtime (in the static constructor).
    /// </summary>
    public static readonly Func<object?, T?> From;

    static ConvertTo() =>
        // Sets the From delegate, depending on whether T is a reference type, a nullable value type or a value type.
        From = CreateConvertFunction(typeof(T));

    private static Func<object?, T?> CreateConvertFunction(Type type) => type switch
    {
        Type t when !t.IsValueType => ConvertRefType,
        Type t when Nullable.GetUnderlyingType(t) is { } underlying => value => ConvertNullableValueType(value, underlying),
        _ => ConvertValueType
    };

    // T is Nullable<U>: a boxed U unboxes to Nullable<U>, so no generic method over U is needed
    // (which would require runtime code generation, MakeGenericMethod, and break AOT).
    private static T? ConvertNullableValueType(object? value, Type underlyingType)
        => value switch
        {
            _ when IsNull(value) => default,
            T t => t, // fast path: a boxed U matches Nullable<U>
            _ => (T)Converter.Convert(value!, underlyingType)
        };

    private static T? ConvertRefType(object? value) => IsNull(value) ? default : ConvertPrivate(value!);

    private static T ConvertValueType(object? value) => IsNull(value) ? throw new NullReferenceException($"Value is DbNull (NULL), which cannot be converted to the non-nullable value type {typeof(T).Name}. Use {typeof(T).Name}? instead.") : ConvertPrivate(value!);

    private static T ConvertPrivate(object value) => value switch
    {
        // already the requested type: no conversion needed
        T t => t,
        _ => (T)Converter.Convert(value, typeof(T))
    };
}

internal static class Converter
{
    /// <summary>
    /// Converts a non-null value to the given (non-nullable) type
    /// </summary>
    public static object Convert(object value, Type targetType) => value switch
    {
        // already the requested type: no conversion needed. This also covers types that do not
        // implement IConvertible (DateTimeOffset, Guid, byte[], ...), which Convert.ChangeType rejects.
        _ when targetType.IsInstanceOfType(value) => value,
        _ when targetType.IsEnum => ConvertToEnum(value, targetType),
        // DateTimeOffset is not IConvertible; same conversion as DataRecordGetterExtensions.GetDateTimeOffset
        DateTime d when targetType == typeof(DateTimeOffset) => new DateTimeOffset(d),
        DateOnly or TimeOnly or DateTime or TimeSpan when ConvertDateOrTime(value, targetType) is { } converted => converted,
        string s when ConvertText(s, targetType) is { } converted => converted,
        // a Guid stored as 16 bytes (Oracle RAW(16), MySQL BINARY(16))
        byte[] { Length: 16 } bytes when targetType == typeof(Guid) => new Guid(bytes),
        // Invariant: a database value does not depend on the culture of the thread. With the current culture, the text
        // '12.50' (how SQLite stores a decimal) is 1250 where the comma is the decimal separator.
        _ => System.Convert.ChangeType(value, targetType, CultureInfo.InvariantCulture)
    };

    // DateOnly and TimeOnly are not IConvertible, so Convert.ChangeType cannot map them to or from
    // DateTime/TimeSpan. Npgsql (since v10) returns DateOnly for 'date' and TimeOnly for 'time' columns,
    // while most other providers return DateTime and TimeSpan.
    private static object? ConvertDateOrTime(object value, Type targetType) => value switch
    {
        DateOnly d when targetType == typeof(DateTime) => d.ToDateTime(TimeOnly.MinValue),
        DateTime d when targetType == typeof(DateOnly) => DateOnly.FromDateTime(d),
        TimeOnly t when targetType == typeof(TimeSpan) => t.ToTimeSpan(),
        TimeSpan t when targetType == typeof(TimeOnly) => TimeOnly.FromTimeSpan(t),
        _ => null
    };

    // SQLite has no types for these, so its providers write them as text; none of them is IConvertible.
    private static object? ConvertText(string text, Type targetType) =>
        targetType == typeof(Guid) ? Guid.Parse(text)
        // through DateTime, because the text can have a time
        : targetType == typeof(DateOnly) ? DateOnly.FromDateTime(DateTime.Parse(text, CultureInfo.InvariantCulture))
        : targetType == typeof(TimeOnly) ? TimeOnly.Parse(text, CultureInfo.InvariantCulture)
        : targetType == typeof(TimeSpan) ? TimeSpan.Parse(text, CultureInfo.InvariantCulture)
        // without an offset it is UTC, as Microsoft.Data.Sqlite reads it
        // '1' and '0' in a text column, as SQLite's providers write a bool there
        : targetType == typeof(bool) && long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number) ? number != 0
        : targetType == typeof(DateTimeOffset) ? DateTimeOffset.Parse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal)
        : null;

    // Enums: strings are parsed by name (case-insensitive), numeric values are converted
    // to the underlying integral type first (e.g. Int64 from SQLite into an int-based enum).
    private static object ConvertToEnum(object value, Type enumType) => value switch
    {
        string s => Enum.Parse(enumType, s, ignoreCase: true),
        _ => Enum.ToObject(enumType, System.Convert.ChangeType(value, Enum.GetUnderlyingType(enumType), CultureInfo.InvariantCulture))
    };
}
