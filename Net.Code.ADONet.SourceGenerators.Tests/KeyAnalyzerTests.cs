using System.Linq;
using System.Threading.Tasks;
using Net.Code.ADONet.SourceGenerators.Tests.Sql;

namespace Net.Code.ADONet.SourceGenerators.Tests;

/// <summary>ADONET008: the key passed to SelectOne against the key of the type.</summary>
public class KeyAnalyzerTests
{
    private static string? Report(string call) => SqlLiteralAnalyzerTests.Harness.Run($$"""
        using System.ComponentModel.DataAnnotations;
        using System.Runtime.CompilerServices;
        using Net.Code.ADONet;
        public record TenantBase([property: Key] int TenantId);
        [MapFromDataRecord] public partial record Row(int TenantId, [property: Key] int Id, string Name) : TenantBase(TenantId);
        [MapFromDataRecord] public partial record Item(int Id, string Name);
        [MapFromDataRecord] public partial record NoKey(string Name);
        [MapFromDataRecord] public partial record Hash([property: Key] byte[] Value, string Name);
        public record Manual(int Id) : IMapToTable<Manual> { public static Manual Map(System.Data.IDataRecord record) => new(1); public static System.Collections.Generic.IReadOnlyList<MappedColumn> Columns => []; public static TableMapping<Manual> Table => throw new System.NotImplementedException(); }
        public static class C
        {
            public static async System.Threading.Tasks.Task M(IDb db, int tenantId, int id, int? maybe, object any, ITuple tuple)
            {
                await System.Threading.Tasks.Task.Yield();
                _ = {{call}};
            }
            public static T? Generic<T>(IDb db, object key) where T : IMapToTable<T> => db.SelectOne<T>(key);
        }
        """).SingleOrDefault()?.GetMessage();

    [Test]
    [Arguments("db.SelectOne<Row>((1, 2))")]
    [Arguments("db.SelectOne<Row>((TenantId: 1, Id: 2))")]
    [Arguments("db.SelectOne<Row>((tenantId, id))")]
    [Arguments("db.SelectOne<Row>((Id: 1, Other: 2))")]
    [Arguments("db.SelectOne<Row>((maybe, id))")]
    [Arguments("db.SelectOne<Row>((any, id))")]
    [Arguments("db.SelectOne<Row>(any)")]
    [Arguments("db.SelectOne<Row>(tuple)")]
    [Arguments("db.SelectOne<Item>(1)")]
    [Arguments("db.SelectOne<Item>(maybe)")]
    [Arguments("db.SelectOne<Item>(any)")]
    [Arguments("db.SelectOne<NoKey>(1)")]
    [Arguments("db.SelectOne<Manual>(\"x\")")]
    [Arguments("db.SelectOne<Hash>(new byte[] { 1 })")]
    [Arguments("db.SelectOne<Row>((TenantId: id, Id: tenantId))")]
    [Arguments("await db.SelectOneAsync<Item>(1)")]
    public async Task A_key_that_matches_or_is_not_known_is_accepted(string call) => await Assert.That(Report(call)).IsNull();

    [Test]
    [Arguments("db.SelectOne<Row>((Id: 2, TenantId: 1))", "(int Id, int TenantId)")]
    [Arguments("db.SelectOne<Row>((id, tenantId))", "(int id, int tenantId)")]
    [Arguments("db.SelectOne<Row>((1, 2, 3))", "(int, int, int)")]
    [Arguments("db.SelectOne<Row>((1, 2L))", "(int, long)")]
    [Arguments("db.SelectOne<Row>(1)", "int")]
    [Arguments("db.SelectOne<Row>(new[] { 1, 2 })", "int[]")]
    [Arguments("db.SelectOne<Row>(new Row(1, 2, \"x\"))", "Row")]
    [Arguments("db.SelectOne<Row>(new { TenantId = 1, Id = 2 })", "an anonymous object")]
    [Arguments("await db.SelectOneAsync<Row>((id, tenantId))", "(int id, int tenantId)")]
    public async Task A_composite_key_that_does_not_match_is_reported(string call, string passes)
        => await Assert.That(Report(call)).IsEqualTo($"The key of 'Row' is (int TenantId, int Id), but the call passes {passes}");

    [Test]
    [Arguments("db.SelectOne<Item>(1L)", "long")]
    [Arguments("db.SelectOne<Item>(new Item(1, \"x\"))", "Item")]
    [Arguments("db.SelectOne<Item>(\"1\")", "string")]
    [Arguments("db.SelectOne<Item>((1, 2))", "(int, int)")]
    [Arguments("db.SelectOne<Item>(new { Id = 1 })", "an anonymous object")]
    public async Task A_single_key_that_does_not_match_is_reported(string call, string passes)
        => await Assert.That(Report(call)).IsEqualTo($"The key of 'Item' is int Id, but the call passes {passes}");
}
