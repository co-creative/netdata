using System;
using System.Linq;

using System.Threading.Tasks;

using Net.Code.ADONet;
using Net.Code.ADONet.Tests.Integration.Databases;


namespace Net.Code.ADONet.Tests.Integration.Data
{
    public enum CheckStatus { Active = 1, Inactive = 2 }

    /// <summary>
    /// One nullable property per supported type, with one-word names, so that every naming convention finds them.
    /// </summary>
    public interface IReadValue { string Text { get; } }
    [MapFromDataRecord]
    public partial record ReadDateTime(DateTime Value) : IReadValue { public string Text => Value.ToString("yyyy-MM-dd HH:mm:ss", null); }
    [MapFromDataRecord]
    public partial record ReadDate(DateOnly Value) : IReadValue { public string Text => Value.ToString("yyyy-MM-dd", null); }
    [MapFromDataRecord]
    public partial record ReadOffset(DateTimeOffset Value) : IReadValue { public string Text => Value.ToString("u", null); }
    [MapFromDataRecord]
    public partial record ReadTime(TimeOnly Value) : IReadValue { public string Text => Value.ToString("HH:mm:ss", null); }
    [MapFromDataRecord]
    public partial record ReadSpan(TimeSpan Value) : IReadValue { public string Text => Value.ToString("c"); }
    [MapFromDataRecord]
    public partial record ReadGuidValue(Guid Value) : IReadValue { public string Text => Value.ToString("D"); }

    [MapFromDataRecord, System.ComponentModel.DataAnnotations.Schema.Table("MappingCheck")]
    public partial record MappingCheck(
        int Id, long? Quantity, short? Small, decimal? Price, double? Ratio, bool? Flag, string? Name,
        DateTime? Created, Guid? Code, byte[]? Data, CheckStatus? Status,
        byte? Tiny, float? Single, char? Letter, DateTimeOffset? Stamp, DateOnly? Day, TimeOnly? Clock, TimeSpan? Duration);

    [MapFromDataRecord]
    public partial record MappingCheckPrice(int Id, decimal? Price);

    /// <summary>The columns Id (int) and Small (smallint), and Single (real), in wider types.</summary>
    [MapFromDataRecord]
    public partial record MappingCheckWider(long Id, int? Small, double? Single);

    /// <summary>The columns Id (int) and Small (smallint) as a bool and a one-byte enum.</summary>
    [MapFromDataRecord]
    public partial record MappingCheckFlags(bool Id, MappingCheckSmallEnum? Small);

    public enum MappingCheckSmallEnum : byte { None, Twelve = 12 }

    [MapFromDataRecord]
    public partial record MappingCheckDecimal(decimal Id, decimal? Small);

    [MapFromDataRecord]
    public partial record MappingCheckNarrower(int? Quantity);

    /// <summary>One-word names, the same in every naming convention.</summary>
    [MapFromDataRecord]
    public partial record Attachment(int Id, byte[]? Data);
}

namespace IntegrationTests
{
    using Net.Code.ADONet.Tests.Integration.Data;

