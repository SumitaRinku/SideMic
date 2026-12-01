using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace VoxDeck.App.SystemIntegration;

public sealed class GlobalHotkeyService : IDisposable
{
    private const int WH_KEYBOARD_LL = 13;
    private const int WH_MOUSE_LL = 14;
    private const int WM_KEYDOWN = 0x0100;
    private const int WM_KEYUP = 0x0101;
    private const int WM_SYSKEYDOWN = 0x0104;
    private const int WM_SYSKEYUP = 0x0105;
    private const int WM_XBUTTONDOWN = 0x020B;
    private const int WM_XBUTTONUP = 0x020C;
    private const int XBUTTON1 = 0x0001;
    private const int XBUTTON2 = 0x0002;

    private delegate IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct KBDLLHOOKSTRUCT
    {
        public uint vkCode;
        public uint scanCode;
        public uint flags;
        public uint time;
        public UIntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSLLHOOKSTRUCT
    {
        public int ptX;
        public int ptY;
        public uint mouseData;
        public uint flags;
        public uint time;
        public UIntPtr dwExtraInfo;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, HookProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern IntPtr GetModuleHandle(string? lpModuleName);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    // Keep delegates as instance fields so GC never collects them
    private readonly HookProc _kbProc;
    private readonly HookProc _mouseProc;
    private IntPtr _kbHook = IntPtr.Zero;
    private IntPtr _mouseHook = IntPtr.Zero;

    private readonly HashSet<int> _pressedVks = [];
    private readonly Dictionary<string, string> _activeHoldCombos = new(StringComparer.OrdinalIgnoreCase);
    private volatile bool _isRecording;
    private bool _disposed;

    public event Action<string>? HotkeyDown;
    public event Action<string>? HotkeyUp;
    public event Action<string>? HotkeyRecorded;

    public GlobalHotkeyService()
    {
        _kbProc = KeyboardHookCallback;
        _mouseProc = MouseHookCallback;
    }

    public void Install()
    {
        if (_kbHook != IntPtr.Zero) return;
        using var curProc = Process.GetCurrentProcess();
        using var curMod = curProc.MainModule;
        IntPtr hMod = GetModuleHandle(curMod?.ModuleName);
        _kbHook = SetWindowsHookEx(WH_KEYBOARD_LL, _kbProc, hMod, 0);
        _mouseHook = SetWindowsHookEx(WH_MOUSE_LL, _mouseProc, hMod, 0);
    }

    public void StartRecording()
    {
        _isRecording = true;
    }

    public void CancelRecording()
    {
        _isRecording = false;
    }

    private IntPtr KeyboardHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            int msg = wParam.ToInt32();
            var data = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
            int vk = (int)data.vkCode;

            bool isDown = msg == WM_KEYDOWN || msg == WM_SYSKEYDOWN;
            bool isUp = msg == WM_KEYUP || msg == WM_SYSKEYUP;

            if (!IsModifierVk(vk))
            {
                if (isDown)
                {
                    if (_pressedVks.Add(vk))
                    {
                        var combo = BuildCombo(GetKeyName(vk));
                        if (_isRecording)
                        {
                            _isRecording = false;
                            HotkeyRecorded?.Invoke(combo);
                            return (IntPtr)1; // swallow only while actively recording a binding
                        }

                        if (!string.IsNullOrEmpty(combo))
                        {
                            _activeHoldCombos[GetKeyName(vk)] = combo;
                            HotkeyDown?.Invoke(combo);
                        }
                    }
                }
                else if (isUp)
                {
                    _pressedVks.Remove(vk);
                    var keyName = GetKeyName(vk);
                    if (_activeHoldCombos.Remove(keyName, out var activeCombo))
                    {
                        HotkeyUp?.Invoke(activeCombo);
                    }
                }
            }
        }

        return CallNextHookEx(_kbHook, nCode, wParam, lParam);
    }

