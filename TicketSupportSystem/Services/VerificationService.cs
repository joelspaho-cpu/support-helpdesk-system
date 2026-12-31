using TicketSupportSystem.Models;
using System.Security.Cryptography;
using TicketSupportSystem.Data;
using Microsoft.Extensions.Options;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.WebUtilities;

namespace TicketSupportSystem.Services;

public class VerificationService : IVerificationService
{
    private readonly AppDbContext _db;
    private readonly IHashingService _hash;
    private readonly IEmailService _email;
    private readonly ICodeHashingService _codehash;
    private readonly IUserService _user;
    private readonly IUniqueViolationDetection _uniqueViolation;
    private readonly string _baseurl;
    public int MaxAttempts { get; set; } = 7;
    public int MaxResends { get; set; } = 7;
    public int CodeLifetimeMinutes { get; set; } = 10;
    public int ResendWindowMinutes { get; set; } = 60;
    public int ResetLinkLifetimeMinutes { get; set; } = 30;

    public VerificationService(IOptions<AppOptions> appOptions, AppDbContext db, IHashingService hash, IEmailService email, ICodeHashingService codehash, IUserService user, IUniqueViolationDetection uniqueViolation)
    {
        _baseurl = appOptions.Value.BaseUrl;
        _db = db;
        _hash = hash;
        _email = email;
        _codehash = codehash;
        _user = user;
        _uniqueViolation = uniqueViolation;
    }
// REGISTRATION
    public async Task<Guid?> StartAsync(string displayName, string email, string password, string region, string language, bool has2fa)
    {
        var normalisedEmail = email.Trim().ToLowerInvariant(); // normalise email

        bool existsInUsers = await _db.Users.AnyAsync(u => u.Email == normalisedEmail); // check if currently exists return if it does
        if (existsInUsers) return null; 

        if (!await TryRecordSendAsync(normalisedEmail, SendPurpose.Verification)) return null; // go through check to ensure user isnt ratelimited, if they arent add the email to emailsend if email doesnt exist add to emailsend, increment count and return true, set counter to 1 return true if it exists, false if they are either ratelimited by count or date

        await _db.PendingRegistrations.Where(p => p.Email == normalisedEmail).ExecuteDeleteAsync(); // if we pass the above and the email exists, we delete the previous pendingregistration since we are attempting new registration

        PendingRegistration prospect = new PendingRegistration{
            Id = Guid.NewGuid(),
            DisplayName = displayName,
            Email = normalisedEmail,
            PasswordHash = _hash.Hash(password),
            Has2fa = has2fa,
            Region = region,
            Language = language,
            CodeHash = string.Empty, // required by the model; IssueCode sets the real hash below
            CreatedAt = DateTime.UtcNow
        };
        var code = IssueCode(prospect);

        _db.PendingRegistrations.Add(prospect);
        await _db.SaveChangesAsync();
        await _email.SendAsync(
            prospect.Email,
            $"Your Verification Code - {code}",  
            BuildCodeEmail(code));
        
        return prospect.Id;
    }
    public async Task<VerificationResult> RegisterVerifyAsync(Guid id, int enteredCode)
    {   
        var prospect = await _db.PendingRegistrations.FirstOrDefaultAsync(u => u.Id == id); 
        if (prospect == null) return VerificationResult.NotFound; // this check is to prevent bad state, if we somehow make it to verifyasync but email doesnt exist we return instead of continuing
        
        var result = await CheckCodeAsync(prospect, enteredCode);
        
        if (result != VerificationResult.Success) return result;

        var user = await _user.CreateVerifiedUserAsync(prospect);
        if (user == null) return VerificationResult.NotFound;
        await _db.PendingRegistrations.Where(u => u.Id == id).ExecuteDeleteAsync(); // create and save user, delete prospect and return success
        return VerificationResult.Success;
    }
    public async Task<ResendStatus> GetResendStatusAsync(Guid id)
    {
        var prospect = await _db.PendingRegistrations.FirstOrDefaultAsync(p => p.Id == id);
        if (prospect == null) return ResendStatus.NotFound;

        return await IsSendAllowedAsync(prospect.Email, SendPurpose.Verification) ? ResendStatus.Allowed : ResendStatus.Limited;
    }   
    public async Task<ResendResult> ResendAsync(Guid id)
    {
        var prospect = await _db.PendingRegistrations.FirstOrDefaultAsync(u => u.Id == id);
        if (prospect == null) return ResendResult.NotFound; // prevent bad state

        if (!await TryRecordSendAsync(prospect.Email, SendPurpose.Verification)) return ResendResult.TooManyResends; // ratelimit on email sends if count is higher than what we allow

        var code = IssueCode(prospect);
        await _db.SaveChangesAsync();
        
        await _email.SendAsync(
            prospect.Email,
            "Your Verification Code",  
            BuildCodeEmail(code));

        return ResendResult.Success;
    }
// LOGIN
    public async Task<StartLoginOutcome> StartLoginAsync(int userId, bool isPersistent)
    {
        var user = await _db.Users.FirstOrDefaultAsync(u => u.UserID == userId);
        if (user == null) return new StartLoginOutcome(StartLoginResult.NotFound);

        var normalisedEmail = user.Email.Trim().ToLowerInvariant();
        if (!await TryRecordSendAsync(normalisedEmail, SendPurpose.Verification))
        {
            // No new email allowed. The last code still works if its challenge has not expired and has attempts left
            // (the same conditions TryRecordCodeAttemptAsync enforces), so send the user back to it.
            var now = DateTime.UtcNow;
            var lastChallengeId = await _db.PendingLogins
                .Where(p => p.UserID == userId && p.AttemptCount < MaxAttempts && p.ExpiresAt > now)
                .Select(p => (Guid?)p.ID)
                .FirstOrDefaultAsync();
            return lastChallengeId == null
                ? new StartLoginOutcome(StartLoginResult.TooManySends)
                : new StartLoginOutcome(StartLoginResult.UseLastCode, lastChallengeId);
        }

        // Only delete the old challenge once we know a new one can be sent.
        await _db.PendingLogins.Where(p => p.UserID == userId).ExecuteDeleteAsync();

        PendingLogin prospectUser = new PendingLogin{
            ID = Guid.NewGuid(),
            UserID = user.UserID,
            CodeHash = string.Empty, // required by the model; IssueCode sets the real hash below
            CreatedAt = DateTime.UtcNow,
            IsPersistent = isPersistent
        };
        var code = IssueCode(prospectUser);
        _db.PendingLogins.Add(prospectUser);
        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateException ex) when (_uniqueViolation.IsUniqueViolation(ex))
        {
            // A simultaneous login for this user (e.g. a double-click) inserted its challenge first and is
            // emailing that code. Join it instead of failing, so both requests land on the same 2FA page.
            _db.Entry(prospectUser).State = EntityState.Detached;
            var winnerId = await _db.PendingLogins
                .Where(p => p.UserID == userId)
                .Select(p => (Guid?)p.ID)
                .FirstOrDefaultAsync();
            // Null only if a third request deleted the winner in between: ask the user to log in again.
            return winnerId == null
                ? new StartLoginOutcome(StartLoginResult.NotFound)
                : new StartLoginOutcome(StartLoginResult.CodeSent, winnerId);
        }
        await _email.SendAsync(
            user.Email,
            $"Your Verification Code - {code}",
            BuildCodeEmail(code));

