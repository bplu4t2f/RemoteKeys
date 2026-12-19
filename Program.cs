namespace RemoteKeys;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("Remote Keys can only run on Windows.");
        }

        ApplicationConfiguration.Initialize();
        try
        {
            Application.Run(new MainForm(SettingsStore.Load()));
        }
        catch (Exception exception)
        {
            MessageBox.Show(
                exception.Message,
                "Remote Keys",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }
    }
}
