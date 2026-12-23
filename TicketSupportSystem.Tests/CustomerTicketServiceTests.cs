using Microsoft.EntityFrameworkCore;
using TicketSupportSystem.Data;
using TicketSupportSystem.Models;
using TicketSupportSystem.Services;
using TicketSupportSystem.ViewModels;

namespace TicketSupportSystem.Tests;

[Collection(DatabaseCollection.Name)]
public class CustomerTicketServiceTests : IAsyncLifetime
{
    private const string TestIp = "127.0.0.1";
    private readonly PostgresTestDatabase _testdb;
    private readonly AppDbContext _db; // the services' context; tests check results with a new one
    private readonly TicketService _tickets;
    private readonly MessageService _messages;
    private const string Email1 = "user1@example.com";
    private const string Email2 = "user2@example.com";

    public CustomerTicketServiceTests(PostgresTestDatabase testdb)
    {
        _testdb = testdb;
        _db = _testdb.CreateContext();
        _tickets = new TicketService(_db, new CategoryService(_db));
        _messages = new MessageService(_db);
    }

    // xUnit calls these before and after every test
    public Task InitializeAsync() => _testdb.ResetAsync();
    public async Task DisposeAsync() => await _db.DisposeAsync();

// READING
    [Fact]
    public async Task Customer_cannot_open_another_customers_ticket()
    {
        var user1 = await AddUserAsync(Email1);
        var user2 = await AddUserAsync(Email2);
        var ticketId = await AddTicketAsync(user1);

        Assert.Null(await _tickets.GetTicketForUserAsync(ticketId, user2));
        Assert.NotNull(await _tickets.GetTicketForUserAsync(ticketId, user1));
    }
    [Fact]
    public async Task Ticket_list_shows_only_your_own_tickets()
    {
        var user1 = await AddUserAsync(Email1);
        var user2 = await AddUserAsync(Email2);
        var ticketId = await AddTicketAsync(user1);
        await AddTicketAsync(user2);

        var onlyTicket = Assert.Single(await _tickets.ListTicketSummariesForUserAsync(user1));
        Assert.Equal(ticketId, onlyTicket.TicketID);
    }
    [Fact]
    public async Task Customer_cannot_read_messages_on_another_customers_ticket()
    {
        var user1 = await AddUserAsync(Email1);
        var user2 = await AddUserAsync(Email2);
        var ticketId = await AddTicketAsync(user1);
        Assert.True(await _messages.AddUserReplyAsync(ticketId, user1, "visible reply", TestIp));

        Assert.Empty(await _messages.GetPublicMessagesAsync(ticketId, user2));
        Assert.NotEmpty(await _messages.GetPublicMessagesAsync(ticketId, user1));
    }
    [Fact]
    public async Task Internal_notes_are_never_shown_to_the_customer()
    {
        var user = await AddUserAsync(Email1);
        var staff = await AddStaffAsync();
        var ticketId = await AddTicketAsync(user);
        Assert.True(await _messages.AddUserReplyAsync(ticketId, user, "visible reply", TestIp));
        await AddInternalNoteAsync(ticketId, staff, "secret note");

        var onlyMessage = Assert.Single(await _messages.GetPublicMessagesAsync(ticketId, user));
        Assert.Equal("visible reply", onlyMessage.Response);
    }

// REPLYING
    [Fact]
    public async Task Reply_to_another_customers_ticket_is_refused_and_saves_nothing()
    {
        var user1 = await AddUserAsync(Email1);
        var user2 = await AddUserAsync(Email2);
        var ticketId = await AddTicketAsync(user1, TicketStatus.AwaitingInteraction);

        Assert.False(await _messages.AddUserReplyAsync(ticketId, user2, "refused reply", TestIp));
        await AssertReplySavedNothingAsync(TicketStatus.AwaitingInteraction);
    }
    [Fact]
    public async Task Reply_to_a_closed_ticket_is_refused_and_saves_nothing()
    {
        var user = await AddUserAsync(Email1);
        var ticketId = await AddTicketAsync(user, TicketStatus.Closed);

        Assert.False(await _messages.AddUserReplyAsync(ticketId, user, "refused reply", TestIp));
        await AssertReplySavedNothingAsync(TicketStatus.Closed);
    }

// CREATING
    [Fact]
    public async Task Ticket_cannot_be_created_with_a_disabled_category()
    {
        var user = await AddUserAsync(Email1);
        var category = await AddCategoryAsync(false);
        var result = await _tickets.CreateTicketAsync(user, "Test ticket", "Test description", category, TestIp);
        Assert.Null(result);
        await using var db = _testdb.CreateContext();
        Assert.Empty(await db.Tickets.ToListAsync());
    }
    [Fact]
    public async Task Ticket_cannot_be_created_with_an_unknown_category()
    {
        var user = await AddUserAsync(Email1);
        var result = await _tickets.CreateTicketAsync(user, "Test ticket", "Test description", 0, TestIp);
        Assert.Null(result);
        await using var db = _testdb.CreateContext();
        Assert.Empty(await db.Tickets.ToListAsync());
        var enabled = await AddCategoryAsync();
        Assert.NotNull(await _tickets.CreateTicketAsync(user, "Test ticket", "Test description", enabled, TestIp));
    }

// CHECKS
    // A saved reply adds a message, sets the ticket to Open and sets UpdatedAt.
    // Start the ticket in any status but Open, or the status change can't be seen.
    private async Task AssertReplySavedNothingAsync(TicketStatus statusBefore)
    {
        await using var db = _testdb.CreateContext();
        Assert.Empty(await db.Messages.ToListAsync());
        var ticket = await db.Tickets.SingleAsync();
        Assert.Equal(statusBefore, ticket.Status);
        Assert.Null(ticket.UpdatedAt);
    }

// HELPERS: each one saves a row and returns its Id
    private async Task<int> AddUserAsync(string email)
    {
        var user = new User
        {
            DisplayName = "Test customer",
            Email = email,
            PasswordHash = "not-a-real-hash",
            Region = "GB",
            Language = "EN",
            CreatedAt = DateTime.UtcNow
        };
        await SaveAsync(user);
        return user.UserID;
    }
    private async Task<int> AddStaffAsync()
    {
        var staff = new Staff { DisplayName = "Test advisor", Level = Level.Level1, CreatedAt = DateTime.UtcNow };
        await SaveAsync(staff);
        return staff.Id;
    }
    private async Task<int> AddCategoryAsync(bool isEnabled = true)
    {
        var category = new Category { Name = "Test category", IsEnabled = isEnabled };
        await SaveAsync(category);
        return category.CategoryID;
    }
    private async Task<int> AddTicketAsync(int userId, TicketStatus status = TicketStatus.Open)
    {
        var ticket = new Ticket
        {
            UserID = userId,
            CategoryID = await AddCategoryAsync(),
            Subject = "Test ticket",
            Description = "Test description",
            Status = status,
            IPAddress = TestIp,
            CreatedAt = DateTime.UtcNow
        };
        await SaveAsync(ticket);
        return ticket.TicketID;
    }
    private async Task AddInternalNoteAsync(int ticketId, int staffId, string text)
    {
        await SaveAsync(new Message
        {
            TicketID = ticketId,
            ResponseByStaffID = staffId,
            Response = text,
            IsInternal = true,
            IPAddress = TestIp,
            PostedAt = DateTime.UtcNow
        });
    }
    private async Task SaveAsync(object entity)
    {
        await using var db = _testdb.CreateContext();
        db.Add(entity);
        await db.SaveChangesAsync();
    }
}
