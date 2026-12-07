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
    [StringLength(5000, ErrorMessage = "The reply cannot contain more than 5000 characters")]
    public string? ReplyText { get; set; } = string.Empty;
    [BindProperty]
    [StringLength(5000, ErrorMessage = "The note cannot contain more than 5000 characters")]
    public string? InternalReplyText {get; set;} = string.Empty;
    public async Task<IActionResult> OnGetAsync(int id)
    {
        if (!int.TryParse(_userManager.GetUserId(User), out var staffId))
        {
            return RedirectToPage("/AccessDenied");
        }

        return await ShowTicketAsync(id, staffId);
    }

    public async Task<IActionResult> OnPostReplyAsync(int id)
    {
        if (!int.TryParse(_userManager.GetUserId(User), out var staffId))
        {
            return RedirectToPage("/AccessDenied");
        }
        if (string.IsNullOrWhiteSpace(ReplyText))
        {
            ModelState.AddModelError(nameof(ReplyText), "Please write a reply before submitting");
        }
        if (!ModelState.IsValid) return await ShowTicketAsync(id, staffId);

        var result = await _staffTickets.AddStaffReplyAsync(id, staffId, ReplyText!, HttpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown");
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

    public async Task<IActionResult> OnPostAddNoteAsync(int id)
    {
        if (!int.TryParse(_userManager.GetUserId(User), out var staffId))
        {
            return RedirectToPage("/AccessDenied");
        }
        if (string.IsNullOrWhiteSpace(InternalReplyText))
        {
            ModelState.AddModelError(nameof(InternalReplyText), "Please write a note before submitting");
        }
        if (!ModelState.IsValid) return await ShowTicketAsync(id, staffId);

        var result = await _staffTickets.AddInternalNoteAsync(id, staffId, InternalReplyText!, HttpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown", User.IsInRole(StaffRoles.Manager));
        if (!result)
        {
            TempData["ErrorMessage"] = "You do not have permission to perform this action";
            return RedirectToPage();
        }
        TempData["SuccessMessage"] = "Your note was added successfully";
        return RedirectToPage();
    }

    // The only place that returns Page(), so the view can never render without its ticket.
    private async Task<IActionResult> ShowTicketAsync(int id, int staffId)
    {
        var ticket = await _staffTickets.GetTicketForStaffAsync(id, staffId, User.IsInRole(StaffRoles.Manager));
        if (ticket == null)
        {
            TempData["ErrorMessage"] = "Ticket not found";
            return RedirectToPage("/StaffView/Home");
        }
        Ticket = ticket;
        return Page();
    }
}
