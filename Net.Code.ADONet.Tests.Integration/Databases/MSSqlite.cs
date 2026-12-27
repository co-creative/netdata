using Microsoft.Data.Sqlite;

namespace Net.Code.ADONet.Tests.Integration.Databases
{
    public class MSSqLiteDb : BaseDb<MSSqLiteDb>
    {
        public MSSqLiteDb() : base(SqliteFactory.Instance)
        {
        }
    }
}
