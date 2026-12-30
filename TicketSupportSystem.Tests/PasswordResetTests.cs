using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using TicketSupportSystem.Data;
using TicketSupportSystem.Models;
using TicketSupportSystem.Services;
using TicketSupportSystem.Tests.Fakes;

namespace TicketSupportSystem.Tests;

[Collection(DatabaseCollection.Name)]
public class PasswordResetTests : IAsyncLifetime
{
    private const string Email = "user@example.com";
    private const string OtherEmail = "other@example.com";
    private const string UnknownEmail = "nobody@example.com";
    private const string OldPassword = "Old-password-1";
    private const string NewPassword = "New-password-1";
    private const int MaxSends = 7; // same as VerificationService.MaxResends
    private readonly PostgresTestDatabase _testdb;
    private readonly HashingService _hasher = new();
    private readonly FakeEmailService _emails = new();
    private readonly CodeHashingService _codeHasher = new(Options.Create(new CodeHashingServiceOptions
    {
        CodeSecret = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
    }));

    public PasswordResetTests(PostgresTestDatabase testdb)
    {
        _testdb = testdb;
    }

    // xUnit calls these before and after every test
    public Task InitializeAsync() => _testdb.ResetAsync();
    public Task DisposeAsync() => Task.CompletedTask;

// ASKING FOR A LINK
    [Fact]
    public async Task Unknown_email_gets_the_same_answers_as_a_known_one_but_no_email()
    {
        await AddUserAsync();

        // Up to the limit and one past it, so the limit does not reveal who has an account either
        for (int i = 0; i <= MaxSends; i++)
            Assert.Equal(await RequestLinkAsync(Email), await RequestLinkAsync(UnknownEmail));

        Assert.DoesNotContain(_emails.Sent, e => e.To == UnknownEmail);
    }
    [Fact]
    public async Task No_link_is_sent_past_the_limit_and_the_last_one_still_works()
    {
        await AddUserAsync();
        for (int i = 0; i < MaxSends; i++)
            Assert.True(await RequestLinkAsync());

        Assert.False(await RequestLinkAsync());

        Assert.Equal(MaxSends, _emails.Sent.Count);
        Assert.True(await ResetAsync(LatestToken()));
    }
    [Fact]
    public async Task Database_never_holds_the_link_itself()
    {
        await AddUserAsync();
        await RequestLinkAsync();

        await using var db = _testdb.CreateContext();
        var saved = await db.PendingResets.SingleAsync();
        Assert.DoesNotContain(LatestToken(), saved.TokenHash);
    }

// USING A LINK
    [Fact]
    public async Task Link_sets_the_new_password_and_tells_the_owner()
    {
        await AddUserAsync();
        await RequestLinkAsync();

        Assert.True(await ResetAsync(LatestToken()));

        await AssertPasswordIsAsync(NewPassword);
        Assert.Equal(2, _emails.Sent.Count); // the link, then "your password was changed"
        Assert.Equal(Email, _emails.Sent[^1].To);
        Assert.Contains("password was changed", _emails.Sent[^1].Body);
    }
    [Fact]
    public async Task Reset_unlocks_an_account_locked_by_wrong_passwords()
    {
        await AddUserAsync(loginAttempts: 7);
        await RequestLinkAsync();

        Assert.True(await ResetAsync(LatestToken()));

        Assert.Equal(0, (await GetSavedUserAsync()).LoginAttempts);
    }
    [Fact]
    public async Task Reset_leaves_two_factor_login_on()
    {
        await AddUserAsync(has2fa: true);
        await RequestLinkAsync();

        Assert.True(await ResetAsync(LatestToken()));

        Assert.True((await GetSavedUserAsync()).Has2fa);
    }
    [Fact]
    public async Task Opening_the_link_does_not_use_it_up()
    {
        await AddUserAsync();
        await RequestLinkAsync();

        Assert.True(await OpenLinkAsync(LatestToken()));
        Assert.True(await OpenLinkAsync(LatestToken()));

        Assert.True(await ResetAsync(LatestToken()));
    }
    [Fact]
    public async Task Reset_never_touches_another_customer()
    {
        await AddUserAsync(email: OtherEmail, loginAttempts: 3); // added first, so a missing Id filter would pick this one
        await AddUserAsync();
        await RequestLinkAsync();

        Assert.True(await ResetAsync(LatestToken()));

        await AssertPasswordIsAsync(OldPassword, OtherEmail);
        Assert.Equal(3, (await GetSavedUserAsync(OtherEmail)).LoginAttempts);
    }

// LINKS THAT MUST BE REFUSED
    [Fact]
    public async Task Link_works_only_once()
    {
        await AddUserAsync();
        await RequestLinkAsync();
        var token = LatestToken();
        Assert.True(await ResetAsync(token));

        await AssertRefusedAsync(token, currentPassword: NewPassword);
    }
    [Fact]
    public async Task Expired_link_is_refused()
    {
        await AddUserAsync();
        await RequestLinkAsync();
        await using (var db = _testdb.CreateContext())
            await db.PendingResets.ExecuteUpdateAsync(s => s.SetProperty(p => p.ExpiresAt, DateTime.UtcNow.AddSeconds(-1)));

        await AssertRefusedAsync(LatestToken(), currentPassword: OldPassword);
    }
    [Fact]
    public async Task Asking_for_a_new_link_cancels_the_old_one()
    {
        await AddUserAsync();
        await RequestLinkAsync();
        var oldToken = LatestToken();
        await RequestLinkAsync();

        await AssertRefusedAsync(oldToken, currentPassword: OldPassword);
        Assert.True(await ResetAsync(LatestToken()));
    }
    [Theory]
    [InlineData(null)] // the page opened without ?token=
    [InlineData("")]
    [InlineData("made-up-token")]
    public async Task Missing_or_made_up_link_is_refused(string? token)
    {
        await AddUserAsync();
        await RequestLinkAsync();

        await AssertRefusedAsync(token, currentPassword: OldPassword);
    }

// SIMULTANEOUS REQUESTS
    [Fact]
    public async Task Simultaneous_link_requests_all_succeed_and_leave_one_working_link()
    {
        // Several rounds, each with a new customer, because one round alone does not always make the requests collide
        for (int round = 0; round < 5; round++)
        {
            var email = $"user{round}@example.com";
            await AddUserAsync(email);
            await RequestLinkAsync(email); // creates the send-count row, so the rest only race on the link itself

            var results = await Task.WhenAll(Enumerable.Range(0, MaxSends - 1).Select(_ => RequestLinkAsync(email)));

            Assert.All(results, Assert.True);
            var working = 0;
            foreach (var token in AllTokens(email))
                if (await OpenLinkAsync(token)) working++;
            Assert.Equal(1, working);
        }
    }
    [Fact]
    public async Task Link_used_twice_at_the_same_moment_changes_the_password_once()
    {
        await AddUserAsync();
        await RequestLinkAsync();
        var token = LatestToken();
        var passwords = Enumerable.Range(1, 5).Select(i => $"New-password-{i}").ToArray();

        var results = await Task.WhenAll(passwords.Select(p => ResetAsync(token, p)));

        Assert.Single(results, r => r);
        await AssertPasswordIsAsync(passwords[Array.IndexOf(results, true)]); // the one that was told it worked
        Assert.Equal(2, _emails.Sent.Count); // the link, then one "your password was changed"
    }

// WHEN SAVING FAILS
    [Fact]
    public async Task Failed_password_save_keeps_the_old_password_and_the_link()
    {
        await AddUserAsync();
        await RequestLinkAsync();

        await using (var db = _testdb.CreateContext())
        {
            // By now the link is already deleted, so this is the worst moment to fail
            db.SavingChanges += (_, _) => throw new DbUpdateException("Simulated failure while saving the password");
            await Assert.ThrowsAsync<DbUpdateException>(() => CreateService(db).CompleteResetAsync(LatestToken(), NewPassword));
        }

        await AssertPasswordIsAsync(OldPassword);
        Assert.Single(_emails.Sent); // only the link, no "your password was changed"
        Assert.True(await ResetAsync(LatestToken())); // the customer can try again with the same link
    }

// CHECKS
    private async Task AssertRefusedAsync(string? token, string currentPassword)
    {
        Assert.False(await OpenLinkAsync(token));
        Assert.False(await ResetAsync(token, "Attacker-password-1"));
        await AssertPasswordIsAsync(currentPassword);
    }
    private async Task AssertPasswordIsAsync(string password, string email = Email)
    {
        Assert.Equal(HashCheckResult.Success, _hasher.Verify(password, (await GetSavedUserAsync(email)).PasswordHash));
    }

// ACTIONS: each call gets its own context, like each request does in the app
    private async Task<bool> RequestLinkAsync(string email = Email)
    {
        await using var db = _testdb.CreateContext();
        return await CreateService(db).SendForgotPasswordLinkAsync(email);
    }
    private async Task<bool> OpenLinkAsync(string? token)
    {
        await using var db = _testdb.CreateContext();
        return await CreateService(db).ValidateForgotPasswordLinkAsync(token);
    }
    private async Task<bool> ResetAsync(string? token, string newPassword = NewPassword)
    {
        await using var db = _testdb.CreateContext();
        return await CreateService(db).CompleteResetAsync(token, newPassword);
    }
    private VerificationService CreateService(AppDbContext db) => new(
        Options.Create(new AppOptions { BaseUrl = "https://test.local" }), db, _hasher, _emails, _codeHasher,
        new UserService(db, _hasher, _emails), new UniqueViolationDetection());

// HELPERS
    // Reads the tokens out of the emails that have a link, oldest first
    private List<string> AllTokens(string email = Email) => _emails.Sent
        .Where(e => e.To == email)
        .Select(e => Regex.Match(e.Body, @"\?token=([A-Za-z0-9_-]+)"))
        .Where(m => m.Success)
        .Select(m => m.Groups[1].Value)
        .ToList();
    private string LatestToken() => AllTokens().Last();
    private async Task AddUserAsync(string email = Email, int loginAttempts = 0, bool has2fa = false)
    {
        await using var db = _testdb.CreateContext();
        db.Users.Add(new User
        {
            DisplayName = "Test customer",
            Email = email,
            PasswordHash = _hasher.Hash(OldPassword),
            Region = "GB",
            Language = "EN",
            CreatedAt = DateTime.UtcNow,
            LoginAttempts = loginAttempts,
            Has2fa = has2fa
        });
        await db.SaveChangesAsync();
    }
    private async Task<User> GetSavedUserAsync(string email = Email)
    {
        await using var db = _testdb.CreateContext();
        return await db.Users.SingleAsync(u => u.Email == email);
    }
}
