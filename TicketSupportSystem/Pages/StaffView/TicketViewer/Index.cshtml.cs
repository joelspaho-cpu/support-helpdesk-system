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
    [BindProperty]
    [StringLength(5000, ErrorMessage = "The reason cannot contain more than 5000 characters")]
    public string? InternalCloseText {get; set;} = string.Empty;
    [BindProperty]
    [StringLength(5000, ErrorMessage = "The reason cannot contain more than 5000 characters")]
    public string? InternalEscalateText {get; set;} = string.Empty;
    [BindProperty]
    public Level? TargetLevel {get; set;}
    public async Task<IActionResult> OnGetAsync(int id)
    {
        var staffId = GetStaffId();
        if (staffId is null) return RedirectToPage("/AccessDenied");

        return await ShowTicketAsync(id, staffId.Value);
    }

    public async Task<IActionResult> OnPostReplyAsync(int id)
    {
        var staffId = GetStaffId();
        if (staffId is null) return RedirectToPage("/AccessDenied");
    
        if (string.IsNullOrWhiteSpace(ReplyText))
        {
            ModelState.AddModelError(nameof(ReplyText), "Please write a reply before submitting");
        }
        if (!ModelState.IsValid) return await ShowTicketAsync(id, staffId.Value);

        var result = await _staffTickets.AddStaffReplyAsync(id, staffId.Value, ReplyText!, GetIpAddress());
        return RedirectWithMessage(result, "Response submitted successfully", "You are not permitted to reply to this ticket");
    }

    public async Task<IActionResult> OnPostMarkResolvedAsync(int id)
    {
        var staffId = GetStaffId();
        if (staffId is null) return RedirectToPage("/AccessDenied");

        var result = await _staffTickets.MarkAsResolvedAsync(id, staffId.Value);
        return RedirectWithMessage(result, "You have successfully marked this ticket as resolved", "You cannot mark this ticket as resolved");
    }

    public async Task<IActionResult> OnPostAddNoteAsync(int id)
    {
        var staffId = GetStaffId();
        if (staffId is null) return RedirectToPage("/AccessDenied");
        if (string.IsNullOrWhiteSpace(InternalReplyText)) ModelState.AddModelError(nameof(InternalReplyText), "Please write a note before submitting");
        
        if (!ModelState.IsValid) return await ShowTicketAsync(id, staffId.Value);

        var result = await _staffTickets.AddInternalNoteAsync(id, staffId.Value, InternalReplyText!, GetIpAddress(), User.IsInRole(StaffRoles.Manager));
        return RedirectWithMessage(result, "Your note was added successfully", "You do not have permission to perform this action");
    }
    public async Task<IActionResult> OnPostMarkClosedAsync(int id)
    {
        var staffId = GetStaffId();
        if (staffId is null) return RedirectToPage("/AccessDenied");
        if (string.IsNullOrWhiteSpace(InternalCloseText)) ModelState.AddModelError(nameof(InternalCloseText), "Please give a reason for closing the ticket");

        if (!ModelState.IsValid) return await ShowTicketAsync(id, staffId.Value);

        var result = await _staffTickets.CloseTicketAsync(id, staffId.Value, InternalCloseText!, GetIpAddress());
        return RedirectWithMessage(result, "The ticket has been closed", "You cannot close this ticket");
    }
    public async Task<IActionResult> OnPostEscalateAsync(int id)
    {
        var staffId = GetStaffId();
        if (staffId is null) return RedirectToPage("/AccessDenied");
        if (string.IsNullOrWhiteSpace(InternalEscalateText)) ModelState.AddModelError(nameof(InternalEscalateText), "Please give a reason for escalating this ticket");
        if (TargetLevel == null) ModelState.AddModelError(nameof(TargetLevel), "Please select a valid department to escalate to");

        if (!ModelState.IsValid) return await ShowTicketAsync(id, staffId.Value);

        var result = await _staffTickets.EscalateTicketAsync(id, staffId.Value, InternalEscalateText!, GetIpAddress(), TargetLevel!.Value);
        return RedirectWithMessage(result, "You have successfully escalated this ticket", "You cannot escalate this ticket at this time");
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
    private int? GetStaffId() 
    {
        if (!int.TryParse(_userManager.GetUserId(User), out var staffId))
        {
            return null;
        }
        return staffId;
    }

    private string GetIpAddress() => HttpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";

    // Post/Redirect/Get: one message, success or error, then back to this ticket.
    private IActionResult RedirectWithMessage(bool succeeded, string successMessage, string errorMessage)
    {
        if (succeeded) TempData["SuccessMessage"] = successMessage;
        else TempData["ErrorMessage"] = errorMessage;
        return RedirectToPage();
    }
}
