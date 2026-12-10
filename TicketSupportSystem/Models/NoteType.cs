namespace TicketSupportSystem.Models;

// What kind of internal note a message is. Public replies stay Regular.
// Stored as an int, so never renumber these.
public enum NoteType
{
    Regular = 0,
    Closing = 1,
    Escalation = 2
}
