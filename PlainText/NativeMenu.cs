using System.Runtime.InteropServices;

namespace PlainText;

/// <summary>
/// A Win32 popup menu. It is drawn by Windows, so the check mark column has the correct width at every DPI.
/// (The check mark of a ContextMenuStrip is drawn too close to the item text at 200% scaling.)
/// </summary>
internal sealed class NativeMenu : IDisposable
{
    private const uint MF_STRING = 0x0000;
    private const uint MF_CHECKED = 0x0008;
    private const uint MF_SEPARATOR = 0x0800;
    private const uint TPM_RIGHTBUTTON = 0x0002;
    private const uint TPM_NONOTIFY = 0x0080;
    private const uint TPM_RETURNCMD = 0x0100;
    private const uint WM_NULL = 0x0000;

    // A separator has no text.
    private sealed class Item(string? text, Action? onClick, Func<bool>? isChecked, bool isDefault)
    {
        public string? Text => text;
        public Action? OnClick => onClick;
        public Func<bool>? IsChecked => isChecked;
        public bool IsDefault => isDefault;
    }

    private readonly List<Item> items = new();

    // TrackPopupMenuEx requires a window of the calling thread. This one is never displayed.
    private readonly NativeWindow owner = new();

    public NativeMenu()
    {
        owner.CreateHandle(new CreateParams());
    }

    /// <param name="isChecked">Called each time the menu is displayed; the item has a check mark when it returns true.</param>
    /// <param name="isDefault">The default item is displayed in bold.</param>
    public void Add(string text, Action onClick, Func<bool>? isChecked = null, bool isDefault = false)
    {
        items.Add(new Item(text, onClick, isChecked, isDefault));
    }

    public void AddSeparator()
    {
        items.Add(new Item(text: null, onClick: null, isChecked: null, isDefault: false));
    }

    /// <summary>
    /// Displays the menu at the given screen position and runs the action of the item that was clicked.
    /// Returns after the menu is closed.
    /// </summary>
    public void Show(Point screenPosition)
    {
        int command;
        IntPtr menu = CreatePopupMenu();
        try
        {
            // The command id of an item is its index + 1; TrackPopupMenuEx returns 0 when no item was clicked.
            for (int i = 0; i < items.Count; i++)
            {
                Item item = items[i];
                if (item.Text is null)
                {
                    AppendMenu(menu, MF_SEPARATOR, UIntPtr.Zero, null);
                    continue;
                }

                uint flags = MF_STRING | (item.IsChecked?.Invoke() == true ? MF_CHECKED : 0);
                AppendMenu(menu, flags, (UIntPtr)(uint)(i + 1), item.Text);
                if (item.IsDefault)
                {
                    SetMenuDefaultItem(menu, (uint)(i + 1), byPosition: 0);
                }
            }

            // Without SetForegroundWindow the menu is not closed by a click outside it.
            // The WM_NULL message afterwards is the documented companion of that call for notification area menus.
            SetForegroundWindow(owner.Handle);
            command = TrackPopupMenuEx(
                menu,
                TPM_RETURNCMD | TPM_NONOTIFY | TPM_RIGHTBUTTON,
                screenPosition.X,
                screenPosition.Y,
                owner.Handle,
                IntPtr.Zero);
            PostMessage(owner.Handle, WM_NULL, IntPtr.Zero, IntPtr.Zero);
        }
        finally
        {
            DestroyMenu(menu);
        }

        if (command > 0)
        {
            items[command - 1].OnClick?.Invoke();
        }
    }

    public void Dispose()
    {
        owner.DestroyHandle();
    }

    [DllImport("user32.dll")]
    private static extern IntPtr CreatePopupMenu();

    [DllImport("user32.dll", EntryPoint = "AppendMenuW", CharSet = CharSet.Unicode)]
    private static extern bool AppendMenu(IntPtr menu, uint flags, UIntPtr id, string? text);

    [DllImport("user32.dll")]
    private static extern bool SetMenuDefaultItem(IntPtr menu, uint item, uint byPosition);

    [DllImport("user32.dll")]
    private static extern int TrackPopupMenuEx(IntPtr menu, uint flags, int x, int y, IntPtr window, IntPtr parameters);

    [DllImport("user32.dll")]
    private static extern bool DestroyMenu(IntPtr menu);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr window);

    [DllImport("user32.dll", EntryPoint = "PostMessageW")]
    private static extern bool PostMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);
}
