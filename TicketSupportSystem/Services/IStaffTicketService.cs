using TicketSupportSystem.ViewModels;

namespace TicketSupportSystem.Services;

public interface IStaffTicketService
{
    Task<int?> TakeNextTicketAsync(int staffId);
    Task<List<StaffTicketSummary>> ListAssignedTicketsAsync(int staffId);
}