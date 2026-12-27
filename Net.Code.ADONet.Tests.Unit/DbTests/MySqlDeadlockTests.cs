#nullable enable

using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Linq;
using System.Threading.Tasks;

namespace Net.Code.ADONet.Tests.Unit.DbTests;

/// <summary>
/// MySQL rolls back the transaction of a deadlock victim, while DbTransaction.Connection stays set: the Db learns it from
/// the error, wherever that surfaces. The integration tests cause a real deadlock.
/// </summary>
public partial class MySqlDeadlockTests
{
    [MapFromDataRecord] public partial record Row(int V);

    // the name and the data key that MySql.Data and MySqlConnector share
    sealed class MySqlException : DbException
    {
        public MySqlException(int number) : base("error " + number) => Data["Server Error Code"] = number;
    }

    sealed class Transaction(DbConnection connection) : DbTransaction
    {
        public bool Committed { get; private set; }
        public override IsolationLevel IsolationLevel => IsolationLevel.Unspecified;
        protected override DbConnection? DbConnection => connection;
        public override void Commit() => Committed = true;
        public override void Rollback() { }
    }

    sealed class Connection : FakeConnection
    {
        public int Error { get; set; } = 1213;
        public bool FailOnRead { get; init; }
        public Transaction? Last { get; private set; }
        protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel) => Last = new Transaction(this);
        protected override DbCommand CreateDbCommand() => new Command(this);
    }

    sealed class Command(Connection connection) : FakeCommand(connection)
    {
        void Fail() { if (CommandText == "fail") throw new MySqlException(connection.Error); }
        public override int ExecuteNonQuery() { Fail(); return 1; }
        public override object? ExecuteScalar() { Fail(); return 1; }
        protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior)
        {
            if (!connection.FailOnRead) Fail();
            return new Reader(CommandText == "fail" ? connection.Error : 0);
        }
    }

    // one row, then the error
    sealed class Reader(int error) : DbDataReader
    {
        int _row;
        public override bool Read() => ++_row == 1 || (error == 0 ? false : throw new MySqlException(error));
        public override bool NextResult() { _row = 0; return true; }
        public override int FieldCount => 1;
        public override string GetName(int ordinal) => "V";
        public override int GetOrdinal(string name) => 0;
        public override Type GetFieldType(int ordinal) => typeof(int);
        public override string GetDataTypeName(int ordinal) => "INT";
        public override int GetInt32(int ordinal) => 1;
        public override object GetValue(int ordinal) => 1;
        public override bool IsDBNull(int ordinal) => false;
        public override bool HasRows => true;
        public override bool IsClosed => false;
        public override int RecordsAffected => 0;
        public override int Depth => 0;
        public override object this[int ordinal] => 1;
        public override object this[string name] => 1;
        public override System.Collections.IEnumerator GetEnumerator() => throw new NotSupportedException();
        public override bool GetBoolean(int ordinal) => throw new NotSupportedException();
        public override byte GetByte(int ordinal) => throw new NotSupportedException();
        public override long GetBytes(int ordinal, long dataOffset, byte[]? buffer, int bufferOffset, int length) => throw new NotSupportedException();
        public override char GetChar(int ordinal) => throw new NotSupportedException();
        public override long GetChars(int ordinal, long dataOffset, char[]? buffer, int bufferOffset, int length) => throw new NotSupportedException();
        public override DateTime GetDateTime(int ordinal) => throw new NotSupportedException();
        public override decimal GetDecimal(int ordinal) => throw new NotSupportedException();
        public override double GetDouble(int ordinal) => throw new NotSupportedException();
        public override float GetFloat(int ordinal) => throw new NotSupportedException();
        public override Guid GetGuid(int ordinal) => throw new NotSupportedException();
        public override short GetInt16(int ordinal) => throw new NotSupportedException();
        public override long GetInt64(int ordinal) => throw new NotSupportedException();
        public override string GetString(int ordinal) => throw new NotSupportedException();
        public override int GetValues(object[] values) => throw new NotSupportedException();
    }

    static readonly Dictionary<string, Func<IDb, Task>> Executions = new()
    {
        ["non-query"] = db => { db.Sql("fail").AsNonQuery(); return Task.CompletedTask; },
        ["non-query async"] = db => db.Sql("fail").AsNonQueryAsync(),
        ["scalar"] = db => { db.Sql("fail").AsScalar(); return Task.CompletedTask; },
        ["scalar async"] = db => db.Sql("fail").AsScalarAsync(),
        ["rows"] = db => { _ = db.Sql("fail").AsEnumerable<Row>().ToList(); return Task.CompletedTask; },
        ["rows with a function"] = db => { _ = db.Sql("fail").AsEnumerable(r => r.GetInt32(0)).ToList(); return Task.CompletedTask; },
        ["rows async"] = async db => { await foreach (var _ in db.Sql("fail").AsEnumerableAsync<Row>()) { } },
        ["rows async with a function"] = async db => { await foreach (var _ in db.Sql("fail").AsEnumerableAsync(r => r.GetInt32(0))) { } },
        ["result sets"] = db => { db.Sql("fail").AsMultiResultSet<Row, Row>(); return Task.CompletedTask; },
        ["result sets async"] = db => db.Sql("fail").AsMultiResultSetAsync<Row, Row>(),
    };

    public static IEnumerable<(string, bool, bool)> Cases()
        => from execution in Executions.Keys from failOnRead in new[] { false, true } from record in new[] { false, true } select (execution, failOnRead, record);

    [Test]
    [MethodDataSource(nameof(Cases))]
    public async Task A_deadlock_ends_the_transaction(string execution, bool failOnRead, bool record)
    {
        var connection = new Connection { FailOnRead = failOnRead };
        using var db = new Db(connection, DbConfig.Default);
        using var recording = record ? db.StartRecording() : null;
        var tx = db.BeginTransaction();

        await Assert.That(() => Executions[execution](db)).ThrowsExactly<MySqlException>();

        await Assert.That(() => db.Execute("INSERT")).ThrowsExactly<InvalidOperationException>();
        await Assert.That(() => tx.Commit()).ThrowsExactly<InvalidOperationException>();
        await Assert.That(() => tx.CommitAsync()).ThrowsExactly<InvalidOperationException>();
        await Assert.That(connection.Last!.Committed).IsFalse();
        tx.Dispose();
        await Assert.That(db.Execute("INSERT")).IsEqualTo(1);
        using var next = db.BeginTransaction();
        next.Commit();
    }

    [Test]
    public async Task Another_error_does_not_end_it()
    {
        var connection = new Connection { Error = 1062 };
        using var db = new Db(connection, DbConfig.Default);
        using var tx = db.BeginTransaction();
        await Assert.That(() => db.Execute("fail")).ThrowsExactly<MySqlException>();
        await Assert.That(db.Execute("INSERT")).IsEqualTo(1);
        tx.Commit();
        await Assert.That(connection.Last!.Committed).IsTrue();
    }
}
