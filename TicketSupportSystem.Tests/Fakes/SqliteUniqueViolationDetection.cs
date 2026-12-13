using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using TicketSupportSystem.Services;

namespace TicketSupportSystem.Tests.Fakes;

// The tests run on SQLite, which reports a duplicate differently from PostgreSQL.
// 2067 is SQLITE_CONSTRAINT_UNIQUE: a unique index or UNIQUE constraint was violated.
public class SqliteUniqueViolationDetection : IUniqueViolationDetection
{
    public bool IsUniqueViolation(DbUpdateException ex)
    {
        return ex.InnerException is SqliteException { SqliteExtendedErrorCode: 2067 };
    }
}