        return new StartLoginOutcome(StartLoginResult.CodeSent, prospectUser.ID);
    }   
    public async Task<ResendStatus> GetResendStatusLoginAsync(Guid id)
    {
        var prospect = await _db.PendingLogins.Include(u => u.User).FirstOrDefaultAsync(p => p.ID == id);
        if (prospect == null || prospect.User == null) return ResendStatus.NotFound;

        return await IsSendAllowedAsync(prospect.User.Email, SendPurpose.Verification) ? ResendStatus.Allowed : ResendStatus.Limited;
    }
    public async Task<ResendResult> ResendLoginAsync(Guid id)
    {
        var prospectLogin = await _db.PendingLogins.Include(p => p.User)
                                              .FirstOrDefaultAsync(p => p.ID == id);
        if (prospectLogin == null || prospectLogin.User == null) return ResendResult.NotFound; // prevent bad state

        if (!await TryRecordSendAsync(prospectLogin.User.Email, SendPurpose.Verification)) return ResendResult.TooManyResends; // ratelimit on email sends if count is higher than what we allow

        var code = IssueCode(prospectLogin);
        await _db.SaveChangesAsync();
        
        await _email.SendAsync(
            prospectLogin.User.Email,
            $"Your Verification Code - {code}",  
            BuildCodeEmail(code));

        return ResendResult.Success;
    }
    public async Task<TwoFactorOutcome> TwoFactorVerifyAsync(Guid id, int enteredCode) //login
    {
        var prospectUser = await _db.PendingLogins
                                                    .Include(p => p.User)
                                                    .FirstOrDefaultAsync(p => p.ID == id);
                                                    

        if (prospectUser == null || prospectUser.User == null) return new TwoFactorOutcome(VerificationResult.NotFound);
        
        var result = await CheckCodeAsync(prospectUser, enteredCode);
        if (result != VerificationResult.Success) return new TwoFactorOutcome(result);

        var rowsDeleted = await _db.PendingLogins.Where(u => u.ID == id).ExecuteDeleteAsync();
        if (rowsDeleted == 0) return new TwoFactorOutcome(VerificationResult.NotFound); // another request used the code first

        return new TwoFactorOutcome(VerificationResult.Success, prospectUser.UserID, prospectUser.IsPersistent);
    }
    public async Task<bool> SendForgotPasswordLinkAsync(string email)
    {
        string formattedEmail = email.Trim().ToLowerInvariant();
        
        var result = await TryRecordSendAsync(formattedEmail, SendPurpose.Reset);
        if (result == false) return false;

        var user = await _db.Users.FirstOrDefaultAsync(u => u.Email == formattedEmail);
        if (user == null) return true;
        
        await _db.PendingResets.Where(p => p.UserID == user.UserID).ExecuteDeleteAsync();

        var token = GenerateToken();
        var reset = new PendingReset{
            UserID = user.UserID,
            User = user,
            TokenHash = _codehash.Hash(token),
            ExpiresAt = DateTime.UtcNow.AddMinutes(ResetLinkLifetimeMinutes),
            CreatedAt = DateTime.UtcNow
        };
        _db.PendingResets.Add(reset);
        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateException ex) when (_uniqueViolation.IsUniqueViolation(ex))
        {
            // A simultaneous request for this user (e.g. a double-click) saved its link first and is emailing it.
            // That link is the one that works, so answer the same without sending ours.
            _db.Entry(reset).State = EntityState.Detached;
            return true;
        }
        await _email.SendAsync(
            user.Email,
            $"Your Password Reset link",  
            BuildResetPasswordEmail(token));
        return true;
    }
    public async Task<bool> ValidateForgotPasswordLinkAsync(string? code)
    {
        if (string.IsNullOrEmpty(code)) return false; // the page was opened without ?token=

        var incomingTokenHash = _codehash.Hash(code);
        var record = await CheckValidResetAsync(incomingTokenHash);
        if (record == null) return false;

        return true;
    }
    public async Task<bool> CompleteResetAsync(string? token, string newPassword)
    {
        if (string.IsNullOrEmpty(token)) return false;

        var hashedToken = _codehash.Hash(token);
        var record = await CheckValidResetAsync(hashedToken);
        if (record == null) return false;

        // Use the link up before changing the password, so that of two simultaneous requests only one gets to change it.
        // The transaction puts the link back if saving the password fails.
        await using var transaction = await _db.Database.BeginTransactionAsync();

        var rowsDeleted = await _db.PendingResets.Where(t => t.TokenHash == hashedToken).ExecuteDeleteAsync();
        if (rowsDeleted == 0) return false; // another request used the link first

        var result = await _user.ResetPasswordAsync(record.UserID, newPassword);
        if (!result) return false;

        await transaction.CommitAsync();

        await _email.SendAsync(
            record.User!.Email,
            $"Your Password Reset link",  
            BuildPasswordChangedEmail());

        return true;
    }


