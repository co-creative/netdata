using System.Diagnostics.CodeAnalysis;
using System.Linq;

namespace Net.Code.ADONet;

/// <summary>Reads items as rows, for bulk copy: each column has the name of its property.</summary>
internal sealed class EnumerableDataReader<T>(IEnumerable<T> list, IReadOnlyList<TableColumn<T>> columns) : DbDataReader
{
    private readonly IEnumerator<T> _enumerator = list.GetEnumerator();
    private readonly Dictionary<string, int> _ordinals = columns.Select((c, i) => (c.Property, i)).ToDictionary(x => x.Property, x => x.i);
    private bool _disposed;
    public override string GetName(int i) => columns[i].Property;
    public override string GetDataTypeName(int i) => columns[i].Type.Name;
    public override IEnumerator GetEnumerator() => _enumerator;
    [UnconditionalSuppressMessage("Trimming", "IL2073", Justification = "The reader is only used for SqlBulkCopy, which asks for the type of the value, not for its members.")]
    [return: DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicFields | DynamicallyAccessedMemberTypes.PublicProperties)]
    public override Type GetFieldType(int i) => columns[i].Type;
    public override object GetValue(int i)
        => DBNullHelper.ToDb(columns[i].Get!(_enumerator.Current));
    public override int GetValues(object?[] values)
    {
        var length = Math.Min(values.Length, columns.Count);
        for (int i = 0; i < length; i++)
        {
            values[i] = GetValue(i);
        }
        return length;
    }
    public override int GetOrdinal(string name) => _ordinals[name];
    public override bool GetBoolean(int i) => this.Get<bool>(i);
    public override byte GetByte(int i) => this.Get<byte>(i);
    public override long GetBytes(int i, long dataOffset, byte[]? buffer, int bufferoffset, int length)
        => CopyChunk(this.Get<byte[]>(i), dataOffset, buffer, bufferoffset, length);
    public override char GetChar(int i) => this.Get<char>(i);
    public override long GetChars(int i, long dataOffset, char[]? buffer, int bufferoffset, int length)
        => CopyChunk(GetValue(i) is string s ? s.ToCharArray() : this.Get<char[]>(i), dataOffset, buffer, bufferoffset, length);
    public override Guid GetGuid(int i) => this.Get<Guid>(i);
    public override short GetInt16(int i) => this.Get<short>(i);
    public override int GetInt32(int i) => this.Get<int>(i);
    public override long GetInt64(int i) => this.Get<long>(i);
    public override float GetFloat(int i) => this.Get<float>(i);
    public override double GetDouble(int i) => this.Get<double>(i);
    // like before, DBNull reads as null; callers are expected to check IsDBNull first
    public override string GetString(int i) => this.Get<string>(i)!;
    public override decimal GetDecimal(int i) => this.Get<decimal>(i);
    public override DateTime GetDateTime(int i) => this.Get<DateTime>(i);
    /// <summary>
    /// Copies a chunk of <paramref name="data"/> into <paramref name="buffer"/>, following the
    /// DbDataReader.GetBytes/GetChars contract: returns the total data length when buffer is null,
    /// otherwise the number of elements actually copied (0 when dataOffset is at or past the end).
    /// </summary>
    private static long CopyChunk<TElem>(TElem[]? data, long dataOffset, TElem[]? buffer, int bufferoffset, int length)
    {
        if (data is null) return 0;
        if (buffer is null) return data.Length;
        if (dataOffset >= data.Length) return 0;
        var count = Math.Min(data.Length - dataOffset, Math.Min((long)buffer.Length - bufferoffset, length));
        if (count <= 0) return 0;
        Array.Copy(data, dataOffset, buffer, bufferoffset, count);
        return count;
    }
    public override bool IsDBNull(int i) => DBNull.Value.Equals(GetValue(i));
    public override int FieldCount => columns.Count;
    public override bool HasRows => list.Any();
    public override object this[int i] => GetValue(i);
    public override object this[string name] => GetValue(GetOrdinal(name));
    public override void Close() => Dispose();
    [UnconditionalSuppressMessage("Trimming", "IL2111", Justification = "The column holds System.Type objects; nothing uses the members of System.Type through it.")]
    public override DataTable GetSchemaTable()
    {
        var table = new DataTable("SchemaTable");
        table.Columns.Add("ColumnName", typeof(string));
        table.Columns.Add("ColumnOrdinal", typeof(int));
        table.Columns.Add("ColumnSize", typeof(int));
        table.Columns.Add("AllowDBNull", typeof(bool));
        table.Columns.Add("DataType", typeof(Type));
        for (var i = 0; i < columns.Count; i++)
            table.Rows.Add(columns[i].Property, i, int.MaxValue, true, columns[i].Type);
        return table;
    }

    public override bool NextResult()
    {
        _enumerator?.Dispose();
        return false;
    }
    public override bool Read() => _enumerator.MoveNext();
    public override int Depth => 0;
    public override bool IsClosed => _disposed;
    public override int RecordsAffected => 0;
    protected override void Dispose(bool disposing) => _disposed = true;
}
