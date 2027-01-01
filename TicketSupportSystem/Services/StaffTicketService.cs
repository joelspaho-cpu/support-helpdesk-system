using Microsoft.EntityFrameworkCore;
using Org.BouncyCastle.Asn1.X509;
using TicketSupportSystem.Data;
using TicketSupportSystem.Models;
using TicketSupportSystem.ViewModels;

namespace TicketSupportSystem.Services;

public class StaffTicketService : IStaffTicketService
{
    private readonly AppDbContext _db;
    private const int MaxTakeAttempts = 5;

    public StaffTicketService(AppDbContext db)
    {
        _db = db;
    }

    public async Task<int?> TakeNextTicketAsync(int staffId)
    {
        var staffMember = await _db.Staff.FirstOrDefaultAsync(s => s.Id == staffId);
        if (staffMember == null || staffMember.Level == null) return null;
        var takeable = _db.Tickets.Where(t => staffMember.Level == t.Level && t.AssignedToStaffID == null && (t.Status == TicketStatus.Open || t.Status == TicketStatus.AwaitingInteraction));
        for (int attempt = 0; attempt < MaxTakeAttempts; attempt++)
        {
            var candidate = await takeable
                .OrderByDescending(t => t.Priority)
                .ThenBy(t => t.CreatedAt)
                .Select(t => (int?)t.TicketID)
                .FirstOrDefaultAsync();

            if (candidate == null) return null;

            var updatedRows = await takeable
                .Where(t => t.TicketID == candidate)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(u => u.AssignedToStaffID, staffId));

            if (updatedRows == 1) return candidate;
        }
        return null;
    }

    public async Task<List<StaffTicketSummary>> ListAssignedTicketsAsync(int staffId)
    {
        var active = _db.Tickets.Where(u => u.AssignedToStaffID == staffId && (u.Status == TicketStatus.Open || u.Status == TicketStatus.AwaitingInteraction))
                                .OrderBy(q => q.Status);
        return await active
            .ThenByDescending(q => q.Priority)
            .ThenBy(t => t.CreatedAt)
            .Select(u => new StaffTicketSummary(u.TicketID, u.Subject, u.Priority, u.Status, u.CreatedAt))
            .ToListAsync();
    }

    public async Task<StaffTicketView?> GetTicketForStaffAsync(int ticketId, int staffId, bool isManager)
    {
        var highestLevel = Enum.GetValues<Level>().Max();
        var ticket = await _db.Tickets
                                        .Where(t => t.TicketID == ticketId)
                                        .Select(t => new StaffTicketView(
                                            t.TicketID,
                                            t.Subject,
                                            t.Description,
                                            t.Status,
                                            t.Priority,
                                            t.Level,
                                            t.Category!.Name,
                                            t.User!.DisplayName,
                                            t.AssignedToStaff != null ? t.AssignedToStaff.DisplayName : null,
                                            t.CreatedAt,
                                            t.UpdatedAt,
                                            _db.Messages
                                                .Where(m => m.TicketID == t.TicketID)
                                                .OrderBy(m => m.PostedAt)
                                                .Select(m => new StaffMessageView(
                                                    m.Response,
                                                    m.PostedAt,
                                                    m.ResponseByStaff != null
                                                        ? m.ResponseByStaff.DisplayName
                                                        : m.ResponseByUser!.DisplayName,
                                                    m.ResponseByStaffID != null,
                                                    m.IsInternal,
                                                    m.NoteType
                                                ))
                                                .ToList(),
                                            t.AssignedToStaffID == staffId && (t.Status == TicketStatus.Open || t.Status == TicketStatus.AwaitingInteraction),
                                            t.AssignedToStaffID == staffId && t.Status == TicketStatus.AwaitingInteraction,
                                            isManager || t.AssignedToStaffID == staffId || _db.Messages.Any(m => m.TicketID == ticketId && m.ResponseByStaffID == staffId),
                                            t.AssignedToStaffID == staffId && t.Status != TicketStatus.Closed,
                                            t.AssignedToStaffID == staffId && (t.Status == TicketStatus.Open || t.Status == TicketStatus.AwaitingInteraction) && t.Level < highestLevel
                                        ))
                                        .FirstOrDefaultAsync();
        return ticket;
    }
    public async Task<bool> TicketExistsAsync(int ticketId)
    {
        return await _db.Tickets.AnyAsync(t => t.TicketID == ticketId);
    }

    // Only the assigned advisor may reply, and only while the ticket is Open or AwaitingInteraction
    // (an allowlist: not on Resolved or Closed). GetTicketForStaffAsync computes CanReply from the same rule.
    public async Task<bool> AddStaffReplyAsync(int ticketId, int staffId, string text, string ipAddress)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        var targetTicket = _db.Tickets.Where(t => t.AssignedToStaffID == staffId && t.TicketID == ticketId && (t.Status == TicketStatus.AwaitingInteraction || t.Status == TicketStatus.Open));

        await using var transaction = await _db.Database.BeginTransactionAsync();

        var result = await targetTicket.ExecuteUpdateAsync(setters => setters
                                    .SetProperty(t => t.Status, TicketStatus.AwaitingInteraction)
                                    .SetProperty(t => t.UpdatedAt, DateTime.UtcNow));
        if (result != 1) return false;

        var message = new Message
        {
            TicketID = ticketId,
            Response = text,
            ResponseByStaffID = staffId,
            IPAddress = ipAddress,
            PostedAt = DateTime.UtcNow,
            IsInternal = false
        };

        _db.Messages.Add(message);
        await _db.SaveChangesAsync();
        await transaction.CommitAsync();
        return true;
    }

    public async Task<bool> MarkAsResolvedAsync(int ticketId, int staffId)
    {
        var targetTicket = _db.Tickets.Where(t => t.AssignedToStaffID == staffId && t.TicketID == ticketId && t.Status == TicketStatus.AwaitingInteraction);

        var result = await targetTicket
                                .ExecuteUpdateAsync(setters => setters
                                    .SetProperty(t => t.Status, TicketStatus.Resolved)
                                    .SetProperty(t => t.UpdatedAt, DateTime.UtcNow));

        return result == 1;
    }
    public async Task<bool> AddInternalNoteAsync(int ticketId, int staffId, string text, string ipAddress, bool isManager)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        var targetTicket = await _db.Tickets.FirstOrDefaultAsync(t => t.TicketID == ticketId);
        if (targetTicket == null) return false;

        if (targetTicket.AssignedToStaffID != staffId)
        {
            if (!await _db.Messages.AnyAsync(m => m.TicketID == ticketId && m.ResponseByStaffID == staffId) && !isManager) return false;
        }

        Message message = new Message
        {
            ResponseByStaffID = staffId,
            IsInternal = true,
            NoteType = NoteType.Regular,
            PostedAt = DateTime.UtcNow,
            Response = text,
            TicketID = ticketId,
            IPAddress = ipAddress
        };
        if (targetTicket.Status != TicketStatus.Closed) targetTicket.UpdatedAt = DateTime.UtcNow;
        await _db.Messages.AddAsync(message);
        await _db.SaveChangesAsync();
        return true;
    }
    public async Task<bool> CloseTicketAsync(int ticketId, int staffId, string note, string ipAddress)
    {
        var targetTicket = await _db.Tickets.FirstOrDefaultAsync(t => t.TicketID == ticketId);
        if (targetTicket == null) return false;

        if (targetTicket.AssignedToStaffID != staffId) return false;
        if (targetTicket.Status == TicketStatus.Closed) return false;
        if (string.IsNullOrWhiteSpace(note)) return false;


        targetTicket.Status = TicketStatus.Closed;
        targetTicket.UpdatedAt = DateTime.UtcNow;
        Message message = new Message
        {
            Response = note,
            TicketID = ticketId,
            ResponseByStaffID = staffId,
            PostedAt = DateTime.UtcNow,
            IsInternal = true,
            NoteType = NoteType.Closing,
            IPAddress = ipAddress
        };
        await _db.Messages.AddAsync(message);
        await _db.SaveChangesAsync();
        return true;
    }
    public async Task<bool> EscalateTicketAsync(int ticketId, int staffId, string note, string ipAddress, Level targetLevel)
    {
        if (string.IsNullOrWhiteSpace(note)) return false;
        if (!Enum.IsDefined(targetLevel)) return false;
        var ticket = _db.Tickets.Where(t => t.TicketID == ticketId && t.AssignedToStaffID == staffId && (t.Status == TicketStatus.Open || t.Status == TicketStatus.AwaitingInteraction) && t.Level < targetLevel);

        await using var transaction = await _db.Database.BeginTransactionAsync();
        var result = await ticket.ExecuteUpdateAsync(setters => setters
                                    .SetProperty(t => t.Level, targetLevel)
                                    .SetProperty(t => t.AssignedToStaffID, (int?)null)
                                    .SetProperty(t => t.UpdatedAt, DateTime.UtcNow));

        if (result != 1) return false;

        Message message = new Message
        {
            Response = note,
            TicketID = ticketId,
            ResponseByStaffID = staffId,
            PostedAt = DateTime.UtcNow,
            IsInternal = true,
            NoteType = NoteType.Escalation,
            IPAddress = ipAddress
        };
        
        await _db.Messages.AddAsync(message);
        await _db.SaveChangesAsync();
        await transaction.CommitAsync();
        return true;
    }
}
