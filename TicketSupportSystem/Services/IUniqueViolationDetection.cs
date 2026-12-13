using Microsoft.EntityFrameworkCore;

namespace TicketSupportSystem.Services;

public interface IUniqueViolationDetection{

bool IsUniqueViolation(DbUpdateException ex);

}