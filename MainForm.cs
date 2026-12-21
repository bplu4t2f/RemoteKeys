using System.Drawing;
using System.Windows.Forms;

namespace RemoteKeys;

internal sealed class MainForm : Form
{
    private readonly TextBox _username = new();
    private readonly TextBox _password = new();
    private readonly TextBox _allowedHosts = new();
    private readonly CheckBox _useScanCodeInput = new();
    private readonly CheckBox _holdKeysForGames = new();
    private readonly List<(CheckBox Option, string Key)> _keyOptions = [];
    private readonly Label _serverStatus = new();
    private readonly Label _clientCount = new();
    private readonly DataGridView _clientsGrid = new();
    private readonly Button _saveButton = new();
    private readonly System.Windows.Forms.Timer _refreshTimer = new() { Interval = 1000 };
    private readonly string _serverUrl;
    private RemoteKeysServer? _server;
    private bool _allowClose;
    private bool _closing;

    public MainForm(RemoteKeysSettings settings)
    {
        _serverUrl = settings.ServerUrl;
        Text = "Remote Keys";
        MinimumSize = new Size(690, 710);
        Size = new Size(820, 950);
        StartPosition = FormStartPosition.CenterScreen;
        Font = new Font("Segoe UI", 9F);

        var content = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoScroll = true,
            Padding = new Padding(24),
            BackColor = Color.FromArgb(247, 248, 250)
        };
        Controls.Add(content);

        content.Controls.Add(new Label
        {
            Text = "Remote Keys",
            Font = new Font("Segoe UI Semibold", 22F),
            AutoSize = true,
            Margin = new Padding(0, 0, 0, 3)
        });
        content.Controls.Add(new Label
        {
            Text = "Manage access to the keys sent to your Windows desktop.",
            AutoSize = true,
            ForeColor = Color.FromArgb(90, 98, 109),
            Margin = new Padding(0, 0, 0, 17)
        });

        AddSectionTitle(content, "Server");
        _serverStatus.AutoSize = true;
        _serverStatus.Text = "Not running - configure settings to start.";
        _serverStatus.Margin = new Padding(0, 0, 0, 12);
        content.Controls.Add(_serverStatus);

        AddSectionTitle(content, "Client credentials");
        _username.Text = settings.Username;
        _username.Width = 430;
        AddField(content, "Username", _username);
        _password.Text = settings.Password;
        _password.UseSystemPasswordChar = true;
        _password.Width = 430;
        AddField(content, "Password (at least 16 characters)", _password);

        AddSectionTitle(content, "Allowed hosts");
        content.Controls.Add(new Label
        {
            Text = "Enter client IP addresses, one per line. Use * to allow any host.",
            AutoSize = true,
            ForeColor = Color.FromArgb(90, 98, 109),
            Margin = new Padding(0, 0, 0, 7)
        });
        _allowedHosts.Multiline = true;
        _allowedHosts.AcceptsReturn = true;
        _allowedHosts.ScrollBars = ScrollBars.Vertical;
        _allowedHosts.Height = 66;
        _allowedHosts.Width = 430;
        _allowedHosts.Text = settings.AllowedHosts;
        content.Controls.Add(_allowedHosts);

        AddSectionTitle(content, "Allowed keys");
        var keysPanel = new FlowLayoutPanel
        {
            AutoSize = true,
            MaximumSize = new Size(520, 0),
            WrapContents = true,
            Margin = new Padding(0, 0, 0, 15)
        };
        var enabledKeys = new HashSet<string>(settings.Keys, StringComparer.OrdinalIgnoreCase);
        for (var number = 1; number <= 24; number++)
        {
            var key = $"F{number}";
            var option = new CheckBox
            {
                Text = key,
                Checked = enabledKeys.Contains(key),
                AutoSize = true,
                Margin = new Padding(0, 0, 16, 8)
            };
            _keyOptions.Add((option, key));
            keysPanel.Controls.Add(option);
        }

        (string Key, string Label)[] mediaKeys =
        [
            ("MediaPlayPause", "Play/Pause"),
            ("MediaStop", "Stop"),
            ("MediaNext", "Next"),
            ("MediaPrevious", "Previous"),
            ("VolumeUp", "Volume Up"),
            ("VolumeDown", "Volume Down"),
            ("VolumeMute", "Mute")
        ];
        foreach (var (key, label) in mediaKeys)
        {
            var option = new CheckBox
            {
                Text = label,
                Checked = enabledKeys.Contains(key),
                AutoSize = true,
                Margin = new Padding(0, 0, 16, 8)
            };
            _keyOptions.Add((option, key));
            keysPanel.Controls.Add(option);
        }

        content.Controls.Add(keysPanel);

        AddSectionTitle(content, "Input experiments");
        _useScanCodeInput.Text = "Use scan-code input (experimental)";
        _useScanCodeInput.Checked = settings.UseScanCodeInput;
        _useScanCodeInput.AutoSize = true;
        _useScanCodeInput.Margin = new Padding(0, 0, 0, 8);
        content.Controls.Add(_useScanCodeInput);
        _holdKeysForGames.Text = "Hold each key for 50 ms (experimental)";
        _holdKeysForGames.Checked = settings.HoldKeysForGames;
        _holdKeysForGames.AutoSize = true;
        _holdKeysForGames.Margin = new Padding(0, 0, 0, 15);
        content.Controls.Add(_holdKeysForGames);

        _saveButton.Text = "Save settings and start server";
        _saveButton.AutoSize = true;
        _saveButton.Padding = new Padding(12, 6, 12, 6);
        _saveButton.Margin = new Padding(0, 2, 0, 20);
        _saveButton.Click += SaveSettings;
        content.Controls.Add(_saveButton);

