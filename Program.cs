using Velopack;

namespace PodBridge;

internal static class Program
{
    [STAThread]
    static void Main()
    {
        // Must run first: lets the installer/updater/uninstaller call into PodBridge and exit straight away.
        VelopackApp.Build()
            .OnBeforeUninstallFastCallback(_ => Startup.Set(false))
            .Run();

        using var mutex = new Mutex(true, "PodBridge.SingleInstance", out bool createdNew);
        if (!createdNew)
        {
            bool acquired;
            try { acquired = mutex.WaitOne(3000); }       // allows "Restart PodBridge"
            catch (AbandonedMutexException) { acquired = true; }
            if (!acquired)
            {
                MessageBox.Show("PodBridge is already running — look for it in the system tray.", "PodBridge");
                return;
            }
        }

        ApplicationConfiguration.Initialize();
        if (Updater.IsInstalledCopy) Startup.Repair();
        Application.ThreadException += (_, e) => Log.Event("Unexpected error: " + e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Event("Fatal error: " + e.ExceptionObject);
        try
        {
            Application.Run(new TrayApp());
        }
        catch (Exception ex)
        {
            Log.Event("PodBridge couldn't start: " + ex);
            MessageBox.Show(
                "PodBridge couldn't start.\n\n" + ex.GetType().Name + ": " + ex.Message +
                "\n\nDetails were saved to:\n" + Log.FilePath + "\n\n(Press Ctrl+C to copy this message.)",
                "PodBridge", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
}
