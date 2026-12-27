using System.Globalization;
using System.Runtime.CompilerServices;

namespace Net.Code.ADONet;

/// <summary>
/// Typed getters for types that IDataRecord has no getter for, or that providers report differently.
/// For example, Npgsql 10+ reports 'date' and 'time' columns as DateOnly/TimeOnly, while SqlClient,
/// Sqlite and MySql report them as DateTime/TimeSpan. Each getter accepts every common representation.
/// On a DbDataReader the value is read with GetFieldValue&lt;T&gt;, so providers can avoid boxing.
/// </summary>
public static class DataRecordGetterExtensions
{
    extension(IDataRecord record)
    {
        // The numeric getters. SqlClient's getters only read a column of exactly their type; these also read a type
        // that always fits (a smallint column for an int property), and a bit. Everything else is left to the
        // provider's getter, which converts or throws.

        /// <summary>Gets the value of the specified column as a byte. Also reads a smallint (checked) and a bit.</summary>
        public byte ReadByte(int i) => record.Source(i, typeof(byte)) switch
        {
            TypeCode.Int16 => checked((byte)record.GetInt16(i)),
            TypeCode.Boolean => record.GetBit(i),
            _ => record.GetByte(i)
        };

        /// <summary>Gets the value of the specified column as a short. Also reads narrower integers and a bit.</summary>
        public short ReadInt16(int i) => record.Source(i, typeof(short)) switch
        {
            TypeCode.Byte => record.GetByte(i),
            TypeCode.Boolean => record.GetBit(i),
            _ => record.GetInt16(i)
        };

        /// <summary>Gets the value of the specified column as an int. Also reads narrower integers and a bit.</summary>
        public int ReadInt32(int i) => record.Source(i, typeof(int)) switch
        {
            TypeCode.Byte => record.GetByte(i),
            TypeCode.Int16 => record.GetInt16(i),
            TypeCode.Boolean => record.GetBit(i),
            _ => record.GetInt32(i)
        };

        /// <summary>Gets the value of the specified column as a long. Also reads narrower integers and a bit.</summary>
        public long ReadInt64(int i) => record.Source(i, typeof(long)) switch
        {
            TypeCode.Byte => record.GetByte(i),
            TypeCode.Int16 => record.GetInt16(i),
            TypeCode.Int32 => record.GetInt32(i),
            TypeCode.Boolean => record.GetBit(i),
            _ => record.GetInt64(i)
        };

        /// <summary>Gets the value of the specified column as a decimal. Also reads integers and a bit.</summary>
        public decimal ReadDecimal(int i) => record.Source(i, typeof(decimal)) switch
        {
            TypeCode.Byte => record.GetByte(i),
            TypeCode.Int16 => record.GetInt16(i),
            TypeCode.Int32 => record.GetInt32(i),
            TypeCode.Int64 => record.GetInt64(i),
            TypeCode.Boolean => record.GetBit(i),
            _ => record.GetDecimal(i)
        };

        /// <summary>Gets the value of the specified column as a float. Also reads integers up to 16 bits and a bit.</summary>
        public float ReadSingle(int i) => record.Source(i, typeof(float)) switch
        {
            TypeCode.Byte => record.GetByte(i),
            TypeCode.Int16 => record.GetInt16(i),
            TypeCode.Boolean => record.GetBit(i),
            _ => record.GetFloat(i)
        };

        /// <summary>Gets the value of the specified column as a double. Also reads a float, integers up to 32 bits and a bit.</summary>
        public double ReadDouble(int i) => record.Source(i, typeof(double)) switch
        {
            TypeCode.Byte => record.GetByte(i),
            TypeCode.Int16 => record.GetInt16(i),
            TypeCode.Int32 => record.GetInt32(i),
            TypeCode.Single => record.GetFloat(i),
            TypeCode.Boolean => record.GetBit(i),
            _ => record.GetDouble(i)
        };

        // The type to read a column with, or Empty for the getter of the target type itself.
        private TypeCode Source(int i, Type target)
        {
            var type = record.GetFieldType(i);
            if (type == target) return TypeCode.Empty;
            if (!ConvertsNumbers(record)) return Type.GetTypeCode(type);
            // Oracle's GetDouble refuses a BINARY_FLOAT. The field type is not enough to recognize one: it is also float
            // for a NUMBER(5,2), which GetFloat would round.
            return target == typeof(double) && type == typeof(float) && record.GetDataTypeName(i) == "BinaryFloat"
                ? TypeCode.Single
                : TypeCode.Empty;
        }

