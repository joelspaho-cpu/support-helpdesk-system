namespace TicketSupportSystem.Services;

public record StartLoginOutcome(StartLoginResult Result, Guid? PendingLoginId = null);
