using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using TicketSupportSystem.Data;
using TicketSupportSystem.Models;
using TicketSupportSystem.Services;


var builder = WebApplication.CreateBuilder(args);
builder.Services.AddDbContext<AppDbContext>(options => 
    options.UseNpgsql(builder.Configuration.GetConnectionString("DefaultConnection")));
builder.Services.AddScoped<IHashingService, HashingService>();
builder.Services.AddIdentityCore<Staff>(options => 
    {
    options.Password.RequiredLength = 8;
    options.Password.RequireDigit = true;
    options.Password.RequireNonAlphanumeric = true;
    options.Password.RequireUppercase = true;
    options.Password.RequireLowercase = true;
    options.Password.RequiredUniqueChars = 1;
    options.User.RequireUniqueEmail = true;
    options.Lockout.MaxFailedAccessAttempts = 5;
    })
                .AddRoles<IdentityRole<int>>()
                .AddEntityFrameworkStores<AppDbContext>()
                .AddSignInManager()
                .AddDefaultTokenProviders();
                
builder.Services.AddAuthentication(AuthSchemes.User)
    .AddCookie(AuthSchemes.User, options =>
    {
        options.LoginPath = "/UserView/Login";
    })
    .AddIdentityCookies(cookies =>
    {
        cookies.ApplicationCookie!.Configure(options =>
        {
            options.LoginPath = "/StaffView/Login";
            options.AccessDeniedPath = "/AccessDenied";
        });
    });
builder.Services.AddAuthorization(options =>
{
    options.AddPolicy(AuthPolicies.StaffOnly, policy => policy
        .AddAuthenticationSchemes(IdentityConstants.ApplicationScheme)
        .RequireAuthenticatedUser());
    options.AddPolicy(AuthPolicies.AdvisorOnly, policy => policy
        .AddAuthenticationSchemes(IdentityConstants.ApplicationScheme)
        .RequireRole(StaffRoles.Advisor));
    // Named after the capability, not the roles: later passes can switch this to a permission claim without touching pages.
    options.AddPolicy(AuthPolicies.CanViewTickets, policy => policy
        .AddAuthenticationSchemes(IdentityConstants.ApplicationScheme)
        .RequireRole(StaffRoles.Advisor, StaffRoles.Manager));
    options.AddPolicy(AuthPolicies.UserOnly, policy => policy
        .AddAuthenticationSchemes(AuthSchemes.User)
        .RequireAuthenticatedUser());
    // Any page without its own rule requires a signed-in user, so a forgotten folder fails closed.
    options.FallbackPolicy = new AuthorizationPolicyBuilder()
        .RequireAuthenticatedUser()
        .Build();
});
builder.Services.AddScoped<ITicketService, TicketService>();
builder.Services.AddScoped<IMessageService, MessageService>();
builder.Services.AddScoped<IUserService, UserService>();
builder.Services.AddScoped<IStaffService, StaffService>();
builder.Services.AddScoped<IStaffTicketService, StaffTicketService>();
builder.Services.Configure<EmailOptions>(builder.Configuration.GetSection("Email"));
builder.Services.Configure<SecurityStampValidatorOptions>(o => o.ValidationInterval = TimeSpan.Zero);
builder.Services.AddScoped<IEmailService, EmailService>();
builder.Services.Configure<CodeHashingServiceOptions>(builder.Configuration.GetSection("Verification"));
builder.Services.AddScoped<ICodeHashingService, CodeHashingService>();
builder.Services.AddSingleton<IUniqueViolationDetection, UniqueViolationDetection>();
builder.Services.AddScoped<IVerificationService, VerificationService>();
builder.Services.AddScoped<ICategoryService, CategoryService>();
builder.Services.AddScoped<StaffSeeder>();
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("auth", context =>
    HttpMethods.IsGet(context.Request.Method)
        ? RateLimitPartition.GetNoLimiter("get")
        : RateLimitPartition.GetFixedWindowLimiter(
            context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(1) }));
});
builder.Services.Configure<AppOptions>(builder.Configuration.GetSection("App"));
builder.Services.Configure<SeedOptions>(builder.Configuration.GetSection("Seed"));


// Persist Data Protection keys (used to sign auth cookies) when a path is configured,
// so users stay signed in across container rebuilds.

var keysPath = builder.Configuration["DataProtection:KeysPath"];
if (!string.IsNullOrEmpty(keysPath))
{
    builder.Services.AddDataProtection()
        .PersistKeysToFileSystem(new DirectoryInfo(keysPath))
        .SetApplicationName("TicketSupportSystem");
}


// Add services to the container.
builder.Services.AddRazorPages(options =>
{
    options.Conventions.AuthorizeFolder("/StaffView", AuthPolicies.StaffOnly);
    options.Conventions.AuthorizeFolder("/StaffView/Dashboard", AuthPolicies.AdvisorOnly);
    options.Conventions.AuthorizeFolder("/StaffView/TicketViewer", AuthPolicies.CanViewTickets);
    options.Conventions.AllowAnonymousToPage("/StaffView/Login");
    options.Conventions.AllowAnonymousToPage("/StaffView/TwoFactorVerify");

    options.Conventions.AuthorizeFolder("/UserView", AuthPolicies.UserOnly);
    options.Conventions.AllowAnonymousToPage("/UserView/Login");
    options.Conventions.AllowAnonymousToPage("/UserView/Register");
    options.Conventions.AllowAnonymousToPage("/UserView/ForgotPassword");
    options.Conventions.AllowAnonymousToPage("/UserView/ResetPassword");
    options.Conventions.AllowAnonymousToPage("/UserView/VerifyEmail");
    options.Conventions.AllowAnonymousToPage("/UserView/TwoFactorVerify");

    options.Conventions.AllowAnonymousToPage("/Index");
    options.Conventions.AllowAnonymousToPage("/Privacy");
    options.Conventions.AllowAnonymousToPage("/Error");
    options.Conventions.AllowAnonymousToPage("/AccessDenied");
});


var app = builder.Build();
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    db.Database.Migrate();
    var staffSeeder = scope.ServiceProvider.GetRequiredService<StaffSeeder>();
    await staffSeeder.SeedAsync();
}

// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error");
    // The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts.
    app.UseHsts();
}

app.UseHttpsRedirection();
app.UseRouting();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

app.MapStaticAssets().AllowAnonymous();
app.MapRazorPages()
   .WithStaticAssets();

app.Run();