        AddSectionTitle(content, "Connected clients");
        _clientCount.AutoSize = true;
        _clientCount.Text = "No clients connected.";
        _clientCount.Margin = new Padding(0, 0, 0, 8);
        content.Controls.Add(_clientCount);
        ConfigureClientsGrid();
        content.Controls.Add(_clientsGrid);

        _refreshTimer.Tick += (_, _) => RefreshClients();
        Shown += StartConfiguredServer;
        FormClosing += CloseServer;
        content.SizeChanged += (_, _) =>
        {
            _clientsGrid.Width = Math.Max(400, content.ClientSize.Width - content.Padding.Horizontal - 28);
        };
    }

    private static void AddSectionTitle(FlowLayoutPanel parent, string title)
    {
        parent.Controls.Add(new Label
        {
            Text = title,
            Font = new Font("Segoe UI Semibold", 12F),
            AutoSize = true,
            Margin = new Padding(0, 8, 0, 8)
        });
    }

    private static void AddField(FlowLayoutPanel parent, string title, Control field)
    {
        var group = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoSize = true,
            Margin = new Padding(0, 0, 0, 12)
        };
        group.Controls.Add(new Label { Text = title, AutoSize = true, Margin = new Padding(0, 0, 0, 4) });
        group.Controls.Add(field);
        parent.Controls.Add(group);
    }

    private void ConfigureClientsGrid()
    {
        _clientsGrid.AllowUserToAddRows = false;
        _clientsGrid.AllowUserToDeleteRows = false;
        _clientsGrid.AllowUserToResizeRows = false;
        _clientsGrid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
        _clientsGrid.BackgroundColor = Color.White;
        _clientsGrid.BorderStyle = BorderStyle.FixedSingle;
        _clientsGrid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize;
        _clientsGrid.ReadOnly = true;
        _clientsGrid.RowHeadersVisible = false;
        _clientsGrid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        _clientsGrid.Height = 170;
        _clientsGrid.Width = 720;
        _clientsGrid.Columns.Add("Address", "Client IP");
        _clientsGrid.Columns.Add("LastRequest", "Last request");
    }

    private async void StartConfiguredServer(object? sender, EventArgs e)
    {
        if (RemoteKeysSettings.Validate(GetFormSettings()).Length > 0)
        {
            SetServerStatus("Set a valid password and settings, then save to start the server.", Color.DarkOrange);
            return;
        }

        _saveButton.Enabled = false;
        try
        {
            await StartServer();
        }
        catch (Exception exception)
        {
            SetServerStatus($"Server failed: {exception.Message}", Color.Firebrick);
            MessageBox.Show(this, exception.Message, "Remote Keys", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            if (!_closing)
            {
                _saveButton.Enabled = true;
            }
        }
    }

    private async void SaveSettings(object? sender, EventArgs e)
    {
        var settings = GetFormSettings();
        var error = RemoteKeysSettings.Validate(settings);
        if (error.Length > 0)
        {
            SetServerStatus(error, Color.Firebrick);
            return;
        }

        _saveButton.Enabled = false;
        try
        {
            SettingsStore.Save(settings);
            if (_server is not null)
            {
                await StopServer();
            }

            await StartServer();
        }
        catch (Exception exception)
        {
            SetServerStatus($"Server failed: {exception.Message}", Color.Firebrick);
            MessageBox.Show(this, exception.Message, "Remote Keys", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            if (!_closing)
            {
                _saveButton.Enabled = true;
            }
        }
    }

    private async Task StartServer()
    {
        var server = await RemoteKeysServer.StartAsync(GetFormSettings());
        if (_closing)
        {
            await server.StopAsync();
            return;
        }

        _server = server;
        _saveButton.Text = "Save settings and restart server";
        SetServerStatus($"Running at {_serverUrl}", Color.ForestGreen);
        _refreshTimer.Start();
        RefreshClients();
    }

    private async Task StopServer()
    {
        _refreshTimer.Stop();
        var server = _server;
        _server = null;
        if (server is not null)
        {
            await server.StopAsync();
        }

        _clientsGrid.Rows.Clear();
        _clientCount.Text = "No clients connected.";
    }

    private void RefreshClients()
    {
        var clients = _server?.GetConnectedClients() ?? [];
        _clientsGrid.Rows.Clear();
        foreach (var client in clients)
        {
            _clientsGrid.Rows.Add(client.Address, client.LastRequest.ToLocalTime().ToString("HH:mm:ss"));
        }

        _clientCount.Text = clients.Count == 1
            ? "1 client active in the last 15 seconds"
            : $"{clients.Count} clients active in the last 15 seconds";
    }

    private RemoteKeysSettings GetFormSettings() => new(
        _username.Text,
        _password.Text,
        _allowedHosts.Text,
        _keyOptions.Where(item => item.Option.Checked).Select(item => item.Key).ToArray(),
        _serverUrl,
        _useScanCodeInput.Checked,
        _holdKeysForGames.Checked);

    private void SetServerStatus(string text, Color color)
    {
        _serverStatus.Text = text;
        _serverStatus.ForeColor = color;
    }

    private async void CloseServer(object? sender, FormClosingEventArgs e)
    {
        if (_allowClose)
        {
            return;
        }

        e.Cancel = true;
        if (_closing)
        {
            return;
        }

        _closing = true;
        Enabled = false;
        try
        {
            await StopServer();
        }
        catch (Exception exception)
        {
            MessageBox.Show(this, exception.Message, "Remote Keys shutdown error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            _allowClose = true;
            Close();
        }
    }
}
