namespace TicketSupportSystem.ViewModels;

public record MessageView(string Response, DateTime PostedAt, string AuthorName, bool ByStaff);