    // The schema check (strict-mapping-errors) on each provider: no false errors for the supported property types,
    // field types are available before the first row, and on SQLite only names are checked.
    public abstract partial class DatabaseTest<T>
    {
        static string CreateMappingCheckTable(IDatabaseImpl target) => target switch
        {
            SqlServerDb => "CREATE TABLE MappingCheck (Id INT NOT NULL, Quantity BIGINT, Small SMALLINT, Price DECIMAL(16,2), Ratio FLOAT, Flag BIT, Name NVARCHAR(100), Created DATETIME2, Code UNIQUEIDENTIFIER, Data VARBINARY(100), Status INT, Tiny TINYINT, Single REAL, Letter NCHAR(1), Stamp DATETIMEOFFSET, Day DATE, Clock TIME, Duration TIME)",
            OracleDb => "CREATE TABLE MappingCheck (Id NUMBER(8,0) NOT NULL, Quantity NUMBER(18,0), Small NUMBER(4,0), Price NUMBER(16,2), Ratio BINARY_DOUBLE, Flag NUMBER(1,0), Name VARCHAR2(100), Created TIMESTAMP, Code RAW(16), Data BLOB, Status NUMBER(8,0), Tiny NUMBER(3,0), Single BINARY_FLOAT, Letter CHAR(1), Stamp TIMESTAMP WITH TIME ZONE, Day DATE, Clock INTERVAL DAY TO SECOND, Duration INTERVAL DAY TO SECOND)",
            MySqlDb => "CREATE TABLE MappingCheck (Id INT NOT NULL, Quantity BIGINT, Small SMALLINT, Price DECIMAL(16,2), Ratio DOUBLE, Flag TINYINT(1), Name VARCHAR(100), Created DATETIME, Code BINARY(16), Data VARBINARY(100), Status INT, Tiny TINYINT UNSIGNED, Single FLOAT, Letter CHAR(1), Stamp DATETIME, Day DATE, Clock TIME, Duration TIME)",
            PostgreSqlDb => "CREATE TABLE MappingCheck (Id INTEGER NOT NULL, Quantity BIGINT, Small SMALLINT, Price NUMERIC(16,2), Ratio DOUBLE PRECISION, Flag BOOLEAN, Name VARCHAR(100), Created TIMESTAMP, Code UUID, Data BYTEA, Status INTEGER, Tiny SMALLINT, Single REAL, Letter CHAR(1), Stamp TIMESTAMPTZ, Day DATE, Clock TIME, Duration INTERVAL)",
            DB2Db => "CREATE TABLE MappingCheck (Id INTEGER NOT NULL, Quantity BIGINT, Small SMALLINT, Price DECIMAL(16,2), Ratio DOUBLE, Flag BOOLEAN, Name VARCHAR(100), Created TIMESTAMP, Code CHAR(16) FOR BIT DATA, Data VARBINARY(100), Status INTEGER, Tiny SMALLINT, Single REAL, Letter CHAR(1), Stamp TIMESTAMP, Day DATE, Clock TIME, Duration TIME)",
            // SQLite: decimal and dates as text, as applications commonly store them
            _ => "CREATE TABLE MappingCheck (Id INTEGER NOT NULL, Quantity INTEGER, Small INTEGER, Price TEXT, Ratio REAL, Flag INTEGER, Name TEXT, Created TEXT, Code BLOB, Data BLOB, Status INTEGER, Tiny INTEGER, Single REAL, Letter TEXT, Stamp TEXT, Day TEXT, Clock TEXT, Duration TEXT)",
        };

        async Task WithMappingCheckTable(Func<IDb, bool, Task> test)
        {
            var db = _testHelper.Db;
            var isSqlite = _testHelper.Target.Config == DbConfig.SQLite;
            db.Execute(CreateMappingCheckTable(_testHelper.Target));
            try
            {
                db.Execute("INSERT INTO MappingCheck (Id) VALUES (1)");
                await test(db, isSqlite);
            }
            finally
            {
                db.Execute("DROP TABLE MappingCheck");
            }
        }

        [Test]
        public async Task MappingCheck_CorrectQuery_PassesForEverySupportedPropertyType()
        {
            await WithMappingCheckTable(async (db, _) =>
            {
                var row = db.Sql("SELECT * FROM MappingCheck").Single<MappingCheck>();
                await Assert.That(row.Id).IsEqualTo(1);
                await Assert.That(row.Price).IsNull();
            });
        }

        /// <summary>One value at a time, so that a failure names the type.</summary>
        [Test]
        public async Task A_value_of_every_supported_type_survives_a_round_trip()
        {
            await WithMappingCheckTable(async (db, _) =>
            {
                var empty = new MappingCheck(2, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null);
                var day = new DateTime(2026, 12, 27, 13, 14, 15);
                MappingCheck[] rows =
                [
                    empty with { Quantity = 5_000_000_000 }, empty with { Small = 12 }, empty with { Price = 12.5m }, empty with { Ratio = 0.5 },
                    empty with { Flag = true }, empty with { Name = "x" }, empty with { Created = day }, empty with { Code = new Guid("11112222-3333-4444-5555-666677778888") },
                    empty with { Data = [1, 2] }, empty with { Status = CheckStatus.Inactive }, empty with { Tiny = 200 }, empty with { Single = 0.5f },
                    empty with { Letter = 'x' }, empty with { Stamp = new DateTimeOffset(day, TimeSpan.Zero) }, empty with { Day = new DateOnly(2026, 12, 27) },
                    empty with { Clock = new TimeOnly(13, 14, 15) }, empty with { Duration = new TimeSpan(1, 2, 3) },
                ];
                var problems = new System.Collections.Generic.List<string>();
                // what the provider itself does not do; see docs/PROVIDERS.md
                Func<MappingCheck, bool> supported = _testHelper.Target switch
                {
                    PostgreSqlDb => row => row.Status is null,
                    MySqlDb => row => row.Code is null && row.Stamp is null,
                    DB2Db => row => row.Stamp is null,
                    _ => _ => true
                };
                foreach (var row in rows.Where(supported))
                {
                    try
                    {
                        db.Insert([row]);
                        var read = db.SelectOne<MappingCheck>(2)!;
                        if (read with { Data = null } != row with { Data = null } || !(read.Data ?? []).SequenceEqual(row.Data ?? [])) problems.Add($"{Text(row)} is read as {Text(read)}");
                    }
                    catch (Exception e)
                    {
                        problems.Add($"{Text(row)}: {e.GetType().Name}: {e.Message}");
                    }
                    db.Execute("DELETE FROM MappingCheck WHERE Id = 2");
                }
                // the assertion shortens its message
                foreach (var problem in problems) Console.WriteLine($"{_testHelper.Target.Name}: {problem}");
                await Assert.That(problems).IsEmpty();
            });

            // only the property that has a value
            static string Text(MappingCheck row) => string.Join(", ", row.GetType().GetProperties()
                .Where(p => p.Name != "Id" && p.GetValue(row) is not null)
                .Select(p => $"{p.Name} {(p.GetValue(row) is byte[] b ? Convert.ToHexString(b) : p.GetValue(row))}"));
        }

