using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using TicketSupportSystem.Models;
using TicketSupportSystem.Services;
using TicketSupportSystem.ViewModels;

namespace TicketSupportSystem.Pages.StaffView.TicketViewer;

public class IndexModel : PageModel
{
    private readonly IStaffTicketService _staffTickets;
    private readonly UserManager<Staff> _userManager;

    public IndexModel(IStaffTicketService staffTickets, UserManager<Staff> userManager)
    {
        _staffTickets = staffTickets;
        _userManager = userManager;
    }

    public StaffTicketView Ticket { get; set; } = null!;

    // Same limits as the customer reply box and the Message.Response column.
    [BindProperty]
    [Required(ErrorMessage = "Please write a reply before submitting")]
    [StringLength(5000, ErrorMessage = "The reply cannot contain more than 5000 characters")]
    public string ReplyText { get; set; } = string.Empty;

    public async Task<IActionResult> OnGetAsync(int id)
    {
        if (!int.TryParse(_userManager.GetUserId(User), out var staffId))
        {
            return RedirectToPage("/AccessDenied");
        }

        var result = await _staffTickets.GetTicketForStaffAsync(id, staffId);
        if (result == null)
        {
            TempData["ErrorMessage"] = "Ticket not found";
            return RedirectToPage("/StaffView/Home");
        }
        Ticket = result;
        return Page();
    }

    public async Task<IActionResult> OnPostReplyAsync(int id)
    {
        if (!int.TryParse(_userManager.GetUserId(User), out var staffId))
        {
            return RedirectToPage("/AccessDenied");
        }

        if (!ModelState.IsValid)
        {
            var ticket = await _staffTickets.GetTicketForStaffAsync(id, staffId);
            if (ticket == null)
            {
                TempData["ErrorMessage"] = "Ticket not found";
                return RedirectToPage("/StaffView/Home");
            }
            Ticket = ticket;
            return Page();
        }

        var result = await _staffTickets.AddStaffReplyAsync(id, staffId, ReplyText, HttpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown");
        if (result)
        {
            TempData["SuccessMessage"] = "Response submitted successfully";
            return RedirectToPage();
        }

        TempData["ErrorMessage"] = "You are not permitted to reply to this ticket";
        return RedirectToPage();
    }
    public async Task<IActionResult> OnPostMarkResolvedAsync(int id)
    {
        if (!int.TryParse(_userManager.GetUserId(User), out var staffId))
        {
            return RedirectToPage("/AccessDenied");
        }
        var result = await _staffTickets.MarkAsResolvedAsync(id, staffId);
        if (!result) { TempData["ErrorMessage"] = "You cannot mark this ticket as resolved"; return RedirectToPage(); }
        TempData["SuccessMessage"] = "You have successfully marked this ticket as resolved";
        return RedirectToPage();
    }
}
