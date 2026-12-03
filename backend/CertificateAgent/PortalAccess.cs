using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;

namespace CertificateAgent;

public sealed class PortalAccess
{
    private const string Scheme = "CertificateAgentVisitor";
    private readonly byte[] _hash;
    public PortalAccess(string password)
    {
        if (password.Length < 24 || password.StartsWith("@Microsoft.KeyVault(", StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Resolve the shared demo password before starting the agent portal.");
        }
        _hash = SHA256.HashData(Encoding.UTF8.GetBytes(password));
    }

    public void Configure(WebApplicationBuilder builder)
    {
        builder.Services.AddDataProtection().SetApplicationName("CertificateAgentPortal")
            .PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(
                Environment.GetEnvironmentVariable("CERTAGENT_DATA_DIR") ?? "/home/data/certagent", "session-keys")));
        builder.Services.AddAntiforgery(options =>
        {
            options.Cookie.Name = "__Host-CertificateAgent.Antiforgery";
            options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
            options.Cookie.SameSite = SameSiteMode.Strict;
        });
        builder.Services.AddAuthentication().AddCookie(Scheme, options =>
        {
            options.Cookie.Name = "__Host-CertificateAgent.Session";
            options.Cookie.HttpOnly = true;
            options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
            options.Cookie.SameSite = SameSiteMode.Strict;
            options.ExpireTimeSpan = TimeSpan.FromHours(8);
            options.SlidingExpiration = false;
            options.Events.OnValidatePrincipal = context =>
            {
                if (context.Principal?.FindFirstValue("password-version") != Convert.ToHexString(_hash)) { context.RejectPrincipal(); }
                return Task.CompletedTask;
            };
        });
    }

    public void Use(WebApplication app)
    {
        app.Use(async (context, next) =>
        {
            if (context.Request.Method is not ("GET" or "HEAD") &&
                (context.Request.Headers["Sec-Fetch-Site"] == "cross-site" ||
                 context.Request.Headers.Origin.Count > 0 &&
                 (!Uri.TryCreate(context.Request.Headers.Origin.ToString(), UriKind.Absolute, out var origin) ||
                  !string.Equals(origin.Authority, context.Request.Host.Value, StringComparison.OrdinalIgnoreCase))))
            {
                context.Response.StatusCode = 403;
                await context.Response.WriteAsJsonAsync(new ApiError("cross_origin_denied", "Use the agent portal's own controls.", context.TraceIdentifier));
                return;
            }
            if (context.Request.Path is var path && (path == "/login" || path == "/styles.css" || path == "/icon.svg") ||
                (await context.AuthenticateAsync(Scheme)).Succeeded)
            {
                await next();
                return;
            }
            if (!context.Request.Path.StartsWithSegments("/v1") && context.Request.Path != "/health") { context.Response.Redirect("/login"); }
            else
            {
                context.Response.StatusCode = 401;
                await context.Response.WriteAsJsonAsync(new ApiError("password_required", "Enter the shared demo password.", context.TraceIdentifier));
            }
        });
        app.MapGet("/login", (HttpContext context, IAntiforgery antiforgery) => Form(context, antiforgery, false));
        app.MapPost("/login", async (HttpContext context, IAntiforgery antiforgery) =>
        {
            if (!await antiforgery.IsRequestValidAsync(context)) { return Results.BadRequest(new { message = "Reload the sign-in form." }); }
            var form = await context.Request.ReadFormAsync();
            var supplied = form["password"].ToString();
            if (supplied.Length > 1024 || !CryptographicOperations.FixedTimeEquals(_hash, SHA256.HashData(Encoding.UTF8.GetBytes(supplied))))
            {
                app.Logger.LogWarning("Agent portal rejected an incorrect shared password.");
                context.Response.StatusCode = 401;
                return Form(context, antiforgery, false);
            }
            await context.SignInAsync(Scheme, new ClaimsPrincipal(new ClaimsIdentity(
                [new Claim("password-version", Convert.ToHexString(_hash))], Scheme)));
            return Results.Redirect("/");
        }).RequireRateLimiting("login");
        app.MapGet("/logout", (HttpContext context, IAntiforgery antiforgery) => Form(context, antiforgery, true));
        app.MapPost("/logout", async (HttpContext context, IAntiforgery antiforgery) =>
        {
            if (!await antiforgery.IsRequestValidAsync(context)) { return Results.BadRequest(); }
            await context.SignOutAsync(Scheme);
            return Results.Redirect("/login");
        });
    }

    private static IResult Form(HttpContext context, IAntiforgery antiforgery, bool logout)
    {
        var tokens = antiforgery.GetAndStoreTokens(context);
        var heading = logout ? "Sign out" : "Open the agent lab";
        var input = logout ? "" : """<label for="password">Shared demo password</label><input id="password" name="password" type="password" autocomplete="current-password" maxlength="1024" required>""";
        return Results.Content($"""
            <!doctype html><html lang="en"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
            <title>{heading} | Certificate Agent Lab</title><link rel="stylesheet" href="/styles.css"></head><body>
            <header><a class="brand" href="/">Certificate Agent Lab</a></header><main><section class="card">
            <h1>{heading}</h1><p>This separate app runs certificate checks from a hosted agent. No Microsoft account is needed to enter.</p>
            <p>Use made-up device data only. Password holders share this demo and can change its credentials.</p>
            <form method="post" action="/{(logout ? "logout" : "login")}"><input type="hidden" name="{HtmlEncoder.Default.Encode(tokens.FormFieldName)}" value="{HtmlEncoder.Default.Encode(tokens.RequestToken!)}">
            {input}<button type="submit">{(logout ? "Sign out" : "Enter demo")}</button></form></section></main></body></html>
            """, "text/html", statusCode: context.Response.StatusCode);
    }
}