    private IntPtr MouseHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            int msg = wParam.ToInt32();
            if (msg == WM_XBUTTONDOWN || msg == WM_XBUTTONUP)
            {
                var data = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
                uint xButton = (data.mouseData >> 16) & 0xFFFF;
                string? btnName = xButton switch
                {
                    XBUTTON1 => "MouseX1",
                    XBUTTON2 => "MouseX2",
                    _ => null
                };

                if (btnName is not null)
                {
                    if (msg == WM_XBUTTONDOWN)
                    {
                        var combo = BuildCombo(btnName);
                        if (_isRecording)
                        {
                            _isRecording = false;
                            HotkeyRecorded?.Invoke(combo);
                            return (IntPtr)1;
                        }
                        _activeHoldCombos[btnName] = combo;
                        HotkeyDown?.Invoke(combo);
                    }
                    else if (_activeHoldCombos.Remove(btnName, out var activeCombo))
                    {
                        HotkeyUp?.Invoke(activeCombo);
                    }
                }
            }
        }

        return CallNextHookEx(_mouseHook, nCode, wParam, lParam);
    }

    private static string BuildCombo(string keyName)
    {
        if (string.IsNullOrEmpty(keyName)) return string.Empty;

        var parts = new List<string>(4);
        if (IsPressed(Keys.ControlKey) || IsPressed(Keys.LControlKey) || IsPressed(Keys.RControlKey))
            parts.Add("Ctrl");
        if (IsPressed(Keys.Menu) || IsPressed(Keys.LMenu) || IsPressed(Keys.RMenu))
            parts.Add("Alt");
        if (IsPressed(Keys.ShiftKey) || IsPressed(Keys.LShiftKey) || IsPressed(Keys.RShiftKey))
            parts.Add("Shift");

        parts.Add(keyName);
        return string.Join("+", parts);
    }

    private static bool IsPressed(Keys key) => (GetAsyncKeyState((int)key) & 0x8000) != 0;

    private static bool IsModifierVk(int vk) => vk is
        (int)Keys.ControlKey or (int)Keys.LControlKey or (int)Keys.RControlKey or
        (int)Keys.Menu or (int)Keys.LMenu or (int)Keys.RMenu or
        (int)Keys.ShiftKey or (int)Keys.LShiftKey or (int)Keys.RShiftKey or
        (int)Keys.LWin or (int)Keys.RWin;

    public static string GetKeyName(int vk)
    {
        var key = (Keys)vk;
        if (key >= Keys.D0 && key <= Keys.D9) return ((char)('0' + (key - Keys.D0))).ToString();
        if (key >= Keys.A && key <= Keys.Z) return key.ToString();
        if (key >= Keys.F1 && key <= Keys.F24) return key.ToString();
        if (key >= Keys.NumPad0 && key <= Keys.NumPad9) return key.ToString();

        return key switch
        {
            Keys.Oemtilde => "`",
            Keys.OemMinus => "-",
            Keys.Oemplus => "=",
            Keys.OemOpenBrackets => "[",
            Keys.OemCloseBrackets => "]",
            Keys.OemPipe => "\\",
            Keys.OemSemicolon => ";",
            Keys.OemQuotes => "'",
            Keys.Oemcomma => ",",
            Keys.OemPeriod => ".",
            Keys.OemQuestion => "/",
            Keys.Space => "Space",
            Keys.Enter => "Enter",
            Keys.Escape => "Esc",
            Keys.Tab => "Tab",
            Keys.Back => "Backspace",
            Keys.Delete => "Delete",
            Keys.Insert => "Insert",
            Keys.Home => "Home",
            Keys.End => "End",
            Keys.PageUp => "PageUp",
            Keys.PageDown => "PageDown",
            Keys.Up => "Up",
            Keys.Down => "Down",
            Keys.Left => "Left",
            Keys.Right => "Right",
            Keys.Multiply => "Num*",
            Keys.Add => "Num+",
            Keys.Subtract => "Num-",
            Keys.Divide => "Num/",
            Keys.Decimal => "Num.",
            _ => key.ToString()
        };
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_kbHook != IntPtr.Zero)
        {
            UnhookWindowsHookEx(_kbHook);
            _kbHook = IntPtr.Zero;
        }
        if (_mouseHook != IntPtr.Zero)
        {
            UnhookWindowsHookEx(_mouseHook);
            _mouseHook = IntPtr.Zero;
        }
    }
}
