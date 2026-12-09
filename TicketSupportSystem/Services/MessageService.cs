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
        var target = _db.Tickets.Where(t => t.TicketID == ticketId && t.UserID == userId && (t.Status == TicketStatus.Open || t.Status == TicketStatus.AwaitingInteraction || t.Status == TicketStatus.Resolved));

        await using var transaction = await _db.Database.BeginTransactionAsync();
        var result = await target.ExecuteUpdateAsync(setters => setters
                                    .SetProperty(t => t.Status, TicketStatus.Open)
                                    .SetProperty(t => t.UpdatedAt, DateTime.UtcNow));
        if (result == 0) return false;

        Message message = new Message
        {
            TicketID = ticketId,
            Response = text,
            ResponseByUserID = userId,
            IPAddress = ipAddress,
            PostedAt = DateTime.UtcNow,
            IsInternal = false,
        };

        _db.Messages.Add(message);
        await _db.SaveChangesAsync();
        await transaction.CommitAsync();
        return true;
    }
}