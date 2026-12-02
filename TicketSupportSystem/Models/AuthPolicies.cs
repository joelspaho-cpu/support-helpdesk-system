namespace TicketSupportSystem.Models;

public static class AuthPolicies
{
    public const string StaffOnly = "StaffOnly";
    public const string UserOnly = "UserOnly";
    public const string AdvisorOnly = "AdvisorOnly";
    public const string CanViewTickets = "CanViewTickets";
}