using System;
using System.Data;
using NSubstitute;

namespace Net.Code.ADONet.Tests.Unit.DataRecordExtensionTests
{
    public class DataRecordExtension
    {
        [Test]
        public async Task GivenDataReaderMock_WhenGetByNameReturnsDbNull_ResultIsNull()
        {
            var reader = Substitute.For<IDataReader>();
            reader.GetOrdinal("Id").Returns(0);
            reader[0].Returns(DBNull.Value);
            var result = reader.Get<int?>("Id");
            await Assert.That(result).IsNull();
        }
        [Test]
        public async Task GivenDataReaderMock_WhenGetByIndexReturnsDbNull_ResultIsNull()
        {
            var reader = Substitute.For<IDataReader>();
            reader[0].Returns(DBNull.Value);
            var result = reader.Get<int?>(0);
            await Assert.That(result).IsNull();
        }
        [Test]
        public async Task GivenDataReaderMock_WhenGetByNameReturnsValue_ResultIsValue()
        {
            var reader = Substitute.For<IDataReader>();
            reader.GetOrdinal("Id").Returns(0);
            reader[0].Returns(1);
            var result = reader.Get<int?>("Id");
            await Assert.That(result).IsEqualTo(1);
        }
        [Test]
        public async Task GivenDataReaderMock_WhenGetByIndexReturnsValue_ResultIsValue()
        {
            var reader = Substitute.For<IDataReader>();
            reader[0].Returns(1);
            var result = reader.Get<int?>(0);
            await Assert.That(result).IsEqualTo(1);
        }
    }
}