        [Test]
        public async Task MappingCheck_MissingColumn_EmptyResult_Throws()
        {
            await WithMappingCheckTable(async (db, _) =>
            {
                // the missing column is the point of the test
#pragma warning disable ADONET005
                var e = await Assert.That(() => db.Sql("SELECT Id FROM MappingCheck WHERE 1 = 0").AsEnumerable<MappingCheckPrice>().ToList()).ThrowsExactly<MappingException>();
#pragma warning restore ADONET005
                await Assert.That(e!.MissingColumns).IsEquivalentTo(["Price"], CollectionOrdering.Matching);
            });
        }

        [Test]
        public async Task MappingCheck_TextIntoDecimal_FailsBeforeTheFirstRow_ExceptOnSqlite()
        {
            await WithMappingCheckTable(async (db, isSqlite) =>
            {
                // WHERE 1 = 0: the field types must be available before the first row (D2)
                const string sql = "SELECT Id, Name AS Price FROM MappingCheck WHERE 1 = 0";
                if (isSqlite)
                {
                    await Assert.That(db.Sql(sql).AsEnumerable<MappingCheckPrice>()).IsEmpty();
                }
                else
                {
                    var e = await Assert.That(() => db.Sql(sql).AsEnumerable<MappingCheckPrice>().ToList()).ThrowsExactly<MappingException>();
                    var mismatch = await Assert.That(e!.TypeMismatches).HasSingleItem();
                    await Assert.That(mismatch.FieldType).IsEqualTo(typeof(string));
                    await Assert.That(mismatch.PropertyType).IsEqualTo(typeof(decimal));
                }
            });
        }

        [Test]
        public async Task MappingCheck_WiderNumericProperties_AreRead()
        {
            await WithMappingCheckTable(async (db, _) =>
            {
                db.Execute("UPDATE MappingCheck SET Small = 12, Single = 0.5");
                await Assert.That(db.Sql("SELECT Id, Small, Single FROM MappingCheck").Single<MappingCheckWider>()).IsEqualTo(new MappingCheckWider(1, 12, 0.5));
                await Assert.That(db.Sql("SELECT Id, Small FROM MappingCheck").Single<MappingCheckDecimal>()).IsEqualTo(new MappingCheckDecimal(1, 12));
                await Assert.That(db.Sql("SELECT Id, Small FROM MappingCheck").Single<MappingCheckFlags>()).IsEqualTo(new MappingCheckFlags(true, MappingCheckSmallEnum.Twelve));
                db.Execute("UPDATE MappingCheck SET Small = 300");
                await Assert.That(() => db.Sql("SELECT Id, Small FROM MappingCheck").Single<MappingCheckFlags>()).ThrowsExactly<OverflowException>();
                db.Execute("UPDATE MappingCheck SET Small = 12");
                // Oracle reports float for a NUMBER(5,2), as for a BINARY_FLOAT, but a double must not get the float's rounding
                if (_testHelper.Target is OracleDb)
                    await Assert.That(db.Sql("SELECT Id, Small, CAST(12.34 AS NUMBER(5,2)) AS Single FROM MappingCheck").Single<MappingCheckWider>().Single).IsEqualTo(12.34);
            });
        }

