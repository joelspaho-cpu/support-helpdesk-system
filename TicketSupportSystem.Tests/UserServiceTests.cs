using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using TicketSupportSystem.Models;
using TicketSupportSystem.Services;
using TicketSupportSystem.Tests.Fakes;

namespace TicketSupportSystem.Tests;

[Collection(DatabaseCollection.Name)]
public class UserServiceTests : IAsyncLifetime
{
    private const string Email = "user@example.com";
    private const string OtherEmail = "other@example.com";
    private const string Password = "Correct-password-1";
    private const string WrongPassword = "Wrong-password-1";
    private const string NewPassword = "New-password-1";
    private const int MaxLoginAttempts = 7; // same as UserService, where it is private
    private readonly PostgresTestDatabase _testdb;
    private readonly HashingService _hasher = new();

    public UserServiceTests(PostgresTestDatabase testdb)
    {
        _testdb = testdb;
    }

    // xUnit calls these before and after every test
    public Task InitializeAsync() => _testdb.ResetAsync();
    public Task DisposeAsync() => Task.CompletedTask;

// LOGIN
    [Fact]
    public async Task Correct_password_signs_you_in()
    {
        var userId = await AddUserAsync();

        var outcome = await LoginAsync(Password);

        Assert.Equal(LoginResult.Success, outcome.Result);
        Assert.Equal(userId, outcome.User?.UserID);
    }
    [Fact]
    public async Task Wrong_password_is_refused_and_counted()
    {
        await AddUserAsync();

        var outcome = await LoginAsync(WrongPassword);

        Assert.Equal(LoginResult.InvalidCredentials, outcome.Result);
        Assert.Null(outcome.User);
        Assert.Equal(1, (await GetSavedUserAsync()).LoginAttempts);
    }
    [Fact]
    public async Task Unknown_email_gets_the_same_answer_as_a_wrong_password()
    {
        await AddUserAsync();

        var unknownEmail = await LoginAsync(Password, "nobody@example.com");
        var wrongPassword = await LoginAsync(WrongPassword);

        // A different answer would tell an attacker which emails have accounts
        Assert.Equal(LoginResult.InvalidCredentials, unknownEmail.Result);
        Assert.Equal(wrongPassword, unknownEmail);
    }
    [Fact]
    public async Task Email_is_matched_whatever_its_capitals_and_spaces()
    {
        await AddUserAsync();

        Assert.Equal(LoginResult.Success, (await LoginAsync(Password, " USER@Example.com ")).Result);
    }
    [Fact]
    public async Task Weaker_password_hash_is_replaced_at_login()
    {
        // Same password, hashed with fewer rounds than today's default
        var oldHasher = new PasswordHasher<object>(Options.Create(new PasswordHasherOptions { IterationCount = 10_000 }));
        var oldHash = oldHasher.HashPassword(new object(), Password);
        await AddUserAsync(passwordHash: oldHash);

        Assert.Equal(LoginResult.Success, (await LoginAsync(Password)).Result);

        var newHash = (await GetSavedUserAsync()).PasswordHash;
        Assert.NotEqual(oldHash, newHash);
        Assert.Equal(HashCheckResult.Success, _hasher.Verify(Password, newHash));
    }

// LOCKOUT
    [Fact]
    public async Task Seven_wrong_passwords_lock_the_account_even_for_the_correct_password()
    {
        await AddUserAsync();
        for (int i = 0; i < MaxLoginAttempts; i++)
            Assert.Equal(LoginResult.InvalidCredentials, (await LoginAsync(WrongPassword)).Result);

        var outcome = await LoginAsync(Password);

        Assert.Equal(LoginResult.Locked, outcome.Result);
        Assert.Null(outcome.User);
        Assert.Equal(MaxLoginAttempts, (await GetSavedUserAsync()).LoginAttempts);
    }
    [Fact]
    public async Task Many_guesses_at_the_same_moment_cannot_get_past_the_limit()
    {
        await AddUserAsync();

        var outcomes = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => LoginAsync(WrongPassword)));

        Assert.Equal(MaxLoginAttempts, outcomes.Count(o => o.Result == LoginResult.InvalidCredentials)); // password checked
        Assert.Equal(20 - MaxLoginAttempts, outcomes.Count(o => o.Result == LoginResult.Locked)); // refused without checking it
    }
    [Fact]
    public async Task Correct_password_still_works_on_the_last_attempt()
    {
        await AddUserAsync(loginAttempts: MaxLoginAttempts - 1);

        Assert.Equal(LoginResult.Success, (await LoginAsync(Password)).Result);
    }
    [Fact]
    public async Task Successful_login_resets_the_failed_attempts()
    {
        await AddUserAsync(loginAttempts: 3);

        Assert.Equal(LoginResult.Success, (await LoginAsync(Password)).Result);
        Assert.Equal(0, (await GetSavedUserAsync()).LoginAttempts);
    }
    [Fact]
    public async Task Customer_with_locked_status_cannot_sign_in()
    {
        await AddUserAsync(status: UserStatus.Locked);

        Assert.Equal(LoginResult.Locked, (await LoginAsync(Password)).Result);
    }

