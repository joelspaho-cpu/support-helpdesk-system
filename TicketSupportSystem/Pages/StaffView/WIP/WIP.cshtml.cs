using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace TicketSupportSystem.Pages.StaffView;

public class WipModel : PageModel
{
    public IActionResult OnGet()
    {
       return Page();
    }
}
