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
    [InlineData("")]
    [InlineData("made-up-token")]
    public async Task Made_up_link_is_refused(string token)
    {
        await AddUserAsync();
        await RequestLinkAsync();

        await AssertRefusedAsync(token, currentPassword: OldPassword);
    }

// CHECKS
    private async Task AssertRefusedAsync(string token, string currentPassword)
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
    private async Task<bool> OpenLinkAsync(string token)
    {
        await using var db = _testdb.CreateContext();
        return await CreateService(db).ValidateForgotPasswordLinkAsync(token);
    }
    private async Task<bool> ResetAsync(string token, string newPassword = NewPassword)
    {
        await using var db = _testdb.CreateContext();
        return await CreateService(db).CompleteResetAsync(token, newPassword);
    }
    private VerificationService CreateService(AppDbContext db) => new(
        Options.Create(new AppOptions { BaseUrl = "https://test.local" }), db, _hasher, _emails, _codeHasher,
        new UserService(db, _hasher, _emails), new UniqueViolationDetection());

// HELPERS
    // Reads the token out of the newest email that has a link
    private string LatestToken()
    {
        var body = _emails.Sent.Last(e => e.Body.Contains("?token=")).Body;
        return Regex.Match(body, @"\?token=([A-Za-z0-9_-]+)").Groups[1].Value;
    }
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
