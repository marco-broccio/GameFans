using GameFans.Core;
using Velopack;

namespace GameFans;

internal static class Program
{
    private const string MutexName = "Global\\GameFans.SingleInstance";
    private const string ShowEventName = "Global\\GameFans.Show";

    [STAThread]
    private static void Main(string[] args)
    {
        // Velopack install/update/uninstall hooks. Must run first.
        VelopackApp.Build()
            .OnBeforeUninstallFastCallback(_ => { try { Autostart.Set(false); } catch { } })
            .Run();

        if (!Elevation.IsAdmin())
        {
            // Fan control needs admin rights for the hardware driver.
            if (!Elevation.RelaunchElevated(args))
                MessageBox.Show("GameFans ha bisogno dei permessi di amministratore per controllare le ventole.",
                    "GameFans", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        using var mutex = new Mutex(true, MutexName, out var first);
        if (!first && args.Contains("--restart"))
        {
            // Previous instance is shutting down: wait for it to release the mutex.
            try { first = mutex.WaitOne(15000); } catch (AbandonedMutexException) { first = true; }
        }
        if (!first)
        {
            try { EventWaitHandle.OpenExisting(ShowEventName).Set(); } catch { }
            return;
        }

        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            ScreenBlackout.RestorePointer();
            Log.Write("CRASH: " + e.ExceptionObject);
        };
        ScreenBlackout.RestorePointer();   // in case the app was killed while the screen was black
        Application.ThreadException += (_, e) => Log.Write("UI error: " + e.Exception);

        ApplicationConfiguration.Initialize();
        var form = new MainForm(startHidden: args.Contains("--tray"), justUpdated: args.Contains("--updated"));

        using var showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
        var listener = new Thread(() =>
        {
            while (showEvent.WaitOne()) form.BringToFrontFromOtherInstance();
        }) { IsBackground = true };
        listener.Start();

        Application.Run(form);
    }
}
