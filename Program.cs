using System.ComponentModel;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;

if (!OperatingSystem.IsWindows())
{
    throw new PlatformNotSupportedException("Remote Keys can only run on Windows.");
}

var builder = WebApplication.CreateBuilder(args);
var serverUrl = builder.Configuration["RemoteKeys:Url"] ?? "http://0.0.0.0:5080";
if (!Uri.TryCreate(serverUrl, UriKind.Absolute, out var serverUri) ||
    serverUri.Scheme != Uri.UriSchemeHttp ||
    serverUri.AbsolutePath != "/" ||
    !string.IsNullOrEmpty(serverUri.Query) ||
    !string.IsNullOrEmpty(serverUri.Fragment))
{
    throw new InvalidOperationException("RemoteKeys:Url must be an HTTP URL with no path, query, or fragment.");
}

var username = builder.Configuration["RemoteKeys:Username"];
var password = builder.Configuration["RemoteKeys:Password"];
if (string.IsNullOrWhiteSpace(username) || username.Contains(':'))
{
    throw new InvalidOperationException("Set RemoteKeys:Username to a non-empty value without a colon.");
}

if (string.IsNullOrEmpty(password) || password.Length < 16)
{
    throw new InvalidOperationException(
        "Set RemoteKeys:Password to a password of at least 16 characters, preferably through the RemoteKeys__Password environment variable.");
}

var configuredKeys = new Dictionary<string, ushort>(StringComparer.OrdinalIgnoreCase);
foreach (var key in builder.Configuration.GetSection("RemoteKeys:Keys").Get<string[]>() ?? [])
{
    if (!TryGetFunctionKey(key, out var virtualKey))
    {
        throw new InvalidOperationException($"Unsupported configured key '{key}'. Only F1 through F24 are supported.");
    }

    if (!configuredKeys.TryAdd(key.ToUpperInvariant(), virtualKey))
    {
        throw new InvalidOperationException($"Duplicate configured key '{key}'.");
    }
}

if (configuredKeys.Count == 0)
{
    throw new InvalidOperationException("Configure at least one key in RemoteKeys:Keys.");
}

var expectedUsername = Encoding.UTF8.GetBytes(username);
var expectedPassword = Encoding.UTF8.GetBytes(password);

builder.WebHost.UseUrls(serverUrl);
var app = builder.Build();

app.Use(async (context, next) =>
{
    context.Response.Headers.CacheControl = "no-store";
    context.Response.Headers.ContentSecurityPolicy =
        "default-src 'self'; base-uri 'none'; object-src 'none'; frame-ancestors 'none'";
    context.Response.Headers.XContentTypeOptions = "nosniff";
    context.Response.Headers.XFrameOptions = "DENY";
    if (!IsAuthorized(context.Request, expectedUsername, expectedPassword))
    {
        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        context.Response.Headers.WWWAuthenticate = "Basic realm=\"Remote Keys\", charset=\"UTF-8\"";
        return;
    }

    await next();
});

app.UseDefaultFiles();
app.UseStaticFiles();

app.MapGet("/api/keys", () => Results.Ok(configuredKeys.Keys.Order(StringComparer.OrdinalIgnoreCase)));

app.MapPost("/api/keys/{key}", (HttpRequest request, string key, ILogger<Program> logger) =>
{
    if (!HasSameOrigin(request))
    {
        return Results.StatusCode(StatusCodes.Status403Forbidden);
    }

    if (!configuredKeys.TryGetValue(key, out var virtualKey))
    {
        return Results.NotFound();
    }

    try
    {
        WindowsKeyboard.SendKey(virtualKey);
        return Results.NoContent();
    }
    catch (Win32Exception exception)
    {
        logger.LogError(exception, "Windows could not send configured key {Key}.", key);
        return Results.Problem("Windows could not send the key.", statusCode: StatusCodes.Status500InternalServerError);
    }
});

app.Run();

static bool TryGetFunctionKey(string key, out ushort virtualKey)
{
    virtualKey = 0;
    if (string.IsNullOrEmpty(key) ||
        key.Length is < 2 or > 3 ||
        (key[0] != 'F' && key[0] != 'f') ||
        key.AsSpan(1).ContainsAnyExceptInRange('0', '9') ||
        !int.TryParse(key.AsSpan(1), out var number) ||
        number is < 1 or > 24)
    {
        return false;
    }

    virtualKey = (ushort)(0x70 + number - 1);
    return true;
}

static bool IsAuthorized(HttpRequest request, byte[] expectedUsername, byte[] expectedPassword)
{
    var value = request.Headers.Authorization.ToString();
    if (value.Length > 2048 ||
        !AuthenticationHeaderValue.TryParse(value, out var authorization) ||
        !string.Equals(authorization.Scheme, "Basic", StringComparison.OrdinalIgnoreCase) ||
        string.IsNullOrEmpty(authorization.Parameter))
    {
        return false;
    }

    try
    {
        var decoded = new UTF8Encoding(false, true).GetString(Convert.FromBase64String(authorization.Parameter));
        var separator = decoded.IndexOf(':');
        if (separator <= 0)
        {
            return false;
        }

        var suppliedUsername = Encoding.UTF8.GetBytes(decoded[..separator]);
        var suppliedPassword = Encoding.UTF8.GetBytes(decoded[(separator + 1)..]);
        return CryptographicOperations.FixedTimeEquals(suppliedUsername, expectedUsername) &
               CryptographicOperations.FixedTimeEquals(suppliedPassword, expectedPassword);
    }
    catch (FormatException)
    {
        return false;
    }
    catch (DecoderFallbackException)
    {
        return false;
    }
}

static bool HasSameOrigin(HttpRequest request)
{
    var origin = request.Headers.Origin.ToString();
    return Uri.TryCreate(origin, UriKind.Absolute, out var originUri) &&
           (IPAddress.TryParse(originUri.Host, out _) ||
            string.Equals(originUri.Host, "localhost", StringComparison.OrdinalIgnoreCase)) &&
           string.Equals(originUri.Scheme, request.Scheme, StringComparison.OrdinalIgnoreCase) &&
           string.Equals(originUri.Authority, request.Host.Value, StringComparison.OrdinalIgnoreCase) &&
           originUri.AbsolutePath == "/" &&
           string.IsNullOrEmpty(originUri.Query) &&
           string.IsNullOrEmpty(originUri.Fragment) &&
           string.IsNullOrEmpty(originUri.UserInfo);
}
