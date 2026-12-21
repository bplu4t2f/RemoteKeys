using System.Net;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;

namespace RemoteKeys;

internal sealed record RemoteKeysSettings(
    string Username,
    string Password,
    string AllowedHosts,
    IReadOnlyList<string> Keys,
    string ServerUrl,
    bool UseScanCodeInput = false,
    bool HoldKeysForGames = false)
{
    public static string Validate(RemoteKeysSettings settings)
    {
        if (string.IsNullOrWhiteSpace(settings.Username) || settings.Username.Contains(':'))
        {
            return "Username must not be empty or contain a colon.";
        }

        if (string.IsNullOrEmpty(settings.Password) || settings.Password.Length < 16)
        {
            return "Password must be at least 16 characters long.";
        }

        if (!Uri.TryCreate(settings.ServerUrl, UriKind.Absolute, out var serverUri) ||
            serverUri.Scheme != Uri.UriSchemeHttp ||
            serverUri.AbsolutePath != "/" ||
            !string.IsNullOrEmpty(serverUri.Query) ||
            !string.IsNullOrEmpty(serverUri.Fragment))
        {
            return "The listening URL must be an HTTP URL with no path, query, or fragment.";
        }

        if (!TryParseAllowedHosts(settings.AllowedHosts, out _))
        {
            return "Allowed hosts must be * or a list of valid IP addresses, one per line.";
        }

        if (settings.Keys.Count == 0 ||
            settings.Keys.Any(key => !RemoteKeysServer.TryGetConfiguredKey(key, out _, out _)) ||
            settings.Keys.Distinct(StringComparer.OrdinalIgnoreCase).Count() != settings.Keys.Count)
        {
            return "Select at least one unique supported key.";
        }

        return string.Empty;
    }

    public bool AllowsClient(IPAddress? address)
    {
        if (AllowedHosts.Trim() == "*")
        {
            return true;
        }

        return address is not null &&
               TryParseAllowedHosts(AllowedHosts, out var allowed) &&
               allowed.Contains(Normalize(address));
    }

    private static bool TryParseAllowedHosts(string value, out HashSet<IPAddress> addresses)
    {
        addresses = [];
        var entries = value.Split(['\r', '\n', ',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (entries.Length == 1 && entries[0] == "*")
        {
            return true;
        }

        if (entries.Length == 0 || entries.Any(entry => entry == "*" || !IPAddress.TryParse(entry, out _)))
        {
            return false;
        }

        foreach (var entry in entries)
        {
            if (!IPAddress.TryParse(entry, out var address))
            {
                return false;
            }

            addresses.Add(Normalize(address));
        }

        return addresses.Count > 0;
    }

    private static IPAddress Normalize(IPAddress address) =>
        address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;
}

internal static class SettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private static string SettingsPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "RemoteKeys",
        "settings.json");

    public static RemoteKeysSettings Load()
    {
        var configuration = new ConfigurationBuilder()
            .SetBasePath(AppContext.BaseDirectory)
            .AddJsonFile("appsettings.json", optional: true)
            .AddJsonFile(
                $"appsettings.{Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT") ?? "Production"}.json",
                optional: true)
            .AddEnvironmentVariables()
            .Build();
        var serverUrl = configuration["RemoteKeys:Url"] ?? "http://0.0.0.0:5080";

        if (File.Exists(SettingsPath))
        {
            var stored = JsonSerializer.Deserialize<StoredSettings>(File.ReadAllText(SettingsPath))
                ?? throw new InvalidDataException("The saved Remote Keys settings file is empty.");
            return new RemoteKeysSettings(
                stored.Username,
                UnprotectPassword(stored.ProtectedPassword),
                stored.AllowedHosts,
                stored.Keys,
                stored.ServerUrl ?? serverUrl,
                stored.UseScanCodeInput,
                stored.HoldKeysForGames);
        }

        return new RemoteKeysSettings(
            configuration["RemoteKeys:Username"] ?? "remote",
            configuration["RemoteKeys:Password"] ?? string.Empty,
            configuration["RemoteKeys:AllowedHosts"] ?? "*",
            configuration.GetSection("RemoteKeys:Keys").Get<string[]>() ?? ["F1", "F2", "F3", "F4"],
            serverUrl);
    }

    public static void Save(RemoteKeysSettings settings)
    {
        var directory = Path.GetDirectoryName(SettingsPath)
            ?? throw new InvalidOperationException("Could not determine the settings directory.");
        Directory.CreateDirectory(directory);

        var temporaryPath = SettingsPath + ".tmp";
        var stored = new StoredSettings(
            settings.Username,
            ProtectPassword(settings.Password),
            settings.AllowedHosts,
            settings.Keys,
            settings.ServerUrl,
            settings.UseScanCodeInput,
            settings.HoldKeysForGames);
        File.WriteAllText(temporaryPath, JsonSerializer.Serialize(stored, JsonOptions));
        File.Move(temporaryPath, SettingsPath, overwrite: true);
    }

    private static string ProtectPassword(string password) =>
        Convert.ToBase64String(TransformPassword(Encoding.UTF8.GetBytes(password), protect: true));

    private static string UnprotectPassword(string protectedPassword)
    {
        try
        {
            return new UTF8Encoding(false, true).GetString(
                TransformPassword(Convert.FromBase64String(protectedPassword), protect: false));
        }
        catch (FormatException exception)
        {
            throw new InvalidDataException("The saved password is not valid DPAPI data.", exception);
        }
        catch (DecoderFallbackException exception)
        {
            throw new InvalidDataException("The saved password is not valid UTF-8 data.", exception);
        }
    }

    private static byte[] TransformPassword(byte[] data, bool protect)
    {
        var inputPointer = Marshal.AllocHGlobal(data.Length);
        try
        {
            Marshal.Copy(data, 0, inputPointer, data.Length);
            var input = new DataBlob { Length = data.Length, Data = inputPointer };
            DataBlob output;
            var succeeded = protect
                ? CryptProtectData(ref input, null, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 1, out output)
                : CryptUnprotectData(ref input, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 1, out output);
            if (!succeeded)
            {
                throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
            }

            try
            {
                var result = new byte[output.Length];
                Marshal.Copy(output.Data, result, 0, output.Length);
                return result;
            }
            finally
            {
                LocalFree(output.Data);
            }
        }
        finally
        {
            Marshal.FreeHGlobal(inputPointer);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DataBlob
    {
        public int Length;
        public IntPtr Data;
    }

    private sealed record StoredSettings(
        string Username,
        string ProtectedPassword,
        string AllowedHosts,
        IReadOnlyList<string> Keys,
        string? ServerUrl,
        bool UseScanCodeInput = false,
        bool HoldKeysForGames = false);

    [DllImport("Crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptProtectData(
        ref DataBlob input,
        string? description,
        IntPtr optionalEntropy,
        IntPtr reserved,
        IntPtr prompt,
        uint flags,
        out DataBlob output);

    [DllImport("Crypt32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptUnprotectData(
        ref DataBlob input,
        IntPtr description,
        IntPtr optionalEntropy,
        IntPtr reserved,
        IntPtr prompt,
        uint flags,
        out DataBlob output);

    [DllImport("Kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr memory);
}
