# Remote Keys

A .NET 10 Windows desktop application that serves a phone-friendly web page and sends only configured F-keys to the active Windows desktop. The web server runs while the desktop GUI is open.

## Configure

Launch Remote Keys, enter a username and a password of at least 16 characters, choose allowed client IP addresses and keys, then select **Save settings and start server**. By default, the server listens on port 5080 on all IPv4 interfaces; the existing `RemoteKeys:Url` setting in `appsettings.json` can change the listening URL. Later changes to GUI settings are applied by saving and restarting the server from the GUI.

Settings are stored in the current user's roaming application data. The password is encrypted with Windows DPAPI for that user. Allowed hosts are client IP addresses (one per line); `*` allows any client. Select any combination of F1 through F24 and the media keys Play/Pause, Stop, Next, Previous, Volume Up, Volume Down, and Mute. The connected-clients list shows each IP address that made an HTTP request within the last 15 seconds.

Open `http://<server-lan-ip>:5080` on the phone and authenticate with the configured username and password. The app must remain open in the logged-in Windows user's session; keys are sent to whichever application is currently focused.

For games that do not respond to simulated keys, the **Input experiments** options let you try scan-code injection and a 50 ms key hold. These are off by default. Test them independently; scan-code mode may not support media keys, which do not always have a keyboard scan code. Some games ignore injected input regardless, and elevated games may require Remote Keys to run at the same integrity level.

If Windows Firewall prompts, allow access only on the private network profile. Do not port-forward this server or expose it to the internet.

## VS Code

Use **Terminal → Run Task** to run `build` or `clean`. Run `package GitHub release (Windows x64)` to create a framework-dependent Windows x64 release archive named `artifacts/RemoteKeys-<version>-win-x64.zip`. The target computer must have the .NET 10 Windows Desktop Runtime and ASP.NET Core Runtime installed. Press **F5** and choose `RemoteKeys: Launch` to build and start the desktop GUI under the debugger.

## Versioning

Set the application version in the `<Version>` property in `RemoteKeys.csproj` (for example, `1.2.3` or `1.2.3-beta.1`) before creating a release. This sets the .NET application version and is used in the archive name, such as `RemoteKeys-1.2.3-win-x64.zip`.

## HTTP security note

HTTP Basic Auth does not encrypt credentials or requests. Anyone able to observe traffic on the network may recover the password. This setup assumes a trusted local network; use HTTPS before relying on it on an untrusted network. The server requires same-origin requests for key actions and accepts no key names outside the configured allowlist.
