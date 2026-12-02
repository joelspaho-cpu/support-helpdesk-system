using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using TicketSupportSystem.Models;
using TicketSupportSystem.Services;
using TicketSupportSystem.ViewModels;

namespace TicketSupportSystem.Pages.StaffView.Dashboard;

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
    [BindProperty(SupportsGet = true)] public int? Lookup { get; set; }

    public async Task<IActionResult> OnGetAsync()
    {
        var userId = _userManager.GetUserId(User);
         if (!int.TryParse(userId, out var staffId))
            {
            return RedirectToPage("/AccessDenied");
            }

        if (Lookup.HasValue) 
        {
            var result = await _staffTickets.TicketExistsAsync(Lookup.Value);
            if (result) return RedirectToPage("/StaffView/TicketViewer/Index", new { id = Lookup.Value });
            ModelState.AddModelError(nameof(Lookup), "That ticket does not exist"); 
            Tickets = await _staffTickets.ListAssignedTicketsAsync(staffId);
            return Page();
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
        return RedirectToPage("/StaffView/TicketViewer/Index", new { id = result });
    }

}