        private byte GetBit(int i) => record.GetBoolean(i) ? (byte)1 : (byte)0;

        /// <summary>
        /// Gets the value of the specified column as a DateOnly. Reads DateOnly columns directly
        /// and converts DateTime columns.
        /// </summary>
        public DateOnly GetDateOnly(int i) => record.GetFieldType(i) == typeof(DateOnly)
            ? record.Read<DateOnly>(i)
            : DateOnly.FromDateTime(record.GetDateTime(i));

        /// <summary>
        /// Gets the value of the specified column as a TimeOnly. Reads TimeOnly columns directly
        /// and converts TimeSpan columns.
        /// </summary>
        public TimeOnly GetTimeOnly(int i) => record.GetFieldType(i) == typeof(TimeOnly)
            ? record.Read<TimeOnly>(i)
            : TimeOnly.FromTimeSpan(record.Read<TimeSpan>(i));

        /// <summary>
        /// Gets the value of the specified column as a TimeSpan. Reads TimeSpan columns directly
        /// and converts TimeOnly columns.
        /// </summary>
        public TimeSpan GetTimeSpan(int i) =>
            record.GetFieldType(i) == typeof(TimeOnly) ? record.Read<TimeOnly>(i).ToTimeSpan() :
            record.Read<TimeSpan>(i);

        /// <summary>
        /// Gets the value of the specified column as a DateTimeOffset. Reads DateTimeOffset columns
        /// directly and converts DateTime columns with the standard DateTime to DateTimeOffset
        /// conversion: UTC values get offset zero, local and unspecified values the local offset.
        /// </summary>
        public DateTimeOffset GetDateTimeOffset(int i) => record.GetFieldType(i) == typeof(DateTime)
            ? new DateTimeOffset(record.GetDateTime(i))
            : record.Read<DateTimeOffset>(i);

        /// <summary>
        /// Gets the value of the specified column as a byte array.
        /// </summary>
        public byte[] GetByteArray(int i) => record.Read<byte[]>(i);

        /// <summary>
        /// Gets the value of the specified column as an enum. String columns are parsed by name
        /// (case-insensitive); integer columns of any width are converted by value.
        /// </summary>
        public TEnum GetEnum<TEnum>(int i) where TEnum : struct, Enum => record.GetFieldType(i) == typeof(string)
            ? Enum.Parse<TEnum>(record.GetString(i), ignoreCase: true)
            : FromInt64<TEnum>(record.ReadAnyInteger(i));

        // DbDataReader.GetFieldValue<T> is generic, so providers can return the value without boxing;
        // a plain IDataRecord only offers GetValue.
        private T Read<T>(int i) => record is DbDataReader reader ? reader.GetFieldValue<T>(i) : (T)record.GetValue(i);

        // reads an integer column of any width (or a decimal, e.g. Oracle NUMBER) without boxing
        private long ReadAnyInteger(int i)
        {
            var type = record.GetFieldType(i);
            return type == typeof(long) ? record.GetInt64(i)
                : type == typeof(int) ? record.GetInt32(i)
                : type == typeof(short) ? record.GetInt16(i)
                : type == typeof(byte) ? record.GetByte(i)
                : type == typeof(decimal) ? (long)record.GetDecimal(i)
                : Convert.ToInt64(record.GetValue(i), CultureInfo.InvariantCulture);
        }
    }

    // Providers whose getters convert numbers, and whose field type does not bound the value: SQLite stores any number in
    // any column, Oracle reports a type by the precision of a NUMBER, and MySQL reports TINYINT(1) as bool, whatever it
    // holds. Reading with the getter for the field type could truncate or round there.
    private static bool ConvertsNumbers(IDataRecord record)
    {
        var name = record.GetType().Name;
        return name.StartsWith("SQLite", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("Oracle", StringComparison.Ordinal)
            || name.StartsWith("MySql", StringComparison.Ordinal);
    }

    // Same result as an explicit (TEnum) cast of an integer. On .NET 8+ this does not box:
    // the JIT reduces the switch to the single branch for the enum's size.
    private static TEnum FromInt64<TEnum>(long value) where TEnum : struct, Enum
    {
        return Unsafe.SizeOf<TEnum>() switch
        {
            1 => Unsafe.BitCast<byte, TEnum>((byte)value),
            2 => Unsafe.BitCast<short, TEnum>((short)value),
            4 => Unsafe.BitCast<int, TEnum>((int)value),
            _ => Unsafe.BitCast<long, TEnum>(value)
        };
    }
}
