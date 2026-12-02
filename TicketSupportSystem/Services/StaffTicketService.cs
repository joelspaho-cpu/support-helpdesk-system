using Microsoft.EntityFrameworkCore;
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

    public async Task<StaffTicketView?> GetTicketForStaffAsync(int ticketId)
    {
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
                                                    m.IsInternal
                                                ))
                                                .ToList()
                                        ))
                                        .FirstOrDefaultAsync();
        return ticket;
    }
    public async Task<bool> TicketExistsAsync(int ticketId)
    {
        return await _db.Tickets.AnyAsync(t => t.TicketID == ticketId);
    }
    
}