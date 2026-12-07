using TicketSupportSystem.ViewModels;

namespace TicketSupportSystem.Services;

public interface IStaffTicketService
{
    Task<int?> TakeNextTicketAsync(int staffId);
    Task<List<StaffTicketSummary>> ListAssignedTicketsAsync(int staffId);
    Task<StaffTicketView?> GetTicketForStaffAsync(int ticketId, int staffId);
    Task<bool> TicketExistsAsync(int ticketId);
    Task<bool> AddStaffReplyAsync(int ticketId, int staffId, string text, string ipAddress);
    Task<bool> MarkAsResolvedAsync(int ticketId, int staffId);
}