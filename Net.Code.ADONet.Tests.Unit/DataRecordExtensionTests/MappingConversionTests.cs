#nullable enable
using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Linq;

namespace Net.Code.ADONet.Tests.Unit.DataRecordExtensionTests
{
    public enum Kind
    {
        A = 1,
        B = 2
    }

    public partial class MappingConversionTests
    {
        [MapFromDataRecord] public partial record EnumRecord(long Id, Kind Kind, Kind? NullableKind);

        [MapFromDataRecord] public partial record NonNullableRecord(int Id, long Count, Kind Kind, Guid Key, string? Name);

        [MapFromDataRecord]
        public partial class EnumEntity
        {
            public long Id { get; set; }
            public Kind Kind { get; set; }
            public Kind? NullableKind { get; set; }
        }

        private static readonly DbConfig Config = new DbConfig(c => { }, MappingConvention.Default);

        private static DataTable CreateTable(params (string name, Type type)[] columns)
        {
            var table = new DataTable();
            foreach (var (name, type) in columns)
                table.Columns.Add(name, type);
            return table;
        }

        private static T[] MapAll<T>(DataTable table) where T : IMapFromDataRecord<T>
            => new CommandBuilder(new TableCommand(table), Config).AsEnumerable<T>().ToArray();

        [Test]
        public async Task Record_WithEnumFromInt64_IsMapped()
        {
            var table = CreateTable(("Id", typeof(long)), ("Kind", typeof(long)), ("NullableKind", typeof(long)));
            table.Rows.Add(1L, 2L, 1L);
            table.Rows.Add(2L, 1L, DBNull.Value);

            var result = MapAll<EnumRecord>(table);

            await Assert.That(result).IsEquivalentTo(new[] { new EnumRecord(1, Kind.B, Kind.A), new EnumRecord(2, Kind.A, null) }, CollectionOrdering.Matching);
        }

        [Test]
        public async Task Record_WithEnumFromString_IsMapped()
        {
            var table = CreateTable(("Id", typeof(int)), ("Kind", typeof(string)), ("NullableKind", typeof(string)));
            table.Rows.Add(1, "b", "A");

            var result = MapAll<EnumRecord>(table);

            await Assert.That(result.Single()).IsEqualTo(new EnumRecord(1, Kind.B, Kind.A));
        }

        [Test]
        public async Task Class_WithEnumFromInt64_IsMapped()
        {
            var table = CreateTable(("Id", typeof(long)), ("Kind", typeof(long)), ("NullableKind", typeof(long)));
            table.Rows.Add(1L, 2L, 1L);
            table.Rows.Add(2L, 1L, DBNull.Value);

            var result = MapAll<EnumEntity>(table);

            await Assert.That(result[0].Kind).IsEqualTo(Kind.B);
            await Assert.That(result[0].NullableKind).IsEqualTo(Kind.A);
            await Assert.That(result[1].Kind).IsEqualTo(Kind.A);
            await Assert.That(result[1].NullableKind).IsNull();
        }

        [Test]
        public async Task Class_WithEnumFromInt32_IsMapped()
        {
            var table = CreateTable(("Id", typeof(int)), ("Kind", typeof(int)), ("NullableKind", typeof(int)));
            table.Rows.Add(1, 2, 2);

            var result = MapAll<EnumEntity>(table).Single();

            await Assert.That(result.Kind).IsEqualTo(Kind.B);
            await Assert.That(result.NullableKind).IsEqualTo(Kind.B);
        }

        [Test]
        public async Task Class_WithEnumFromString_IsMapped()
        {
            var table = CreateTable(("Id", typeof(int)), ("Kind", typeof(string)), ("NullableKind", typeof(string)));
            table.Rows.Add(1, "B", "a");
            table.Rows.Add(2, "a", DBNull.Value);

            var result = MapAll<EnumEntity>(table);

            await Assert.That(result[0].Kind).IsEqualTo(Kind.B);
            await Assert.That(result[0].NullableKind).IsEqualTo(Kind.A);
            await Assert.That(result[1].Kind).IsEqualTo(Kind.A);
            await Assert.That(result[1].NullableKind).IsNull();
        }

        [Test]
        public async Task Record_WithDbNullForNonNullableValueTypeParameter_Throws_LikeAPropertySetter()
        {
            var table = CreateTable(("Id", typeof(int)), ("Count", typeof(long)), ("Kind", typeof(long)), ("Key", typeof(Guid)), ("Name", typeof(string)));
            table.Rows.Add(1, DBNull.Value, 0L, Guid.Empty, "x");

            var e = (await Assert.That(() => MapAll<NonNullableRecord>(table).Single()).ThrowsExactly<NullReferenceException>())!;
            await Assert.That(e.Message).Contains("'Count'");
        }

        private class TableCommand : FakeCommand
        {
            private readonly DataTable _table;
            public TableCommand(DataTable table) : base(new FakeConnection()) => _table = table;
            protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior) => _table.CreateDataReader();
        }

    }

    public class ConvertToEnumTests
    {
        [Test]
        public async Task FromInt64_ReturnsEnum() => await Assert.That(ConvertTo<Kind>.From(1L)).IsEqualTo(Kind.A);

        [Test]
        public async Task FromInt32_ReturnsEnum() => await Assert.That(ConvertTo<Kind>.From(2)).IsEqualTo(Kind.B);

        [Test]
        public async Task FromByte_ReturnsEnum() => await Assert.That(ConvertTo<Kind>.From((byte)2)).IsEqualTo(Kind.B);

        [Test]
        public async Task FromDecimal_ReturnsEnum() => await Assert.That(ConvertTo<Kind>.From(2m)).IsEqualTo(Kind.B);

        [Test]
        public async Task FromString_CaseInsensitive_ReturnsEnum() => await Assert.That(ConvertTo<Kind>.From("b")).IsEqualTo(Kind.B);

        [Test]
        public async Task FromEnum_ReturnsEnum() => await Assert.That(ConvertTo<Kind>.From(Kind.B)).IsEqualTo(Kind.B);

        [Test]
        public async Task Nullable_FromDbNull_ReturnsNull() => await Assert.That(ConvertTo<Kind?>.From(DBNull.Value)).IsNull();

        [Test]
        public async Task Nullable_FromNull_ReturnsNull() => await Assert.That(ConvertTo<Kind?>.From(null)).IsNull();

        [Test]
        public async Task Nullable_FromInt64_ReturnsEnum() => await Assert.That(ConvertTo<Kind?>.From(1L)).IsEqualTo(Kind.A);

        [Test]
        public async Task Nullable_FromString_ReturnsEnum() => await Assert.That(ConvertTo<Kind?>.From("B")).IsEqualTo(Kind.B);

        [Test]
        public async Task FromDbNull_Throws() => await Assert.That(() => ConvertTo<Kind>.From(DBNull.Value)).ThrowsExactly<NullReferenceException>();

        [Test]
        public async Task FromUnknownString_Throws() => await Assert.That(() => ConvertTo<Kind>.From("nope")).ThrowsExactly<ArgumentException>();
    }
}
