using TicketSupportSystem.Models;
using TicketSupportSystem.ViewModels;

namespace TicketSupportSystem.Services;

public interface IStaffTicketService
{
    Task<int?> TakeNextTicketAsync(int staffId);
    Task<List<StaffTicketSummary>> ListAssignedTicketsAsync(int staffId);
    Task<StaffTicketView?> GetTicketForStaffAsync(int ticketId, int staffId, bool isManager);
    Task<bool> TicketExistsAsync(int ticketId);
    Task<bool> AddStaffReplyAsync(int ticketId, int staffId, string text, string ipAddress);
    Task<bool> MarkAsResolvedAsync(int ticketId, int staffId);
    Task<bool> AddInternalNoteAsync(int ticketId, int staffId, string text, string ipAddress, bool isManager);
    Task<bool> CloseTicketAsync(int ticketId, int staffId, string note, string ipAddress);
    Task<bool> EscalateTicketAsync(int ticketId, int staffId, string note, string ipAddress, Level targetLevel);
}