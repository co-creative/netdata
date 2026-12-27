using System.Data;
using System.Linq;

namespace Net.Code.ADONet.Tests.Unit
{
    // Properties with a non-public setter or getter are skipped by the generated
    // mapping (only accessors it can call are used).
    public partial class MappingNonPublicAccessorTests
    {
        [MapFromDataRecord]
        public partial class WithPrivateSetter
        {
            public int Id { get; private set; } = -1;
            public string Name { get; set; } = "";
        }

        [MapFromDataRecord]
        public partial class WithPrivateGetter
        {
            public int Id { get; set; }
            public string Secret { private get; set; } = "";
        }

        [Test]
        public async Task MapFromRecord_SkipsPropertyWithPrivateSetter()
        {
            var table = new DataTable();
            table.Columns.Add("Id", typeof(int));
            table.Columns.Add("Name", typeof(string));
            table.Rows.Add(5, "Alice");
            using var reader = table.CreateDataReader();
            await Assert.That(reader.Read()).IsTrue();
            var item = WithPrivateSetterMapper.ToWithPrivateSetter(reader);
            await Assert.That(item.Id).IsEqualTo(-1);
            await Assert.That(item.Name).IsEqualTo("Alice");
        }

        [Test]
        public async Task AsDataReader_SkipsValuesOfPropertyWithPrivateGetter()
        {
            using var reader = new EnumerableDataReader<WithPrivateGetter>([new() { Id = 1, Secret = "s" }], QueryFactory<WithPrivateGetter>.WrittenColumns);
            await Assert.That(reader.FieldCount).IsEqualTo(1);
            await Assert.That(reader.Read()).IsTrue();
            await Assert.That(reader.GetInt32(reader.GetOrdinal("Id"))).IsEqualTo(1);
        }
    }
}
