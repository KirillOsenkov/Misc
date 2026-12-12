using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace PlainText;

internal static class Program
{
    private const uint WM_QUIT = 0x0012;

    [STAThread]
    private static void Main()
    {
        // The copy that was started last is the one that is used: with "Run at startup" on,
        // the startup entry is updated to the path of this exe.
        Startup.Initialize();

        using var mutex = new Mutex(initiallyOwned: true, @"Local\PlainText.SingleInstance", out bool ownsMutex);
        if (!ownsMutex)
        {
            // An instance of this same exe is left running, and this process exits.
            // An instance of a copy in another folder is stopped and replaced by this process.
            if (!StopInstancesFromOtherLocations() || !Acquire(mutex))
            {
                return;
            }
        }

        try
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            using var trayApp = new TrayApp();
            Application.Run();
        }
        finally
        {
            mutex.ReleaseMutex();
        }
    }

    /// <summary>
    /// Stops the instances in this session whose exe is at a different path than this one.
    /// </summary>
    /// <returns>true if an instance was stopped.</returns>
    private static bool StopInstancesFromOtherLocations()
    {
        string ownPath = Path.GetFullPath(Application.ExecutablePath);
        bool stoppedAny = false;

        using Process current = Process.GetCurrentProcess();
        foreach (Process process in Process.GetProcessesByName(current.ProcessName))
        {
            using (process)
            {
                try
                {
                    if (process.Id == current.Id || process.SessionId != current.SessionId)
                    {
                        continue;
                    }

                    string path = Path.GetFullPath(process.MainModule.FileName);
                    if (string.Equals(path, ownPath, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    // WM_QUIT ends the message loop of the other instance, so it removes its icon and exits normally.
                    // Threads without a message queue do not receive the message. This works with every earlier build too.
                    foreach (ProcessThread thread in process.Threads)
                    {
                        PostThreadMessage((uint)thread.Id, WM_QUIT, IntPtr.Zero, IntPtr.Zero);
                    }

                    if (!process.WaitForExit(3000))
                    {
                        process.Kill();
                        process.WaitForExit(3000);
                    }

                    stoppedAny = true;
                }
                catch (Exception e) when (e is Win32Exception or InvalidOperationException or NotSupportedException)
                {
                    // The process has exited in the meantime, or it cannot be opened (it runs elevated, for example).
                }
            }
        }

        return stoppedAny;
    }

    private static bool Acquire(Mutex mutex)
    {
        try
        {
            return mutex.WaitOne(TimeSpan.FromSeconds(5));
        }
        catch (AbandonedMutexException)
        {
            // The other instance exited without releasing the mutex; this thread now owns it.
            return true;
        }
    }

    [DllImport("user32.dll", EntryPoint = "PostThreadMessageW")]
    private static extern bool PostThreadMessage(uint threadId, uint message, IntPtr wParam, IntPtr lParam);
}
