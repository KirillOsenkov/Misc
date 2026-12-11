namespace PlainText;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        // Done before the single-instance check: when a copy in another folder is already running,
        // the startup entry is still updated to the path of the copy that was started last.
        Startup.Initialize();

        using var mutex = new Mutex(initiallyOwned: true, @"Local\PlainText.SingleInstance", out bool isFirstInstance);
        if (!isFirstInstance)
        {
            return;
        }

        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        using var trayApp = new TrayApp();
        Application.Run();
    }
}
