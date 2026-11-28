namespace TicketSupportSystem.Services;

public interface IStaffTicketService
{
    Task<int?> TakeNextTicketAsync(int staffId);
}