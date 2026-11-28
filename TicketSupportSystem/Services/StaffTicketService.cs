using Microsoft.EntityFrameworkCore;
using TicketSupportSystem.Data;
using TicketSupportSystem.Models;

namespace TicketSupportSystem.Services;

public class StaffTicketService : IStaffTicketService
{
    private readonly AppDbContext _db;

    public StaffTicketService(AppDbContext db)
    {
        _db = db;
    }

    public async Task<int?> TakeNextTicketAsync(int staffId)
    {
        throw new NotImplementedException();
    }
}