namespace TicketSupportSystem.Models;

// Advisor levels, ordered by seniority: a higher number is a more senior level.
// Escalation relies on this order (a ticket can only move to a higher number),
// and the values are stored as ints, so never renumber them and add new levels in order.
public enum Level
    {
        Level1 = 0,
        Level2 = 1
    }