using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace TicketSupportSystem.Services;

public class UniqueViolationDetection : IUniqueViolationDetection
{
    public bool IsUniqueViolation(DbUpdateException ex)
    {
        return ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation };
    }
}