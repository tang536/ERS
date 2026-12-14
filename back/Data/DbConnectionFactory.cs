using System.Data.Common;
using Microsoft.EntityFrameworkCore;

namespace ERental.Data;

internal static class DbConnectionFactory
{
    public static DbConnection CreateDedicated(AppDbContext db, bool disablePooling = true)
    {
        var connectionString = db.Database.GetConnectionString();
        if (string.IsNullOrWhiteSpace(connectionString))
            connectionString = db.Database.GetDbConnection().ConnectionString;
        if (string.IsNullOrWhiteSpace(connectionString))
            throw new InvalidOperationException("数据库连接串为空，无法建立独立连接");

        if (disablePooling)
        {
            var builder = new DbConnectionStringBuilder { ConnectionString = connectionString };
            builder["Pooling"] = false;
            connectionString = builder.ConnectionString;
        }

        var prototype = db.Database.GetDbConnection();
        var type = prototype.GetType();
        var connection = (DbConnection)Activator.CreateInstance(type)!;
        connection.ConnectionString = connectionString;
        return connection;
    }
}
