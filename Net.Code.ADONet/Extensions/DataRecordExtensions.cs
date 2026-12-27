namespace Net.Code.ADONet;

/// <summary>
/// Reads a column of a data record as any type, for mapping functions: <c>AsEnumerable(r => r.Get&lt;string>("Name"))</c>.
/// </summary>
public static class DataRecordExtensions
{
    extension(IDataRecord record)
    {
        /// <summary>
        /// Get a value from an IDataRecord by column name. This method supports all types,
        /// as long as the DbType is convertible to the CLR Type passed as a generic argument.
        /// Also handles conversion from DbNull to null, including nullable types.
        /// </summary>
        /// <param name="name">the column name</param>
        /// <exception cref="NullReferenceException">the value is NULL, and <typeparamref name="TResult"/> is a non-nullable value type</exception>
        public TResult? Get<TResult>(string name) => record.Get<TResult>(record.GetOrdinal(name));

        /// <summary>
        /// Get a value from an IDataRecord by index. This method supports all types,
        /// as long as the DbType is convertible to the CLR Type passed as a generic argument.
        /// Also handles conversion from DbNull to null, including nullable types.
        /// </summary>
        /// <param name="c">the position of the column, from 0</param>
        /// <exception cref="NullReferenceException">the value is NULL, and <typeparamref name="TResult"/> is a non-nullable value type</exception>
        public TResult? Get<TResult>(int c) => ConvertTo<TResult>.From(record[c]);
    }
}
