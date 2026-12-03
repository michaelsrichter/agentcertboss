using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;

namespace AgentCertBoss.Api;

public sealed class SharedPasswordAccess
{
    public const string Scheme = "SharedPassword";
    private readonly byte[] _passwordHash;
    private readonly string _version;
    private readonly string _applicationName;
    private readonly string _description;

    public SharedPasswordAccess(
        string password,
        string applicationName = "AgentCertBoss",
        string description = "Certificate lifecycle demo")
    {
        if (password.Length < 24 || password.StartsWith("@Microsoft.KeyVault(", StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Shared access requires a resolved CERT_SHARED_PASSWORD of at least 24 characters.");
        }
        if (!System.Text.RegularExpressions.Regex.IsMatch(applicationName, "^[a-zA-Z0-9.-]{1,64}$"))
        {
            throw new ArgumentException("Use a short application name with letters, digits, dots, or hyphens.", nameof(applicationName));
        }

        _passwordHash = SHA256.HashData(Encoding.UTF8.GetBytes(password));
        _version = Convert.ToHexString(_passwordHash);
        _applicationName = applicationName;
        _description = description;
    }

    public bool Verify(string password) =>
        CryptographicOperations.FixedTimeEquals(_passwordHash, SHA256.HashData(Encoding.UTF8.GetBytes(password)));

    public void Configure(WebApplicationBuilder builder, string dataDirectory)
    {
        builder.Services.AddDataProtection()
            .SetApplicationName(_applicationName)
            .PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(dataDirectory, "session-keys")));
        builder.Services.AddAntiforgery(options =>
        {
            options.Cookie.Name = $"__Host-{_applicationName}.Antiforgery";
            options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
            options.Cookie.SameSite = SameSiteMode.Strict;
        });
        builder.Services.AddAuthentication().AddCookie(Scheme, options =>
        {
            options.Cookie.Name = $"__Host-{_applicationName}.Session";
            options.Cookie.HttpOnly = true;
            options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
            options.Cookie.SameSite = SameSiteMode.Strict;
            options.ExpireTimeSpan = TimeSpan.FromHours(8);
            options.SlidingExpiration = false;
            options.Events.OnValidatePrincipal = context =>
            {
                if (context.Principal?.FindFirstValue("password-version") != _version)
                {
                    context.RejectPrincipal();
                }

                return Task.CompletedTask;
            };
        });
    }

    public void Use(WebApplication app, Func<HttpContext, bool>? allowMachineRequest = null)
    {
        app.Use(async (context, next) =>
        {
            var path = context.Request.Path;
            // The caller must fully check a machine token before granting this exception.
            if (allowMachineRequest?.Invoke(context) == true ||
                path == "/login" || path == "/styles.css" || path == "/icon.svg")
            {
                await next();
                return;
            }

            var session = await context.AuthenticateAsync(Scheme);
            if (session.Succeeded)
            {
                context.User = session.Principal!;
                await next();
                return;
            }

            if (context.Request.Method is "GET" or "HEAD" &&
                !path.StartsWithSegments("/v1") && !path.StartsWithSegments("/health"))
            {
                context.Response.Redirect("/login");
            }
            else
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                await context.Response.WriteAsJsonAsync(new ApiError("password_required",
                    "Sign in with the shared demo password.", context.TraceIdentifier));
            }
        });

        app.MapGet("/login", (HttpContext context, IAntiforgery antiforgery) =>
            Form(context, antiforgery, false));
        app.MapPost("/login", async (HttpContext context, IAntiforgery antiforgery, ILogger<SharedPasswordAccess> logger) =>
        {
            if (!await antiforgery.IsRequestValidAsync(context))
            {
                logger.LogWarning("Rejected sign-in with an invalid antiforgery token.");
                return Results.BadRequest(new ApiError("invalid_form", "Reload the sign-in page and try again.", context.TraceIdentifier));
            }

            var form = await context.Request.ReadFormAsync(context.RequestAborted);
            var password = form["password"].ToString();
            if (password.Length > 1024 || !Verify(password))
            {
                logger.LogWarning("Rejected sign-in with an incorrect shared password.");
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                return Form(context, antiforgery, false, "That password is not correct. Try again.");
            }

            var principal = new ClaimsPrincipal(new ClaimsIdentity(
                [new Claim(ClaimTypes.Name, "Demo visitor"), new Claim("password-version", _version)], Scheme));
            await context.SignInAsync(Scheme, principal);
            return Results.Redirect("/");
        }).RequireRateLimiting("login");
        app.MapGet("/logout", (HttpContext context, IAntiforgery antiforgery) =>
            Form(context, antiforgery, true));
        app.MapPost("/logout", async (HttpContext context, IAntiforgery antiforgery) =>
        {
            if (!await antiforgery.IsRequestValidAsync(context))
            {
                return Results.BadRequest(new ApiError("invalid_form", "Reload the sign-out page and try again.", context.TraceIdentifier));
            }

            await context.SignOutAsync(Scheme);
            return Results.Redirect("/login");
        });
    }

    private IResult Form(HttpContext context, IAntiforgery antiforgery, bool logout, string? error = null)
    {
        var tokens = antiforgery.GetAndStoreTokens(context);
        var heading = logout ? "Sign out" : "Open the demo";
        var field = logout ? "" : """
            <label for="password">Shared demo password</label>
            <input id="password" name="password" type="password" autocomplete="current-password" maxlength="1024" required autofocus>
            """;
        var message = error is null ? "" : $"<p role=\"alert\">{HtmlEncoder.Default.Encode(error)}</p>";
        var applicationName = HtmlEncoder.Default.Encode(_applicationName);
        var description = HtmlEncoder.Default.Encode(_description);
        return Results.Content($"""
            <!doctype html>
            <html lang="en"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
            <title>{heading} | {applicationName}</title><link rel="stylesheet" href="/styles.css"><link rel="icon" href="/icon.svg"></head>
            <body><header><a class="brand" href="/">{applicationName}</a></header>
            <main class="login"><section class="card"><p class="eyebrow">{description}</p><h1>{heading}</h1>
            <p>This is a shared demo. Anyone with the password can use its browser features. Do not enter real identities or confidential data.</p>
            {message}<form method="post" action="/{(logout ? "logout" : "login")}">
            <input type="hidden" name="{WebUtility.HtmlEncode(tokens.FormFieldName)}" value="{WebUtility.HtmlEncode(tokens.RequestToken)}">
            {field}<p><button type="submit">{(logout ? "Sign out" : "Enter demo")}</button></p></form>
            <p>No Microsoft or Azure account is needed. Sessions expire after eight hours.</p></section></main></body></html>
            """, "text/html", statusCode: context.Response.StatusCode);
    }
}
