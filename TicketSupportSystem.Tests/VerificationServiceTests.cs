using TicketSupportSystem.Services;
using System.Security.Cryptography;
using TicketSupportSystem.Tests.Fakes;
using Microsoft.Extensions.Options;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using TicketSupportSystem.Data;
using TicketSupportSystem.Models;

namespace TicketSupportSystem.Tests;

[Collection(DatabaseCollection.Name)]
public class VerificationServiceTests : IAsyncLifetime
{
    private readonly PostgresTestDatabase _testdb;
    private readonly FakeEmailService _testemail = new();
    private sealed record InsertUserResult(int? UserId, Guid? PendingId);
    private const string TestEmail = "test@test.com";
    private readonly VerificationService _sut;
    private readonly AppDbContext _db;
    private readonly CodeHashingService _codeHasher = new(Options.Create(new CodeHashingServiceOptions
    {
        CodeSecret = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
    }));
    public VerificationServiceTests(PostgresTestDatabase testdb)
    {
        _testdb = testdb;
        _db = _testdb.CreateContext();
        _sut = CreateService(_db);
    }
    [Fact]
    public async Task Verify_User_And_Create_Account_with_correct_code()
    {
        var start = await StartRegistrationAsync();
        var final = await _sut.RegisterVerifyAsync(start, LatestCode());
        
        var exists = await _db.Users.AnyAsync(u => u.Email == TestEmail);
        Assert.True(exists);     
        Assert.Equal(VerificationResult.Success, final);
    }
    [Fact]
    public async Task Verify_User_And_Ensure_No_Account_Is_Created_with_Incorrect_Code()
    {
        var start = await StartRegistrationAsync();
        var wrongCode = LatestCode() + 1;
        var final = await _sut.RegisterVerifyAsync(start, wrongCode);

        var exists = await _db.Users.AnyAsync(u => u.Email == TestEmail);
        Assert.Equal(VerificationResult.InvalidCode, final);
        Assert.False(exists);     
    }
    [Fact]
    public async Task Max_Code_Insertions_Locks_Out_Even_If_Correct_Code_Is_Entered()
    {
        var start = await StartRegistrationAsync();
        var wrongCode = LatestCode() + 1;
        for (int i = 0; i < _sut.MaxAttempts; i++)
          {  await _sut.RegisterVerifyAsync(start, wrongCode);  }

        var final = await _sut.RegisterVerifyAsync(start, LatestCode());

        var exists = await _db.Users.AnyAsync(u => u.Email == TestEmail);
        Assert.Equal(VerificationResult.TooManyAttempts, final);
        Assert.False(exists);
    }
    [Fact]
    public async Task Expired_code_is_rejected_even_when_correct()
    {
        var start = await StartRegistrationAsync();
        var result = await _db.PendingRegistrations.FirstOrDefaultAsync(u => u.Id == start);
        Assert.NotNull(result);
        result.ExpiresAt = DateTime.UtcNow.AddMinutes(-1);
        await _db.SaveChangesAsync();
        var final = await _sut.RegisterVerifyAsync(result.Id, LatestCode());
        Assert.Equal(VerificationResult.Expired, final);
        Assert.Single(_testemail.Sent);
    }
    [Fact]
    public async Task Resend_replaces_code_and_old_code_is_rejected()
    {
        var start = await StartRegistrationAsync();
        var oldCode = LatestCode();
        var resend = await _sut.ResendAsync(start);
        Assert.Equal(ResendResult.Success, resend);
        var newCode = LatestCode();
        var verification = await _sut.RegisterVerifyAsync(start, oldCode);
        Assert.Equal(VerificationResult.InvalidCode, verification);
        var verification2 = await _sut.RegisterVerifyAsync(start, newCode);
        Assert.Equal(VerificationResult.Success, verification2);
        Assert.Equal(2, _testemail.Sent.Count);
    }
    [Fact]
    public async Task Correct_code_signs_you_in()
    {
        var result = await InsertUserAndStartLogin();
        Assert.NotNull(result.PendingId);
        var code = LatestCode();
        var codeResult = await _sut.TwoFactorVerifyAsync(result.PendingId.Value, code);
        Assert.Equal(new TwoFactorOutcome(VerificationResult.Success, result.UserId, true), codeResult);
    }
    [Fact]
    public async Task Wrong_code_doesnt_sign_you_in()
    {
        var result = await InsertUserAndStartLogin();
        Assert.NotNull(result.PendingId);
        var code = LatestCode() + 1;
        var codeResult = await _sut.TwoFactorVerifyAsync(result.PendingId.Value, code);
        Assert.Equal(new TwoFactorOutcome(VerificationResult.InvalidCode), codeResult);
    }
    [Fact]
    public async Task Expired_login_code_is_refused_even_when_correct()
    {
        var login = await InsertUserAndStartLogin();
        await using (var db = _testdb.CreateContext())
            await db.PendingLogins.ExecuteUpdateAsync(s => s.SetProperty(p => p.ExpiresAt, DateTime.UtcNow.AddSeconds(-1)));

        Assert.Equal(VerificationResult.Expired, await VerifyInOwnRequestAsync(login.PendingId!.Value, LatestCode()));
    }
    [Fact]
    public async Task Seven_wrong_login_codes_block_even_the_correct_one()
    {
        var login = await InsertUserAndStartLogin();
        var code = LatestCode();
        for (int i = 0; i < _sut.MaxAttempts; i++)
            Assert.Equal(VerificationResult.InvalidCode, await VerifyInOwnRequestAsync(login.PendingId!.Value, code + 1));

        Assert.Equal(VerificationResult.TooManyAttempts, await VerifyInOwnRequestAsync(login.PendingId!.Value, code));
    }
    [Fact]
    public async Task Signing_in_again_sends_a_new_code_and_cancels_the_old_one()
    {
        var first = await InsertUserAndStartLogin();
        var oldCode = LatestCode();

        var second = await _sut.StartLoginAsync(first.UserId!.Value, true);

        Assert.Equal(StartLoginResult.CodeSent, second.Result);
        Assert.Equal(2, _testemail.Sent.Count);
        Assert.Equal(VerificationResult.NotFound, await VerifyInOwnRequestAsync(first.PendingId!.Value, oldCode));
        Assert.Equal(VerificationResult.Success, await VerifyInOwnRequestAsync(second.PendingLoginId!.Value, LatestCode()));
    }
    [Fact]
    public async Task Resent_login_code_works_and_the_old_one_does_not()
    {
        var login = await InsertUserAndStartLogin();
        var oldCode = LatestCode();

        await using (var db = _testdb.CreateContext())
            Assert.Equal(ResendResult.Success, await CreateService(db).ResendLoginAsync(login.PendingId!.Value));

        Assert.Equal(VerificationResult.InvalidCode, await VerifyInOwnRequestAsync(login.PendingId.Value, oldCode));
        Assert.Equal(VerificationResult.Success, await VerifyInOwnRequestAsync(login.PendingId.Value, LatestCode()));
    }
    [Fact]
    public async Task One_customers_login_never_affects_another_customers_code()
    {
        var other = await InsertUserAndStartLogin("other@test.com");
        var otherCode = LatestCode();

        // Entering a code counts the attempt and then deletes the sign-in; both must only touch this customer's row
        var login = await InsertUserAndStartLogin();
        Assert.Equal(VerificationResult.Success, await VerifyInOwnRequestAsync(login.PendingId!.Value, LatestCode()));

        await using (var db = _testdb.CreateContext())
            Assert.Equal(0, (await db.PendingLogins.SingleAsync()).AttemptCount); // only the other customer's is left
        Assert.Equal(VerificationResult.Success, await VerifyInOwnRequestAsync(other.PendingId!.Value, otherCode));
    }
    [Fact]
    public async Task Code_used_several_times_at_the_same_moment_signs_in_once()
    {
        // Several rounds, because one round alone does not always make the requests collide
        for (int round = 0; round < 10; round++)
        {
            await _testdb.ResetAsync();
            _db.ChangeTracker.Clear(); // forget the last round's customer, whose Id is used again
            var login = await InsertUserAndStartLogin();
            Assert.NotNull(login.PendingId);
            var code = LatestCode();

            var results = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => VerifyInOwnRequestAsync(login.PendingId.Value, code)));