// Universal
    private string GenerateToken()
    {
        var bytes = RandomNumberGenerator.GetBytes(32);
        var token = WebEncoders.Base64UrlEncode(bytes);

        return token;
    }
    private async Task<PendingReset?> CheckValidResetAsync(string tokenHash)
    {
        var result = await _db.PendingResets.Include(p => p.User)
                                            .FirstOrDefaultAsync(t => t.TokenHash == tokenHash);
        if (result == null) return null;

        if (result.ExpiresAt <= DateTime.UtcNow) return null;

        return result;
    }

    private string IssueCode(ICodeChallenge pending)
    {
        string code = RandomNumberGenerator.GetInt32(100000, 1000000).ToString();
        var codehash = _codehash.Hash(code);
        pending.CodeHash = codehash;
        pending.ExpiresAt = DateTime.UtcNow.AddMinutes(CodeLifetimeMinutes);
        pending.AttemptCount = 0;
        return code;
    }
    private async Task<bool> IsSendAllowedAsync(string email, SendPurpose purpose)
    {
        var record = await _db.EmailSends.FirstOrDefaultAsync(e => e.Email == email && e.Purpose == purpose);
        if (record == null) return true;

        return record.Expiry <= DateTime.UtcNow || record.ResendCount < MaxResends;
    }
    private async Task<VerificationResult> CheckCodeAsync(ICodeChallenge pending, int enteredCode)
    {
        if (pending.AttemptCount >= MaxAttempts) return VerificationResult.TooManyAttempts;
        if (pending.ExpiresAt <= DateTime.UtcNow) return VerificationResult.Expired; // expired if code has expired, ratelimit if user has tried entering code too many times

        // The checks above read a loaded copy and only give an early, specific answer.
        // The real limit is this database update: the attempt is counted before the code is compared,
        // so parallel guesses cannot all read the same count.
        if (!await TryRecordCodeAttemptAsync(pending))
            return pending.ExpiresAt <= DateTime.UtcNow ? VerificationResult.Expired : VerificationResult.TooManyAttempts;

        bool verify = _codehash.Verify(enteredCode.ToString(), pending.CodeHash);
        if (!verify) return VerificationResult.InvalidCode; // already counted above

        return VerificationResult.Success;
    }

    // One conditional update: adds 1 only while the challenge has attempts left and has not expired.
    // Returns false when no row changed. ICodeChallenge covers two tables, so pick the right one.
    private async Task<bool> TryRecordCodeAttemptAsync(ICodeChallenge pending)
    {
        var now = DateTime.UtcNow;
        var rowsUpdated = pending switch
        {
            PendingRegistration registration => await _db.PendingRegistrations
                .Where(p => p.Id == registration.Id && p.AttemptCount < MaxAttempts && p.ExpiresAt > now)
                .ExecuteUpdateAsync(setters => setters.SetProperty(p => p.AttemptCount, p => p.AttemptCount + 1)),
            PendingLogin login => await _db.PendingLogins
                .Where(p => p.ID == login.ID && p.AttemptCount < MaxAttempts && p.ExpiresAt > now)
                .ExecuteUpdateAsync(setters => setters.SetProperty(p => p.AttemptCount, p => p.AttemptCount + 1)),
            _ => throw new ArgumentException($"Unknown code challenge type: {pending.GetType().Name}", nameof(pending))
        };
        return rowsUpdated == 1;
    }
    private async Task<bool> TryRecordSendAsync(string email, SendPurpose purpose)
    {
        var now = DateTime.UtcNow; 
        var record = _db.EmailSends.Where(e => e.Email == email && e.Purpose == purpose && (e.ResendCount < MaxResends || e.Expiry <= now));
        var rowsUpdated = await record.ExecuteUpdateAsync(setters => setters
            .SetProperty(e => e.ResendCount, e => e.Expiry <= now ? 1 : e.ResendCount + 1)
            .SetProperty(e => e.Expiry, e => e.Expiry <= now ? now.AddMinutes(ResendWindowMinutes) : e.Expiry));
        if (rowsUpdated == 1) return true;

        var newSend = new EmailSend
        {
            Email = email,
            ResendCount = 1,
            Expiry = now.AddMinutes(ResendWindowMinutes),
            Purpose = purpose
        };
        try
        {
            _db.EmailSends.Add(newSend);
            await _db.SaveChangesAsync();
            return true;
        }
        catch (DbUpdateException ex) when (_uniqueViolation.IsUniqueViolation(ex))
        {
            // Duplicate: the row exists and is at the limit, or a simultaneous first send created it a moment ago.
            _db.Entry(newSend).State = EntityState.Detached;
            return false;
        }
    }
    private string BuildCodeEmail(string code)
    {
           return $@"
        <div style='font-family: Arial, sans-serif; max-width: 450px; margin: 0 auto; padding: 20px; border: 1px solid #e0e0e0; border-radius: 8px;'>
            <h2 style='color: #333333; text-align: center;'>Your Verification Code</h2>
            <p style='color: #666666; font-size: 15px; text-align: center;'>Use this code to verify your identity. Valid for {CodeLifetimeMinutes} minutes.</p>
            <div style='background-color: #f5f5f5; border: 1px dashed #cccccc; padding: 15px; margin: 25px 0; text-align: center; font-size: 28px; font-weight: bold; letter-spacing: 5px; color: #4f46e5; border-radius: 4px;'>
                {code}
            </div>
            <p style='color: #999999; font-size: 12px; text-align: center;'>If you didn't request this, you can safely ignore this email.</p>
        </div>"; // 2fa email template
    }
    private string BuildResetPasswordEmail(string token)
    {
        return $@"
        <div style='font-family: Arial, sans-serif; max-width: 450px; margin: 0 auto; padding: 20px; border: 1px solid #e0e0e0; border-radius: 8px;'>
            <h2 style='color: #333333; text-align: center;'>Your Password Reset Link</h2>
            <p style='color: #666666; font-size: 15px; text-align: center;'>Use the link below to reset your password. Valid for {ResetLinkLifetimeMinutes} minutes.</p>
            <p style='text-align: center; margin: 20px 0;'><a href=""{_baseurl}/UserView/ResetPassword?token={token}"">Click here to reset your password</a></p>
            <p style='color: #999999; font-size: 12px; text-align: center;'>If you didn't request this, you can safely ignore this email.</p>
        </div>"; // forgot password email template
    }
    private string BuildPasswordChangedEmail()
{
    return $@"
    <div style='font-family: Arial, sans-serif; max-width: 450px; margin: 0 auto; padding: 20px; border: 1px solid #e0e0e0; border-radius: 8px;'>
        <h2 style='color: #333333; text-align: center;'>Your password was changed</h2>
        <p style='color: #666666; font-size: 15px; text-align: center;'>
            The password for your account was changed on {DateTime.UtcNow:dd MMM yyyy 'at' HH:mm} (UTC).
        </p>
        <p style='color: #666666; font-size: 15px; text-align: center;'>
            If this was you, there's nothing else you need to do.
        </p>
        <p style='color: #666666; font-size: 15px; text-align: center;'>
            If you didn't make this change, someone may have access to your email.
            <a href=""{_baseurl}/UserView/ForgotPassword"">Reset your password now</a> and secure your email account.
        </p>
    </div>"; // password changed notification template
}

}