// SETTINGS
    [Theory]
    [InlineData(WrongPassword)]
    [InlineData("")]
    [InlineData(null)]
    public async Task Settings_change_without_the_current_password_is_refused_and_saves_nothing(string? currentPassword)
    {
        var userId = await AddUserAsync(has2fa: true);

        var result = await ChangeSettingsAsync(userId, currentPassword, newPassword: NewPassword, displayName: "Hacked", has2fa: false);

        Assert.Equal(SettingsUpdateResult.WrongPassword, result);
        var saved = await GetSavedUserAsync();
        Assert.Equal("Test customer", saved.DisplayName);
        Assert.True(saved.Has2fa);
        Assert.Equal(HashCheckResult.Success, _hasher.Verify(Password, saved.PasswordHash));
    }
    [Fact]
    public async Task Settings_change_with_the_current_password_is_saved()
    {
        var userId = await AddUserAsync();

        var result = await ChangeSettingsAsync(userId, Password, displayName: "New name", has2fa: true);

        Assert.Equal(SettingsUpdateResult.Success, result);
        var saved = await GetSavedUserAsync();
        Assert.Equal("New name", saved.DisplayName);
        Assert.True(saved.Has2fa);
        // No new password was given, so the old one still works
        Assert.Equal(LoginResult.Success, (await LoginAsync(Password)).Result);
    }
    [Fact]
    public async Task After_a_password_change_only_the_new_password_works()
    {
        var userId = await AddUserAsync();

        Assert.Equal(SettingsUpdateResult.Success, await ChangeSettingsAsync(userId, Password, newPassword: NewPassword));

        Assert.Equal(LoginResult.InvalidCredentials, (await LoginAsync(Password)).Result);
        Assert.Equal(LoginResult.Success, (await LoginAsync(NewPassword)).Result);
    }

// OTHER CUSTOMERS
    [Fact]
    public async Task Signing_in_never_changes_another_customers_failed_attempts()
    {
        await AddUserAsync();
        await AddUserAsync(email: OtherEmail, loginAttempts: 3);

        await LoginAsync(WrongPassword);
        Assert.Equal(3, (await GetSavedUserAsync(OtherEmail)).LoginAttempts);

        Assert.Equal(LoginResult.Success, (await LoginAsync(Password)).Result);
        Assert.Equal(3, (await GetSavedUserAsync(OtherEmail)).LoginAttempts);
    }
    [Fact]
    public async Task Settings_change_never_touches_another_customer()
    {
        await AddUserAsync(email: OtherEmail); // added first, so a missing Id filter would pick this one
        var userId = await AddUserAsync();

        Assert.Equal(SettingsUpdateResult.Success, await ChangeSettingsAsync(userId, Password, newPassword: NewPassword, displayName: "New name"));

        var other = await GetSavedUserAsync(OtherEmail);
        Assert.Equal("Test customer", other.DisplayName);
        Assert.Equal(HashCheckResult.Success, _hasher.Verify(Password, other.PasswordHash));
        Assert.Equal("New name", (await GetSavedUserAsync()).DisplayName);
    }

// ACTIONS: each call gets its own context, like each request does in the app
    private async Task<LoginOutcome> LoginAsync(string password, string email = Email)
    {
        await using var db = _testdb.CreateContext();
        return await new UserService(db, _hasher, new FakeEmailService()).AuthenticateAsync(email, password);
    }
    private async Task<SettingsUpdateResult> ChangeSettingsAsync(int userId, string? currentPassword, string? newPassword = null, string? displayName = null, bool has2fa = false)
    {
        await using var db = _testdb.CreateContext();
        return await new UserService(db, _hasher, new FakeEmailService())
            .ChangeSettingsAsync(userId, currentPassword, has2fa, DisplayName: displayName, newPassword: newPassword);
    }

// HELPERS
    // Saves a customer whose password is Password (unless given another hash), and returns its Id
    private async Task<int> AddUserAsync(int loginAttempts = 0, UserStatus status = UserStatus.Active, bool has2fa = false, string? passwordHash = null, string email = Email)
    {
        var user = new User
        {
            DisplayName = "Test customer",
            Email = email,
            PasswordHash = passwordHash ?? _hasher.Hash(Password),
            Region = "GB",
            Language = "EN",
            CreatedAt = DateTime.UtcNow,
            LoginAttempts = loginAttempts,
            Status = status,
            Has2fa = has2fa
        };
        await using var db = _testdb.CreateContext();
        db.Users.Add(user);
        await db.SaveChangesAsync();
        return user.UserID;
    }
    // Reads a customer back from the database
    private async Task<User> GetSavedUserAsync(string email = Email)
    {
        await using var db = _testdb.CreateContext();
        return await db.Users.SingleAsync(u => u.Email == email);
    }
}