            Assert.Single(results, r => r == VerificationResult.Success);
        }
    }
    [Fact]
    public async Task No_email_is_sent_when_limit_is_reached()
    {
        var result = await InsertUserAndStartLogin();
        Assert.NotNull(result.PendingId);
        for (int i = 0; i < _sut.MaxResends - 1; i++)
        {
            await _sut.ResendLoginAsync(result.PendingId.Value);
        }
        var final = await _sut.ResendLoginAsync(result.PendingId.Value);
        Assert.Equal(_sut.MaxResends, _testemail.Sent.Count);
        Assert.Equal(ResendResult.TooManyResends, final);
    }
    [Fact]
    public async Task Login_at_send_limit_keeps_the_last_code_working()
    {
        var result = await InsertUserAndStartLogin();
        Assert.NotNull(result.UserId);
        Assert.NotNull(result.PendingId);
        for (int i = 0; i < _sut.MaxResends - 1; i++)
        {
            await _sut.ResendLoginAsync(result.PendingId.Value);
        }
        var lastCode = LatestCode();

        var second = await _sut.StartLoginAsync(result.UserId.Value, true);

        Assert.Equal(new StartLoginOutcome(StartLoginResult.UseLastCode, result.PendingId), second);
        Assert.Equal(_sut.MaxResends, _testemail.Sent.Count);
        var verify = await _sut.TwoFactorVerifyAsync(result.PendingId.Value, lastCode);
        Assert.Equal(VerificationResult.Success, verify.Result);
    }
    [Fact]
    public async Task Login_at_send_limit_with_expired_code_is_refused()
    {
        var result = await InsertUserAndStartLogin();
        Assert.NotNull(result.UserId);
        Assert.NotNull(result.PendingId);
        for (int i = 0; i < _sut.MaxResends - 1; i++)
        {
            await _sut.ResendLoginAsync(result.PendingId.Value);
        }
        var pending = await _db.PendingLogins.SingleAsync(p => p.ID == result.PendingId);
        pending.ExpiresAt = DateTime.UtcNow.AddMinutes(-1);
        await _db.SaveChangesAsync();

        var second = await _sut.StartLoginAsync(result.UserId.Value, true);

        Assert.Equal(new StartLoginOutcome(StartLoginResult.TooManySends), second);
        Assert.Equal(_sut.MaxResends, _testemail.Sent.Count);
    }
