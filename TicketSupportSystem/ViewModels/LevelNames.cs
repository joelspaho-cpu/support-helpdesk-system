using TicketSupportSystem.Models;

namespace TicketSupportSystem.ViewModels;

// The names staff see for each level ("departments"). Display only: code and database keep using Level.
public static class LevelNames
{
    public static string DepartmentName(this Level level) => level switch
    {
        Level.Level1 => "EMEA Level 1",
        Level.Level2 => "EMEA Level 2",
        _ => level.ToString()
    };
}
