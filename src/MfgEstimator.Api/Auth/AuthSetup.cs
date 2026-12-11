using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.Identity.Web;
using MfgEstimator.Api.Data;
using MfgEstimator.Core.Domain;

namespace MfgEstimator.Api.Auth;

public static class Policies
{
    public const string Admin = "Admin";
    /// <summary>Anyone on staff: every role except Customer.</summary>
    public const string Staff = "Staff";
    public const string CanEstimate = "CanEstimate";
}

public static class AuthSetup
{
    public static void AddAppAuth(this WebApplicationBuilder builder)
    {
        bool entraConfigured = !string.IsNullOrWhiteSpace(builder.Configuration["AzureAd:ClientId"]);
        if (entraConfigured)
        {
            builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
                .AddMicrosoftIdentityWebApi(builder.Configuration.GetSection("AzureAd"));
        }
        else if (builder.Environment.IsDevelopment())
        {
            // No Entra app registration yet: every request is the configured dev user.
            builder.Services.AddAuthentication(DevAuthHandler.SchemeName)
                .AddScheme<AuthenticationSchemeOptions, DevAuthHandler>(DevAuthHandler.SchemeName, null);
        }
        else
        {
            throw new InvalidOperationException(
                "AzureAd:ClientId is not configured. Sign-in must be set up outside Development.");
        }

        builder.Services.AddTransient<IClaimsTransformation, GroupRoleTransformation>();
        builder.Services.AddAuthorizationBuilder()
            .AddPolicy(Policies.Admin, p => p.RequireRole(Roles.Admin))
            .AddPolicy(Policies.CanEstimate, p => p.RequireRole(Roles.Admin, Roles.Estimator, Roles.Engineer))
            .AddPolicy(Policies.Staff, p => p.RequireRole(
                Roles.Admin, Roles.Estimator, Roles.Engineer, Roles.ShopFloor, Roles.Viewer));
    }
}

/// <summary>Maps Active Directory (Entra) group ids in the token's "groups" claim to app roles.</summary>
public class GroupRoleTransformation(IConfiguration config) : IClaimsTransformation
{
    public Task<ClaimsPrincipal> TransformAsync(ClaimsPrincipal principal)
    {
        if (principal.Identity is not ClaimsIdentity { IsAuthenticated: true } identity) return Task.FromResult(principal);
        var groups = principal.FindAll("groups").Select(c => c.Value).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (groups.Count == 0) return Task.FromResult(principal);

        foreach (var role in Roles.All)
        {
            var groupId = config[$"Auth:RoleGroups:{role}"];
            if (!string.IsNullOrWhiteSpace(groupId) && groups.Contains(groupId) && !principal.IsInRole(role))
                identity.AddClaim(new Claim(identity.RoleClaimType, role));
        }
        return Task.FromResult(principal);
    }
}

public class DevAuthHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder, IConfiguration config)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "Dev";

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var name = config["Auth:DevUser:Name"] ?? "Dev User";
        var roles = config.GetSection("Auth:DevUser:Roles").Get<string[]>() ?? [Roles.Admin];
        var claims = new List<Claim> { new(ClaimTypes.Name, name) };
        claims.AddRange(roles.Select(r => new Claim(ClaimTypes.Role, r)));
        var identity = new ClaimsIdentity(claims, SchemeName);
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName)));
    }
}

/// <summary>
/// Blocks customer accounts whenever the Admin "customer access" switch is off.
/// Staff roles are never affected.
/// </summary>
public class CustomerAccessMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext ctx, AppDbContext db)
    {
        var user = ctx.User;
        bool customerOnly = user.Identity?.IsAuthenticated == true
                            && user.IsInRole(Roles.Customer)
                            && !Roles.All.Where(r => r != Roles.Customer).Any(user.IsInRole);
        if (customerOnly)
        {
            var value = await db.AppSettings.AsNoTracking()
                .Where(s => s.Key == AppSetting.CustomerAccessEnabled).Select(s => s.Value).FirstOrDefaultAsync();
            if (!string.Equals(value, "true", StringComparison.OrdinalIgnoreCase))
            {
                ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
                await ctx.Response.WriteAsJsonAsync(new { error = "Customer access is turned off." });
                return;
            }
        }
        await next(ctx);
    }
}