        /// <summary>Each pair either fails with a MappingException before the first row, or is read.</summary>
        [Test]
        public async Task A_date_time_or_guid_is_read_or_refused_before_the_first_row()
        {
            var (date, moment, offset, time, text, binary) = _testHelper.Target switch
            {
                SqlServerDb => ("CAST('2026-12-27' AS date)", "CAST('2026-12-27T13:14:15' AS datetime2)", "CAST('2026-12-27T13:14:15+00:00' AS datetimeoffset)", "CAST('13:14:15' AS time)", "varchar(40)", "varbinary(16)"),
                PostgreSqlDb => ("DATE '2026-12-27'", "TIMESTAMP '2026-12-27 13:14:15'", "TIMESTAMPTZ '2026-12-27 13:14:15+00'", "TIME '13:14:15'", "text", ""),
                MySqlDb => ("CAST('2026-12-27' AS date)", "CAST('2026-12-27 13:14:15' AS datetime)", "", "CAST('13:14:15' AS time)", "char(40)", ""),
                OracleDb => ("DATE '2026-12-27'", "TIMESTAMP '2026-12-27 13:14:15'", "TIMESTAMP '2026-12-27 13:14:15 +00:00'", "INTERVAL '0 13:14:15' DAY TO SECOND", "varchar2(40)", ""),
                DB2Db => ("DATE('2026-12-27')", "TIMESTAMP('2026-12-27 13:14:15')", "", "TIME('13:14:15')", "varchar(40)", ""),
                _ => ("", "", "", "", "", "")
            };
            if (date.Length == 0) return;
            var db = _testHelper.Db;
            db.Connect();
            var problems = new List<string>();
            foreach (var column in new[] { date, moment, offset, time }.Where(c => c.Length > 0))
            {
                Read<ReadDateTime>(column);
                Read<ReadDate>(column);
                Read<ReadOffset>(column);
                Read<ReadTime>(column);
                Read<ReadSpan>(column);
            }
            Read<ReadDateTime>($"CAST('2026-12-27 13:14:15' AS {text})", "2026-12-27 13:14:15");
            Read<ReadDate>($"CAST('2026-12-27' AS {text})", "2026-12-27");
            Read<ReadTime>($"CAST('13:14:15' AS {text})", "13:14:15");
            Read<ReadGuidValue>($"CAST('11112222-3333-4444-5555-666677778888' AS {text})", "11112222-3333-4444-5555-666677778888");
            if (binary.Length > 0) Read<ReadGuidValue>($"CAST(CAST('11112222-3333-4444-5555-666677778888' AS uniqueidentifier) AS {binary})", "11112222-3333-4444-5555-666677778888");
            await Assert.That(problems).IsEmpty();

            void Read<TRow>(string column, string? expected = null) where TRow : IMapFromDataRecord<TRow>, IReadValue
            {
                try
                {
                    var value = db.Sql($"SELECT {column} AS {(_testHelper.Target is PostgreSqlDb ? "value" : "Value")}{_testHelper.Target switch { OracleDb => " FROM DUAL", DB2Db => " FROM SYSIBM.SYSDUMMY1", _ => "" }}").Single<TRow>().Text;
                    if (expected is not null && value != expected) Add($"is read as {value}");
                }
                catch (MappingException) when (expected is null) { }
                catch (Exception e) { Add($"{e.GetType().Name}: {e.Message}"); }

                void Add(string problem)
                {
                    problems.Add($"{column} into {typeof(TRow).Name}: {problem}");
                    Console.WriteLine($"{_testHelper.Target.Name}: {problems[^1]}");
                }
            }
        }

        [Test]
        public async Task MappingCheck_NarrowerNumericProperty_FailsBeforeTheFirstRow_ExceptOnOracleAndSqlite()
        {
            await WithMappingCheckTable(async (db, isSqlite) =>
            {
                const string sql = "SELECT Quantity FROM MappingCheck WHERE 1 = 0";
                if (isSqlite || _testHelper.Target is OracleDb)
                    await Assert.That(db.Sql(sql).AsEnumerable<MappingCheckNarrower>()).IsEmpty();
                else
                    await Assert.That(() => db.Sql(sql).AsEnumerable<MappingCheckNarrower>().ToList()).ThrowsExactly<MappingException>();
            });
        }

        [Test]
        public async Task Update_ReturnsTheRowCount_AndWritesANullByteArray()
        {
            var db = _testHelper.Db;
            var binary = _testHelper.Target switch { OracleDb => "RAW(100)", PostgreSqlDb => "BYTEA", SqlServerDb or MySqlDb => "VARBINARY(100)", _ => "BLOB" };
            db.Execute($"CREATE TABLE Attachment (Id INT NOT NULL, Data {binary})");
            try
            {
                db.Insert([new Attachment(1, null)]);
                await Assert.That(db.Update([new Attachment(1, [1, 2]), new Attachment(2, [3])])).IsEqualTo(1);
                await Assert.That(db.SelectOne<Attachment>(1)!.Data!).IsEquivalentTo(new byte[] { 1, 2 });
                await Assert.That(await db.UpdateAsync([new Attachment(1, null)])).IsEqualTo(1);
                await Assert.That(db.SelectOne<Attachment>(1)!.Data).IsNull();
            }
            finally
            {
                db.Execute("DROP TABLE Attachment");
            }
        }

        [Test]
        public async Task MappingCheck_EmptyResult_CorrectQuery_Passes()
        {
            await WithMappingCheckTable(async (db, _) =>
            {
                await Assert.That(db.Sql("SELECT * FROM MappingCheck WHERE 1 = 0").AsEnumerable<MappingCheck>()).IsEmpty();
            });
        }
    }
}
