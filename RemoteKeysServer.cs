using System.ComponentModel;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Collections.Concurrent;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.AspNetCore.Hosting;

namespace RemoteKeys;

internal sealed class RemoteKeysServer
{
    private readonly WebApplication _app;
    private readonly ClientActivityTracker _clients;

    private RemoteKeysServer(WebApplication app, ClientActivityTracker clients)
    {
        _app = app;
        _clients = clients;
    }

    public static async Task<RemoteKeysServer> StartAsync(RemoteKeysSettings settings)
    {
        var validationError = RemoteKeysSettings.Validate(settings);
        if (validationError.Length > 0)
        {
            throw new InvalidOperationException(validationError);
        }

        var configuredKeys = new Dictionary<string, (ushort VirtualKey, bool IsExtended)>(StringComparer.OrdinalIgnoreCase);
        foreach (var key in settings.Keys)
        {
            if (!TryGetConfiguredKey(key, out var virtualKey, out var isExtended))
            {
                throw new InvalidOperationException($"Unsupported configured key '{key}'.");
            }

            if (!configuredKeys.TryAdd(key.ToUpperInvariant(), (virtualKey, isExtended)))
            {
                throw new InvalidOperationException($"Duplicate configured key '{key}'.");
            }
        }

        var clients = new ClientActivityTracker();
        var expectedUsername = Encoding.UTF8.GetBytes(settings.Username);
        var expectedPassword = Encoding.UTF8.GetBytes(settings.Password);
        var webRootPath = Path.Combine(AppContext.BaseDirectory, "wwwroot");
        if (!Directory.Exists(webRootPath))
        {
            webRootPath = Path.Combine(Directory.GetCurrentDirectory(), "wwwroot");
        }

        if (!Directory.Exists(webRootPath))
        {
            throw new DirectoryNotFoundException(
                "Could not locate the web client files in the application or working directory.");
        }

        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ContentRootPath = AppContext.BaseDirectory,
            WebRootPath = webRootPath
        });
        builder.WebHost.UseUrls(settings.ServerUrl);
        builder.Logging.ClearProviders();
        builder.Logging.AddDebug();
        var app = builder.Build();

        app.Use(async (context, next) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            context.Response.Headers.ContentSecurityPolicy =
                "default-src 'self'; base-uri 'none'; object-src 'none'; frame-ancestors 'none'";
            context.Response.Headers.XContentTypeOptions = "nosniff";
            context.Response.Headers.XFrameOptions = "DENY";

            clients.Record(context.Connection.RemoteIpAddress);
            if (!settings.AllowsClient(context.Connection.RemoteIpAddress))
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                return;
            }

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
        app.MapPost("/api/keys/{key}", (HttpRequest request, string key, ILogger<RemoteKeysServer> logger) =>
        {
            if (!HasSameOrigin(request))
            {
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }

            if (!configuredKeys.TryGetValue(key, out var configuredKey))
            {
                return Results.NotFound();
            }

            try
            {
                WindowsKeyboard.SendKey(
                    configuredKey.VirtualKey,
                    configuredKey.IsExtended,
                    settings.UseScanCodeInput,
                    settings.HoldKeysForGames);
                return Results.NoContent();
            }
            catch (Win32Exception exception)
            {
                logger.LogError(exception, "Windows could not send configured key {Key}.", key);
                return Results.Problem("Windows could not send the key.", statusCode: StatusCodes.Status500InternalServerError);
            }
            catch (InvalidOperationException exception)
            {
                logger.LogError(exception, "Windows could not map configured key {Key} to a scan code.", key);
                return Results.Problem("Windows could not map the key to a scan code.", statusCode: StatusCodes.Status500InternalServerError);
            }
            catch (AggregateException exception)
            {
                logger.LogError(exception, "Windows could not release configured key {Key}.", key);
                return Results.Problem("Windows could not release the key.", statusCode: StatusCodes.Status500InternalServerError);
            }
        });

        try
        {
            await app.StartAsync();
            return new RemoteKeysServer(app, clients);
        }
        catch
        {
            await app.DisposeAsync();
            throw;
        }
    }

    public IReadOnlyList<ConnectedClient> GetConnectedClients() => _clients.GetConnectedClients();

    public async Task StopAsync()
    {
        try
        {
            await _app.StopAsync();
        }
        finally
        {
            await _app.DisposeAsync();
        }
    }

    internal static bool TryGetConfiguredKey(string key, out ushort virtualKey, out bool isExtended)
    {
        virtualKey = 0;
        isExtended = false;
        if (string.IsNullOrEmpty(key))
        {
            return false;
        }

        if (key.Length is >= 2 and <= 3 &&
            (key[0] == 'F' || key[0] == 'f') &&
            !key.AsSpan(1).ContainsAnyExceptInRange('0', '9') &&
            int.TryParse(key.AsSpan(1), out var number) &&
            number is >= 1 and <= 24)
        {
            virtualKey = (ushort)(0x70 + number - 1);
            return true;
        }

        switch (key.ToUpperInvariant())
        {
            case "MEDIAPLAYPAUSE":
                virtualKey = 0xB3;
                break;
            case "MEDIASTOP":
                virtualKey = 0xB2;
                break;
            case "MEDIANEXT":
                virtualKey = 0xB0;
                break;
            case "MEDIAPREVIOUS":
                virtualKey = 0xB1;
                break;
            case "VOLUMEUP":
                virtualKey = 0xAF;
                break;
            case "VOLUMEDOWN":
                virtualKey = 0xAE;
                break;
            case "VOLUMEMUTE":
                virtualKey = 0xAD;
                break;
            default:
                return false;
        }

        isExtended = true;
        return true;
    }

    private static bool IsAuthorized(HttpRequest request, byte[] expectedUsername, byte[] expectedPassword)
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

    private static bool HasSameOrigin(HttpRequest request)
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
}

internal sealed record ConnectedClient(string Address, DateTimeOffset LastRequest);

internal sealed class ClientActivityTracker
{
    private static readonly TimeSpan ConnectedWindow = TimeSpan.FromSeconds(15);
    private readonly ConcurrentDictionary<IPAddress, DateTimeOffset> _lastRequests = new();

    public void Record(IPAddress? address)
    {
        if (address is null)
        {
            return;
        }

        var normalized = address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;
        _lastRequests[normalized] = DateTimeOffset.UtcNow;
    }

    public IReadOnlyList<ConnectedClient> GetConnectedClients()
    {
        var cutoff = DateTimeOffset.UtcNow - ConnectedWindow;
        foreach (var entry in _lastRequests)
        {
            if (entry.Value < cutoff)
            {
                _lastRequests.TryRemove(new KeyValuePair<IPAddress, DateTimeOffset>(entry.Key, entry.Value));
            }
        }

        return _lastRequests
            .Where(entry => entry.Value >= cutoff)
            .OrderBy(entry => entry.Key.ToString(), StringComparer.OrdinalIgnoreCase)
            .Select(entry => new ConnectedClient(entry.Key.ToString(), entry.Value))
            .ToArray();
    }
}
