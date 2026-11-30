using TicketSupportSystem.Models;
namespace TicketSupportSystem.ViewModels;
public record StaffTicketSummary(int TicketID, string Subject, TicketPriority Priority, TicketStatus Status, DateTime CreatedAt);
