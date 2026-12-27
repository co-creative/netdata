namespace Net.Code.ADONet;

// Which column types a property accepts. netsql links this file, for the same answer from netsql check.
internal static partial class MappingValidation
{
    private enum Category { Unknown, Numeric, Text, DateAndTime, Boolean, Binary, Guid }

    /// <summary>
    /// Whether a field of type <paramref name="fieldType"/> can be read into a property of type
    /// <paramref name="propertyType"/>: both in the same category, or one of the conversions that providers or
    /// the getters of the library make. Types outside the known categories are compatible.
    /// </summary>
    internal static bool IsCompatible(Type fieldType, Type propertyType)
    {
        propertyType = Nullable.GetUnderlyingType(propertyType) ?? propertyType;
        var field = CategoryOf(fieldType);
        if (field == Category.Unknown)
            return true;
        if (propertyType.IsEnum)
            return field is Category.Numeric or Category.Text;
        var property = CategoryOf(propertyType);
        if (property == Category.Unknown || property == field)
            return true;
        return (field, property) switch
        {
            (Category.Numeric, Category.Boolean) => true,
            (Category.Boolean, Category.Numeric) => true,
            (Category.Binary, Category.Guid) => true,
            (Category.Text, Category.Guid or Category.DateAndTime) => true,
            _ => false
        };
    }

    /// <summary>
    /// False for two date or time types without a conversion: a time has no date, and a value with an offset does not say
    /// which DateTime it is, although Oracle's provider converts it.
    /// </summary>
    internal static bool IsReadableDate(Type fieldType, Type propertyType, bool convertsOffset = false)
    {
        propertyType = Nullable.GetUnderlyingType(propertyType) ?? propertyType;
        if (CategoryOf(fieldType) != Category.DateAndTime || CategoryOf(propertyType) != Category.DateAndTime || fieldType == propertyType)
            return true;
        return (convertsOffset || fieldType != typeof(DateTimeOffset)) && IsTime(fieldType) == IsTime(propertyType);

        static bool IsTime(Type type) => type == typeof(TimeSpan) || type == typeof(TimeOnly);
    }

    /// <summary>
    /// Whether both types are numeric and a value of <paramref name="fieldType"/> does not always fit
    /// <paramref name="propertyType"/> exactly. False for property types the generated mapper does not read.
    /// </summary>
    internal static bool IsNarrowing(Type fieldType, Type propertyType)
    {
        propertyType = Nullable.GetUnderlyingType(propertyType) ?? propertyType;
        if (fieldType == propertyType || CategoryOf(fieldType) != Category.Numeric)
            return false;
        var from = Type.GetTypeCode(fieldType);
        // an integer column of any width: enums are often smaller than their column, and the read is checked
        if (propertyType.IsEnum)
            return !IsInteger(from);
        return Type.GetTypeCode(propertyType) switch
        {
            // PostgreSQL has no one-byte integer, so a byte property needs a smallint column; the read is checked
            TypeCode.Byte => from is not TypeCode.Int16,
            TypeCode.Int16 => from is not (TypeCode.Byte or TypeCode.SByte),
            TypeCode.Int32 => from is not (TypeCode.Byte or TypeCode.SByte or TypeCode.Int16 or TypeCode.UInt16),
            TypeCode.Int64 => !IsInteger(from) || from is TypeCode.UInt64,
            TypeCode.Decimal => !IsInteger(from),
            TypeCode.Single => from is not (TypeCode.Byte or TypeCode.SByte or TypeCode.Int16 or TypeCode.UInt16),
            TypeCode.Double => from is not TypeCode.Single && (!IsInteger(from) || from is TypeCode.Int64 or TypeCode.UInt64),
            _ => false
        };

        static bool IsInteger(TypeCode code) => code is >= TypeCode.SByte and <= TypeCode.UInt64;
    }

    private static Category CategoryOf(Type type)
    {
        if (type.IsEnum)
            return Category.Unknown;
        if (type == typeof(byte[]))
            return Category.Binary;
        if (type == typeof(Guid))
            return Category.Guid;
        if (type == typeof(DateTimeOffset) || type == typeof(DateOnly) || type == typeof(TimeOnly) || type == typeof(TimeSpan))
            return Category.DateAndTime;
        if (type == typeof(Half) || type == typeof(Int128) || type == typeof(UInt128))
            return Category.Numeric;
        return Type.GetTypeCode(type) switch
        {
            TypeCode.Byte or TypeCode.SByte or TypeCode.Int16 or TypeCode.UInt16 or TypeCode.Int32 or TypeCode.UInt32
                or TypeCode.Int64 or TypeCode.UInt64 or TypeCode.Single or TypeCode.Double or TypeCode.Decimal => Category.Numeric,
            TypeCode.String or TypeCode.Char => Category.Text,
            TypeCode.DateTime => Category.DateAndTime,
            TypeCode.Boolean => Category.Boolean,
            _ => Category.Unknown
        };
    }

    /// <summary>The C# name of a type, for messages: int, string, byte[], decimal, Guid, DateTime.</summary>
    internal static string DisplayName(Type type) => type == typeof(byte[]) ? "byte[]" : (type.IsEnum ? TypeCode.Object : Type.GetTypeCode(type)) switch
    {
        TypeCode.Boolean => "bool",
        TypeCode.Byte => "byte",
        TypeCode.SByte => "sbyte",
        TypeCode.Char => "char",
        TypeCode.Int16 => "short",
        TypeCode.UInt16 => "ushort",
        TypeCode.Int32 => "int",
        TypeCode.UInt32 => "uint",
        TypeCode.Int64 => "long",
        TypeCode.UInt64 => "ulong",
        TypeCode.Single => "float",
        TypeCode.Double => "double",
        TypeCode.Decimal => "decimal",
        TypeCode.String => "string",
        _ => type.Name
    };
}
