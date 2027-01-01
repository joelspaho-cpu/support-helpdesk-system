using Microsoft.EntityFrameworkCore;
using TicketSupportSystem.Models;
using TicketSupportSystem.Services;

namespace TicketSupportSystem.Tests;

[Collection(DatabaseCollection.Name)]
public class StaffTicketServiceTests : IAsyncLifetime
{
    public enum StaffAction { Reply, Resolve, Close, Escalate, AddNote }

    private const string TestIp = "127.0.0.1";
    private const string TestText = "Test text";
    private static readonly DateTime Now = DateTime.UtcNow;
    private readonly PostgresTestDatabase _testdb;

    public StaffTicketServiceTests(PostgresTestDatabase testdb)
    {
        _testdb = testdb;
    }

    // xUnit calls these before and after every test
    public Task InitializeAsync() => _testdb.ResetAsync();
    public Task DisposeAsync() => Task.CompletedTask;

// TAKE NEXT
    [Fact]
    public async Task Take_next_gives_the_highest_priority_then_the_oldest()
    {
        var advisor = await AddStaffAsync();
        var low = await AddTicketAsync(priority: TicketPriority.Low, createdAt: Now.AddDays(-3));
        var highNew = await AddTicketAsync(priority: TicketPriority.High, createdAt: Now.AddDays(-1));
        // Waiting on the customer but without an owner: this is how an escalated ticket can arrive
        var highOld = await AddTicketAsync(TicketStatus.AwaitingInteraction, priority: TicketPriority.High, createdAt: Now.AddDays(-2));

        Assert.Equal(highOld, await TakeNextAsync(advisor));
        Assert.Equal(highNew, await TakeNextAsync(advisor));
        Assert.Equal(low, await TakeNextAsync(advisor));
        Assert.Null(await TakeNextAsync(advisor)); // nothing left
    }
    [Fact]
    public async Task Take_next_never_gives_a_ticket_that_is_not_waiting_at_your_level()
    {
        var advisor = await AddStaffAsync();
        var manager = await AddStaffAsync(level: null); // only advisors have a level
        await AddTicketAsync(level: Level.Level2);
        await AddTicketAsync(assignedTo: await AddStaffAsync());
        await AddTicketAsync(TicketStatus.Resolved);
        await AddTicketAsync(TicketStatus.Closed);

        Assert.Null(await TakeNextAsync(advisor));

        var waiting = await AddTicketAsync();
        Assert.Null(await TakeNextAsync(manager));
        Assert.Equal(waiting, await TakeNextAsync(advisor));
    }
    [Fact]
    public async Task Ticket_taken_by_several_advisors_at_the_same_moment_goes_to_one()
    {
        var advisors = new List<int>();
        for (int i = 0; i < 10; i++) advisors.Add(await AddStaffAsync());

        // Several rounds, because one round alone does not always make the requests collide
        for (int round = 0; round < 5; round++)
        {
            var ticket = await AddTicketAsync();

            var results = await Task.WhenAll(advisors.Select(async id => (Advisor: id, Ticket: await TakeNextAsync(id))));

            var winner = Assert.Single(results, r => r.Ticket != null);
            Assert.Equal(ticket, winner.Ticket);
            Assert.Equal(winner.Advisor, (await GetTicketAsync(ticket)).AssignedToStaffID);
        }
    }

// WHO CAN ACT, AND WHEN
    [Theory]
    [InlineData(StaffAction.Reply, TicketStatus.AwaitingInteraction)]
    [InlineData(StaffAction.Resolve, TicketStatus.Resolved)]
    [InlineData(StaffAction.Close, TicketStatus.Closed)]
    [InlineData(StaffAction.Escalate, TicketStatus.AwaitingInteraction)]
    public async Task Only_the_assigned_advisor_can_act_and_only_that_ticket_changes(StaffAction action, TicketStatus statusAfter)
    {
        var owner = await AddStaffAsync();
        var otherAdvisor = await AddStaffAsync();
        var ticket = await AddTicketAsync(TicketStatus.AwaitingInteraction, assignedTo: owner);
        var ownersOtherTicket = await AddTicketAsync(TicketStatus.AwaitingInteraction, assignedTo: owner);

        Assert.False(await ActAsync(action, ticket, otherAdvisor));
        await AssertNothingSavedAsync(ticket, TicketStatus.AwaitingInteraction, owner);

        Assert.True(await ActAsync(action, ticket, owner));
        var saved = await GetTicketAsync(ticket);
        Assert.Equal(statusAfter, saved.Status);
        Assert.NotNull(saved.UpdatedAt);

        var untouched = await GetTicketAsync(ownersOtherTicket);
        Assert.Equal(TicketStatus.AwaitingInteraction, untouched.Status);
        Assert.Null(untouched.UpdatedAt);
    }
    [Theory]
    [InlineData(StaffAction.Reply, TicketStatus.Resolved)]
    [InlineData(StaffAction.Reply, TicketStatus.Closed)]
    [InlineData(StaffAction.Resolve, TicketStatus.Open)] // the customer is still waiting for an answer
    [InlineData(StaffAction.Resolve, TicketStatus.Closed)]
    [InlineData(StaffAction.Escalate, TicketStatus.Resolved)]
    [InlineData(StaffAction.Escalate, TicketStatus.Closed)]
    [InlineData(StaffAction.Close, TicketStatus.Closed)]
    public async Task Action_is_refused_in_the_wrong_status_and_saves_nothing(StaffAction action, TicketStatus status)
    {
        var owner = await AddStaffAsync();
        var ticket = await AddTicketAsync(status, assignedTo: owner);

        Assert.False(await ActAsync(action, ticket, owner));
        await AssertNothingSavedAsync(ticket, status, owner);
    }
    [Theory]
    [InlineData(StaffAction.Reply)]
    [InlineData(StaffAction.AddNote)]
    [InlineData(StaffAction.Close)]
    [InlineData(StaffAction.Escalate)]
    public async Task Empty_text_is_refused_and_saves_nothing(StaffAction action)
    {
        var owner = await AddStaffAsync();
        var ticket = await AddTicketAsync(assignedTo: owner);

        Assert.False(await ActAsync(action, ticket, owner, text: "   "));
        await AssertNothingSavedAsync(ticket, TicketStatus.Open, owner);
    }

// WHAT EACH ACTION SAVES
    [Fact]
    public async Task Reply_is_public_and_the_ticket_then_waits_for_the_customer()
    {
        var owner = await AddStaffAsync();
        var ticket = await AddTicketAsync(assignedTo: owner);

        Assert.True(await ActAsync(StaffAction.Reply, ticket, owner));

        Assert.Equal(TicketStatus.AwaitingInteraction, (await GetTicketAsync(ticket)).Status);
        await AssertOnlyMessageAsync(ticket, owner, isInternal: false, NoteType.Regular);
    }
    [Fact]
    public async Task Close_saves_the_reason_as_an_internal_note()
    {
        var owner = await AddStaffAsync();
        var ticket = await AddTicketAsync(assignedTo: owner);

        Assert.True(await ActAsync(StaffAction.Close, ticket, owner));

        Assert.Equal(owner, (await GetTicketAsync(ticket)).AssignedToStaffID); // still shows who closed it
        await AssertOnlyMessageAsync(ticket, owner, isInternal: true, NoteType.Closing);
    }
    [Fact]
    public async Task Escalated_ticket_goes_back_to_the_queue_at_the_new_level()
    {
        var owner = await AddStaffAsync();
        var seniorAdvisor = await AddStaffAsync(Level.Level2);
        var ticket = await AddTicketAsync(TicketStatus.AwaitingInteraction, assignedTo: owner);

        Assert.True(await ActAsync(StaffAction.Escalate, ticket, owner));

        await AssertOnlyMessageAsync(ticket, owner, isInternal: true, NoteType.Escalation);
        Assert.Null(await TakeNextAsync(owner));
        Assert.Equal(ticket, await TakeNextAsync(seniorAdvisor));
    }
    [Theory]
    [InlineData(Level.Level2, Level.Level1)]
    [InlineData(Level.Level2, Level.Level2)]
    [InlineData(Level.Level1, (Level)99)] // a made-up level sent by hand
    public async Task Escalating_to_anything_but_a_higher_level_is_refused(Level from, Level to)
    {
        var owner = await AddStaffAsync(from);
        var ticket = await AddTicketAsync(assignedTo: owner, level: from);

        Assert.False(await ActAsync(StaffAction.Escalate, ticket, owner, targetLevel: to));
        await AssertNothingSavedAsync(ticket, TicketStatus.Open, owner, from);
    }

// INTERNAL NOTES
    [Fact]
    public async Task Notes_need_the_owner_someone_who_wrote_on_the_ticket_or_a_manager()
    {
        var owner = await AddStaffAsync();
        var escalatingAdvisor = await AddStaffAsync();
        var manager = await AddStaffAsync(level: null);
        var stranger = await AddStaffAsync();
        var ticket = await AddTicketAsync(assignedTo: owner);
        var strangersTicket = await AddTicketAsync(assignedTo: stranger);
        Assert.True(await ActAsync(StaffAction.AddNote, strangersTicket, stranger)); // writing elsewhere must not count

        Assert.False(await ActAsync(StaffAction.AddNote, ticket, stranger));
        await AssertNothingSavedAsync(ticket, TicketStatus.Open, owner);

        Assert.True(await ActAsync(StaffAction.AddNote, ticket, owner));
        await AssertOnlyMessageAsync(ticket, owner, isInternal: true, NoteType.Regular);

        Assert.True(await ActAsync(StaffAction.AddNote, ticket, manager, isManager: true));

        // An advisor who escalated a ticket no longer owns it, but wrote on it
        var escalated = await AddTicketAsync(assignedTo: escalatingAdvisor);
        Assert.True(await ActAsync(StaffAction.Escalate, escalated, escalatingAdvisor));
        Assert.True(await ActAsync(StaffAction.AddNote, escalated, escalatingAdvisor));
    }
    [Fact]
    public async Task Note_on_a_closed_ticket_is_saved_without_changing_the_ticket()
    {
        var owner = await AddStaffAsync();
        var ticket = await AddTicketAsync(TicketStatus.Closed, assignedTo: owner);

        Assert.True(await ActAsync(StaffAction.AddNote, ticket, owner));

        await AssertOnlyMessageAsync(ticket, owner, isInternal: true, NoteType.Regular);
        var saved = await GetTicketAsync(ticket);
        Assert.Equal(TicketStatus.Closed, saved.Status);
        Assert.Null(saved.UpdatedAt);
    }

// BUTTONS
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Buttons_on_the_page_match_what_the_service_allows(bool isOwner)
    {
        var owner = await AddStaffAsync();
        var viewer = isOwner ? owner : await AddStaffAsync();

        foreach (var status in Enum.GetValues<TicketStatus>())
            foreach (var action in Enum.GetValues<StaffAction>())
            {
                var ticket = await AddTicketAsync(status, assignedTo: owner);
                var buttonShown = await IsButtonShownAsync(action, ticket, viewer);
                var allowed = await ActAsync(action, ticket, viewer);
                Assert.True(buttonShown == allowed, $"{action} on {status}: button {buttonShown}, service {allowed}");
            }
    }

// CHECKS
    private async Task AssertNothingSavedAsync(int ticketId, TicketStatus status, int assignedTo, Level level = Level.Level1)
    {
        await using var db = _testdb.CreateContext();
        Assert.False(await db.Messages.AnyAsync(m => m.TicketID == ticketId));
        var ticket = await db.Tickets.SingleAsync(t => t.TicketID == ticketId);
        Assert.Equal(status, ticket.Status);
        Assert.Equal(assignedTo, ticket.AssignedToStaffID);
        Assert.Equal(level, ticket.Level);
        Assert.Null(ticket.UpdatedAt);
    }
    private async Task AssertOnlyMessageAsync(int ticketId, int author, bool isInternal, NoteType noteType)
    {
        await using var db = _testdb.CreateContext();
        var message = await db.Messages.SingleAsync(m => m.TicketID == ticketId);
        Assert.Equal(TestText, message.Response);
        Assert.Equal(author, message.ResponseByStaffID);
        Assert.Equal(isInternal, message.IsInternal); // a customer can read anything that is not internal
        Assert.Equal(noteType, message.NoteType);
    }

// HELPERS
    // Each call uses its own context, like each request does in the app
    private async Task<int?> TakeNextAsync(int staffId)
    {
        await using var db = _testdb.CreateContext();
        return await new StaffTicketService(db).TakeNextTicketAsync(staffId);
    }
    private async Task<bool> ActAsync(StaffAction action, int ticketId, int staffId, string text = TestText,
        Level targetLevel = Level.Level2, bool isManager = false)
    {
        await using var db = _testdb.CreateContext();
        var service = new StaffTicketService(db);
        return action switch
        {
            StaffAction.Reply => await service.AddStaffReplyAsync(ticketId, staffId, text, TestIp),
            StaffAction.Resolve => await service.MarkAsResolvedAsync(ticketId, staffId),
            StaffAction.Close => await service.CloseTicketAsync(ticketId, staffId, text, TestIp),
            StaffAction.Escalate => await service.EscalateTicketAsync(ticketId, staffId, text, TestIp, targetLevel),
            StaffAction.AddNote => await service.AddInternalNoteAsync(ticketId, staffId, text, TestIp, isManager),
            _ => throw new ArgumentOutOfRangeException(nameof(action))
        };
    }
    private async Task<bool> IsButtonShownAsync(StaffAction action, int ticketId, int staffId)
    {
        await using var db = _testdb.CreateContext();
        var view = await new StaffTicketService(db).GetTicketForStaffAsync(ticketId, staffId, isManager: false);
        Assert.NotNull(view);
        return action switch
        {
            StaffAction.Reply => view.CanReply,
            StaffAction.Resolve => view.CanResolve,
            StaffAction.Close => view.CanClose,
            StaffAction.Escalate => view.CanEscalate,
            StaffAction.AddNote => view.CanAddNote,
            _ => throw new ArgumentOutOfRangeException(nameof(action))
        };
    }
    private async Task<Ticket> GetTicketAsync(int ticketId)
    {
        await using var db = _testdb.CreateContext();
        return await db.Tickets.SingleAsync(t => t.TicketID == ticketId);
    }
    private async Task<int> AddStaffAsync(Level? level = Level.Level1)
    {
        var staff = new Staff { DisplayName = "Test staff", Level = level, CreatedAt = Now };
        await SaveAsync(staff);
        return staff.Id;
    }
    // Every ticket comes with its own customer and category
    private async Task<int> AddTicketAsync(TicketStatus status = TicketStatus.Open, int? assignedTo = null,
        Level level = Level.Level1, TicketPriority priority = TicketPriority.Standard, DateTime? createdAt = null)
    {
        var ticket = new Ticket
        {
            User = new User
            {
                DisplayName = "Test customer",
                Email = $"{Guid.NewGuid()}@example.com",
                PasswordHash = "not-a-real-hash",
                Region = "GB",
                Language = "EN",
                CreatedAt = Now
            },
            Category = new Category { Name = "Test category", IsEnabled = true },
            Subject = "Test ticket",
            Description = "Test description",
            Status = status,
            AssignedToStaffID = assignedTo,
            Level = level,
            Priority = priority,
            IPAddress = TestIp,
            CreatedAt = createdAt ?? Now
        };
        await SaveAsync(ticket);
        return ticket.TicketID;
    }
    private async Task SaveAsync(object entity)
    {
        await using var db = _testdb.CreateContext();
        db.Add(entity);
        await db.SaveChangesAsync();
    }
}
