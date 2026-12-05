using TicketSupportSystem.Models;
namespace TicketSupportSystem.ViewModels;

// Everything the staff ticket viewer displays. Deliberately not the Ticket entity:
// only the fields shown on the page (no customer IP address).
public record StaffTicketView(
    int TicketID,
    string Subject,
    string Description,
    TicketStatus Status,
    TicketPriority Priority,
    Level Level,
    string CategoryName,
    string CustomerName,
    string? AssignedToName,
    DateTime CreatedAt,
    DateTime? UpdatedAt,
    List<StaffMessageView> Messages,
    // Computed by the service from the same rule AddStaffReplyAsync enforces; the page only shows or hides the reply box.
    bool CanReply);

// One message on the ticket: a customer reply, an advisor reply, or an internal note.
public record StaffMessageView(
    string Response,
    DateTime PostedAt,
    string AuthorName,
    bool ByStaff,
    bool IsInternal);
