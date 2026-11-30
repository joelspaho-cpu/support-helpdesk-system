using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using TicketSupportSystem.Models;
using TicketSupportSystem.Services;
using TicketSupportSystem.ViewModels;

namespace TicketSupportSystem.Pages.StaffView.Tickets;

public class IndexModel : PageModel
{
    private readonly IStaffTicketService _staffTickets;
    private readonly UserManager<Staff> _userManager;

    public IndexModel(IStaffTicketService staffTickets, UserManager<Staff> userManager)
    {
        _staffTickets = staffTickets;
        _userManager = userManager;
    }

    public List<StaffTicketSummary> Tickets { get; set; } = new();

    public async Task<IActionResult> OnGetAsync()
    {
        var userId = _userManager.GetUserId(User);
        if (!int.TryParse(userId, out var staffId))
        {
            return RedirectToPage("/AccessDenied");
        }

       Tickets = await _staffTickets.ListAssignedTicketsAsync(staffId);

        return Page();
    }

    public async Task<IActionResult> OnPostTakeNextAsync()
    {
        var userId = _userManager.GetUserId(User);
        if (!int.TryParse(userId, out var staffId))
        {
            return RedirectToPage("/AccessDenied");
        }        
        var result = await _staffTickets.TakeNextTicketAsync(staffId);
        if (result == null) { TempData["ErrorMessage"] = "No tickets available right now, try again in a moment"; return RedirectToPage();}
        TempData["SuccessMessage"] = $"Ticket #{result} claimed";
        return RedirectToPage("/StaffView/Tickets/Index");
    }
}
