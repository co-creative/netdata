using System;
using System.Collections.Concurrent;
using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Linq;
using System.Threading.Tasks;

namespace Net.Code.ADONet.Tests.Unit.Extensions.Experimental
{
    public partial class QueryFactoryToKeyNonPrimitiveTests
    {
        [MapFromDataRecord] internal partial record Product([property: Key] string Code, string Name);
        [MapFromDataRecord] internal partial record Document(Guid Id, string Title);
        [MapFromDataRecord] internal partial record Price(decimal Id, string Label);
        [MapFromDataRecord] internal partial record Event(DateTime Id, string Label);
        internal enum Color { Red, Green }
        [MapFromDataRecord] internal partial record Paint(Color Id, string Label);
        [MapFromDataRecord] internal partial record NullableKey(int? Id, string Label);
        [MapFromDataRecord]
        internal partial class Line
        {
            [Key] public string? OrderCode { get; set; }
            [Key] public int LineNumber { get; set; }
            public string? Description { get; set; }
        }

        [Test]
        public async Task StringKeyValue()
        {
            var key = QueryFactory<Product>.ToKey("ABC");
            await Assert.That(key).IsEquivalentTo(new[] { ("Code", (object)"ABC") }, CollectionOrdering.Matching);
        }

        [Test]
        public async Task GuidKeyValue()
        {
            var id = Guid.NewGuid();
            var key = QueryFactory<Document>.ToKey(id);
            await Assert.That(key).IsEquivalentTo(new[] { ("Id", (object)id) }, CollectionOrdering.Matching);
        }

        [Test]
        public async Task DecimalKeyValue()
        {
            var key = QueryFactory<Price>.ToKey(12.5m);
            await Assert.That(key).IsEquivalentTo(new[] { ("Id", (object)12.5m) }, CollectionOrdering.Matching);
        }

        [Test]
        public async Task DateTimeKeyValue()
        {
            var d = new DateTime(2024, 1, 2);
            var key = QueryFactory<Event>.ToKey(d);
            await Assert.That(key).IsEquivalentTo(new[] { ("Id", (object)d) }, CollectionOrdering.Matching);
        }

        [Test]
        public async Task EnumKeyValue()
        {
            var key = QueryFactory<Paint>.ToKey(Color.Green);
            await Assert.That(key).IsEquivalentTo(new[] { ("Id", (object)Color.Green) }, CollectionOrdering.Matching);
        }

        [Test]
        public async Task NullableKeyWithUnderlyingValue()
        {
            var key = QueryFactory<NullableKey>.ToKey(5);
            await Assert.That(key).IsEquivalentTo(new[] { ("Id", (object)5) }, CollectionOrdering.Matching);
        }

        [Test]
        public async Task CompositeKey_IsATupleInTheOrderOfTheProperties()
        {
            var key = QueryFactory<Line>.ToKey(("X", 3));
            await Assert.That(key).IsEquivalentTo(new[] { ("OrderCode", (object)"X"), ("LineNumber", (object)3) }, CollectionOrdering.Matching);
        }

        [Test]
        public async Task IncompatibleBareValue_Throws()
        {
            var ex = (await Assert.That(() => QueryFactory<Document>.ToKey(5)).ThrowsExactly<InvalidOperationException>())!;
            await Assert.That(ex.Message).Contains("Id [Guid]");
            await Assert.That(ex.Message).Contains("Int32");
        }

        [Test]
        public async Task BareValueForCompositeKey_Throws()
        {
            foreach (var key in new object[] { "X", (3, "X"), ("X", 3, 4), ("X", (int?)null), new { OrderCode = "X", LineNumber = 3 } })
            {
                var ex = await Assert.That(() => QueryFactory<Line>.ToKey(key)).ThrowsExactly<InvalidOperationException>();
                await Assert.That(ex!.Message).Contains("OrderCode [String], LineNumber [Int32] (a tuple with these values, in this order)");
            }
        }

        [Test]
        public async Task SelectOneWithStringKey_AddsKeyParameter()
        {
            var command = new FakeCommand(new FakeConnection());
            var sql = QueryFactory<Product>.SELECTONE(MappingConvention.Default);
            var cb = new CommandBuilder(command, DbConfig.Default)
                .WithCommandText(sql)
                .WithKey(QueryFactory<Product>.ToKey("ABC"));

            await Assert.That(cb.Command.CommandText).IsEqualTo("SELECT Code, Name FROM Product WHERE Code = @Code");
            var p = (IDbDataParameter)await Assert.That(cb.Command.Parameters.Cast<IDbDataParameter>()).HasSingleItem();
            await Assert.That(p.ParameterName).IsEqualTo("Code");
            await Assert.That(p.Value).IsEqualTo("ABC");
        }
    }

    public partial class QueryFactoryConcurrencyTests
    {
        [MapFromDataRecord]
        internal partial class ConcurrencyEntity
        {
            public int Id { get; set; }
            public string? Name { get; set; }
        }

        [Test]
        public async Task Get_ConcurrentFirstUseWithDistinctConventions_IsThreadSafe()
        {
            const int n = 500;
            var results = new ConcurrentDictionary<int, Query>();
            var conventions = Enumerable.Range(0, n)
                .Select(i =>
                {
                    var prefix = $"p{i}_";
                    return new MappingConvention(s => prefix + s, '@');
                })
                .ToArray();

            Parallel.For(0, n, new ParallelOptions { MaxDegreeOfParallelism = Environment.ProcessorCount * 2 }, i =>
            {
                results[i] = QueryFactory<ConcurrencyEntity>.Get(conventions[i]);
            });

            for (int i = 0; i < n; i++)
            {
                await Assert.That(results[i].SelectAll).IsEqualTo($"SELECT p{i}_Id AS Id, p{i}_Name AS Name FROM p{i}_ConcurrencyEntity");
                await Assert.That(QueryFactory<ConcurrencyEntity>.Get(conventions[i])).IsEqualTo(results[i]); // equal, not necessarily cached: the cache is bounded
            }
        }
    }
}