// HELPERS
    private VerificationService CreateService(AppDbContext db)
    {
        var hasher = new HashingService();
        return new VerificationService(Options.Create(new AppOptions { BaseUrl = "https://test.local" }), db, hasher, _testemail,
            _codeHasher, new UserService(db, hasher, _testemail), new UniqueViolationDetection());
    }
    // Uses its own context, like each request does in the app
    private async Task<VerificationResult> VerifyInOwnRequestAsync(Guid pendingId, int code)
    {
        await using var db = _testdb.CreateContext();
        return (await CreateService(db).TwoFactorVerifyAsync(pendingId, code)).Result;
    }
    private async Task<InsertUserResult> InsertUserAndStartLogin(string email = TestEmail)
    {
        User user = new User
        {
            DisplayName = "TEST",
            Email = email,
            PasswordHash = "not-a-real-hash",
            Has2fa = true,
            Region = "GB",
            Language = "EN",
            CreatedAt = DateTime.UtcNow,
            Status = UserStatus.Active,
            LoginAttempts = 0,
        };
        await _db.Users.AddAsync(user);
        await _db.SaveChangesAsync();
        var start = await _sut.StartLoginAsync(user.UserID, true);
        return new InsertUserResult(user.UserID, start.PendingLoginId);
    }
    private async Task<Guid> StartRegistrationAsync()
    {
        var result = await _sut.StartAsync("test", TestEmail, "asd123$%234a", "GB", "EN", true);
        Assert.NotNull(result);
        return result.Value;
    }
    
    private int LatestCode() =>
    int.Parse(Regex.Match(_testemail.Sent.Last().Body, @">\s*(\d{6})\s*<").Groups[1].Value);

    // xUnit calls these before and after every test
    public Task InitializeAsync() => _testdb.ResetAsync();
    public async Task DisposeAsync() => await _db.DisposeAsync();
}