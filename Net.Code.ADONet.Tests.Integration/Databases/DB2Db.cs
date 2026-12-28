using System.Collections.Generic;

using IBM.Data.Db2;

using Net.Code.ADONet.Tests.Integration.Data;

namespace Net.Code.ADONet.Tests.Integration.Databases
{
    public class DB2Db : BaseDb<DB2Db>
    {
        public DB2Db() : base(DB2Factory.Instance)
        {
        }

        public override string CreatePersonTable => $"""
            CREATE TABLE {GetTableName<Person>()} (
                {GetColumnName<Person>(nameof(Person.Id))} INTEGER NOT NULL,
                {GetColumnName<Person>(nameof(Person.OptionalNumber))} INTEGER,
                {GetColumnName<Person>(nameof(Person.RequiredNumber))} INTEGER NOT NULL,
                {GetColumnName<Person>(nameof(Person.BirthDate))} TIMESTAMP NOT NULL,
                {GetColumnName<Person>(nameof(Person.RegisteredAt))} TIMESTAMP NOT NULL,
                {GetColumnName<Person>(nameof(Person.Name))} VARCHAR(100) NOT NULL,
                {GetColumnName<Person>(nameof(Person.Email))} VARCHAR(100)
            )
            """;

        /// <summary>The container creates the database (DBNAME); a run that was stopped can leave tables.</summary>
        public override IEnumerable<string> GetDropAndRecreateDdl()
        {
            yield return $"DROP TABLE IF EXISTS {GetTableName<Person>()}";
            yield return $"DROP TABLE IF EXISTS {GetTableName<Address>()}";
            yield return $"DROP TABLE IF EXISTS {GetTableName<Product>()}";
        }
    }
}
