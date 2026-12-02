using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using TicketSupportSystem.Services;
using TicketSupportSystem.ViewModels;

namespace TicketSupportSystem.Pages.StaffView.TicketViewer;

public class IndexModel : PageModel
{
    private readonly IStaffTicketService _staffTickets;

    public IndexModel(IStaffTicketService staffTickets)
    {
        _staffTickets = staffTickets;
    }

    public StaffTicketView Ticket { get; set; } = null!;

    public async Task<IActionResult> OnGetAsync(int id)
    {
        var result = await _staffTickets.GetTicketForStaffAsync(id);
        if (result == null)
        {
            TempData["ErrorMessage"] = "Ticket not found";
            return RedirectToPage("/StaffView/Home");
        }
        Ticket = result;
        return Page();
    }
}
