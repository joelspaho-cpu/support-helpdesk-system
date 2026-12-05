using Microsoft.EntityFrameworkCore;
using TicketSupportSystem.ViewModels;
using TicketSupportSystem.Data;
using TicketSupportSystem.Models;
namespace TicketSupportSystem.Services;
public class MessageService : IMessageService
{
   private readonly AppDbContext _db;
   public MessageService(AppDbContext db)
    {
        _db = db;
    }
   public async Task<List<MessageView>> GetPublicMessagesAsync(int ticketId, int userId)
    {
        return await _db.Messages
            .Where(m => m.TicketID == ticketId && m.IsInternal == false && m.Ticket!.UserID == userId)
            .OrderBy(m => m.PostedAt)
            .Select(m => new MessageView(
                m.Response,
                m.PostedAt,
                m.ResponseByStaff != null ? m.ResponseByStaff.DisplayName : m.ResponseByUser!.DisplayName,
                m.ResponseByStaffID != null))
            .ToListAsync();
    }
    // A customer can reply while the ticket is Open, AwaitingInteraction or Resolved (an allowlist, so a
    // status added later is refused until someone decides otherwise). Any reply puts the ticket back to Open.
    public async Task<bool> AddUserReplyAsync(int ticketId, int userId, string text, string ipAddress)
    {
        var ticket = await _db.Tickets.FirstOrDefaultAsync(t => t.TicketID == ticketId && t.UserID == userId);
        if (ticket == null) return false;
        if (ticket.Status is not (TicketStatus.Open or TicketStatus.AwaitingInteraction or TicketStatus.Resolved)) return false;

        Message message = new Message
        {
            TicketID = ticketId,
            Response = text,
            ResponseByUserID = userId,
            IPAddress = ipAddress,
            PostedAt = DateTime.UtcNow,
            IsInternal = false,
        };
        ticket.Status = TicketStatus.Open;
        ticket.UpdatedAt = DateTime.UtcNow;
        _db.Messages.Add(message);
        await _db.SaveChangesAsync();
        return true;
    }
}