using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using TicketSupportSystem.Models;

namespace TicketSupportSystem.Pages.StaffView;

// Redirect-only page: sends each staff member to the home page for their role. Never renders.
public class HomeModel : PageModel
{
    public IActionResult OnGet()
    {
        if (User.IsInRole(StaffRoles.Advisor)) return RedirectToPage("Dashboard/Index");
        if (User.IsInRole(StaffRoles.Manager)) return RedirectToPage("WIP/WIP");
        if (User.IsInRole(StaffRoles.Admin)) return RedirectToPage("WIP/WIP");
        if (User.IsInRole(StaffRoles.Engineer)) return RedirectToPage("WIP/WIP");
        return RedirectToPage("/AccessDenied");
    }
}
