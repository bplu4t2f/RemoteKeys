# Remote Keys

A .NET 10 Windows application that serves a small phone-friendly web page and sends only configured F-keys to the active Windows desktop.

## Configure

Edit `RemoteKeys` in `appsettings.json`:

- `Url`: HTTP listening URL. The default listens on all IPv4 interfaces on port 5080. To limit it to one network interface, set this to that computer's LAN IP instead.
- `Username`: Basic Auth username.
- `Keys`: the only buttons and keys the server will accept. Currently supported values are `F1` through `F24`.

Set a password of at least 16 characters in the environment. For a one-time PowerShell session:

```powershell
$env:RemoteKeys__Password = [guid]::NewGuid().ToString()
dotnet run --no-launch-profile
```

The server exits with an error if the password or key configuration is missing or invalid. Open `http://<server-lan-ip>:5080` on the phone and authenticate with the configured username and password. The app must remain running in the logged-in Windows user's session; keys are sent to whichever application is currently focused.

If Windows Firewall prompts, allow access only on the private network profile. Do not port-forward this server or expose it to the internet.

## VS Code

Use **Terminal → Run Task** to run `build` or `clean`. Run `package GitHub release (Windows x64)` to create a framework-dependent Windows x64 release archive named `artifacts/RemoteKeys-<version>-win-x64.zip`. The target computer must have the .NET 10 ASP.NET Core Runtime installed. Press **F5** and choose `RemoteKeys: Launch` to build and start the app under the debugger; VS Code prompts for the Basic Auth password for that debug session without saving it in the project.

## Versioning

Set the application version in the `<Version>` property in `RemoteKeys.csproj` (for example, `1.2.3` or `1.2.3-beta.1`) before creating a release. This sets the .NET application version and is used in the archive name, such as `RemoteKeys-1.2.3-win-x64.zip`.

## HTTP security note

HTTP Basic Auth does not encrypt credentials or requests. Anyone able to observe traffic on the network may recover the password. This setup assumes a trusted local network; use HTTPS before relying on it on an untrusted network. The server requires same-origin requests for key actions and accepts no key names outside the configured allowlist.
