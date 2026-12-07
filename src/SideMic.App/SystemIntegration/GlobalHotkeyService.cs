using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace SideMic.App.SystemIntegration;

public sealed class GlobalHotkeyService : IDisposable
{
    private const int WH_KEYBOARD_LL = 13;
    private const int WM_KEYDOWN = 0x0100;
    private const int WM_KEYUP = 0x0101;
    private const int WM_SYSKEYDOWN = 0x0104;
    private const int WM_SYSKEYUP = 0x0105;
    private const int WM_INPUT = 0x00FF;

    private const uint RIDEV_REMOVE = 0x00000001;
    private const uint RIDEV_INPUTSINK = 0x00000100;
    private const uint RID_INPUT = 0x10000003;
    private const uint WM_APP_SYNC_MOUSE = 0x8001;
    private const int RawInputBufferBytes = 256;
    private const uint RIM_TYPEMOUSE = 0;
    private const ushort RI_MOUSE_MIDDLE_BUTTON_DOWN = 0x0010;
    private const ushort RI_MOUSE_MIDDLE_BUTTON_UP = 0x0020;
    private const ushort RI_MOUSE_BUTTON_4_DOWN = 0x0040;
    private const ushort RI_MOUSE_BUTTON_4_UP = 0x0080;
    private const ushort RI_MOUSE_BUTTON_5_DOWN = 0x0100;
    private const ushort RI_MOUSE_BUTTON_5_UP = 0x0200;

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
    private struct RAWINPUTDEVICE
    {
        public ushort usUsagePage;
        public ushort usUsage;
        public uint dwFlags;
        public IntPtr hwndTarget;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RAWINPUTHEADER
    {
        public uint dwType;
        public uint dwSize;
        public IntPtr hDevice;
        public IntPtr wParam;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct RAWMOUSE
    {
        [FieldOffset(0)] public ushort usFlags;
        [FieldOffset(4)] public uint ulButtons;
        [FieldOffset(4)] public ushort usButtonFlags;
        [FieldOffset(6)] public ushort usButtonData;
        [FieldOffset(8)] public uint ulRawButtons;
        [FieldOffset(12)] public int lLastX;
        [FieldOffset(16)] public int lLastY;
        [FieldOffset(20)] public uint ulExtraInformation;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RAWINPUT_MOUSE
    {
        public RAWINPUTHEADER header;
        public RAWMOUSE mouse;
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

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterRawInputDevices(RAWINPUTDEVICE[] pRawInputDevices, uint uiNumDevices, uint cbSize);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint GetRawInputData(IntPtr hRawInput, uint uiCommand, IntPtr pData, ref uint pcbSize, uint cbSizeHeader);

    [DllImport("user32.dll")]
    private static extern bool PostThreadMessage(uint idThread, uint Msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    private const uint WM_QUIT = 0x0012;

    internal static readonly uint RawInputHeaderSize = (uint)Marshal.SizeOf<RAWINPUTHEADER>();
    internal static readonly int RawInputMouseSize = Marshal.SizeOf<RAWINPUT_MOUSE>();
    internal static readonly int MouseButtonFlagsOffset =
        Marshal.OffsetOf<RAWINPUT_MOUSE>(nameof(RAWINPUT_MOUSE.mouse)).ToInt32() +
        Marshal.OffsetOf<RAWMOUSE>(nameof(RAWMOUSE.usButtonFlags)).ToInt32();

    // Keep delegate as an instance field so GC never collects it
    private readonly HookProc _kbProc;
    private IntPtr _kbHook = IntPtr.Zero;
    private Thread? _hookThread;
    private uint _hookThreadId;
    private RawMouseWindow? _rawMouseWindow;
    private IntPtr _rawMouseHwnd;
    private IntPtr _rawInputBuf;
    private readonly ManualResetEventSlim _startedEvent = new(false);

    private readonly object _stateLock = new();
    private readonly HashSet<int> _pressedVks = [];
    private readonly Dictionary<string, string> _activeHoldCombos = new(StringComparer.OrdinalIgnoreCase);
    private volatile bool _mouseCaptureEnabled;
    private volatile bool _isRecording;
    private volatile bool _disposed;

    internal bool ShouldCaptureMouse => _mouseCaptureEnabled || _isRecording;
    public bool IsMouseCaptureEnabled => _mouseCaptureEnabled;

    public event Action<string>? HotkeyDown;
    public event Action<string>? HotkeyUp;
    public event Action<string>? HotkeyRecorded;

    public GlobalHotkeyService()
    {
        _kbProc = KeyboardHookCallback;
    }

    public void Install()
    {
        if (_hookThread is not null || _disposed) return;

        _hookThread = new Thread(HookThreadMain)
        {
            Name = "SideMic.HotkeyPump",
            IsBackground = true
        };
        _hookThread.SetApartmentState(ApartmentState.STA);
        _hookThread.Start();
        _startedEvent.Wait(2000);
    }

    private void HookThreadMain()
    {
        _hookThreadId = GetCurrentThreadId();

        using var curProc = Process.GetCurrentProcess();
        using var curMod = curProc.MainModule;
        IntPtr hMod = GetModuleHandle(curMod?.ModuleName);
        _kbHook = SetWindowsHookEx(WH_KEYBOARD_LL, _kbProc, hMod, 0);

        _rawInputBuf = Marshal.AllocHGlobal(RawInputBufferBytes);
        try
        {
            _rawMouseWindow = new RawMouseWindow(this);
            _startedEvent.Set();

            Application.Run();
        }
        finally
        {
            Volatile.Write(ref _rawMouseHwnd, IntPtr.Zero);
            _rawMouseWindow?.Unregister();
            _rawMouseWindow?.DestroyHandle();
            _rawMouseWindow = null;

            if (_kbHook != IntPtr.Zero)
            {
                UnhookWindowsHookEx(_kbHook);
                _kbHook = IntPtr.Zero;
            }

            if (_rawInputBuf != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(_rawInputBuf);
                _rawInputBuf = IntPtr.Zero;
            }
        }
    }

    public static bool IsMouseHotkey(string? hotkey)
    {
        if (string.IsNullOrWhiteSpace(hotkey)) return false;
        var k = hotkey.Trim();
        int plus = k.LastIndexOf('+');
        if (plus >= 0) k = k[(plus + 1)..].Trim();
        return string.Equals(k, "MouseMiddle", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(k, "MouseX1", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(k, "MouseX2", StringComparison.OrdinalIgnoreCase);
    }

    public void SetMouseCaptureEnabled(bool enabled)
    {
        _mouseCaptureEnabled = enabled;
        RequestSyncMouseRegistration();
    }

    public void StartRecording()
    {
        _isRecording = true;
        RequestSyncMouseRegistration();
    }

    public void CancelRecording()
    {
        _isRecording = false;
        RequestSyncMouseRegistration();
    }

    private void RequestSyncMouseRegistration()
    {
        var hwnd = Volatile.Read(ref _rawMouseHwnd);
        if (hwnd != IntPtr.Zero && !_disposed)
        {
            PostMessage(hwnd, WM_APP_SYNC_MOUSE, IntPtr.Zero, IntPtr.Zero);
        }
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
                    bool added;
                    lock (_stateLock)
                    {
                        added = _pressedVks.Add(vk);
                    }
                    if (added)
                    {
                        var combo = BuildCombo(GetKeyName(vk));
                        if (_isRecording)
                        {
                            _isRecording = false;
                            RequestSyncMouseRegistration();
                            DispatchAsync(HotkeyRecorded, combo);
                            return (IntPtr)1; // swallow only while recording
                        }

                        if (!string.IsNullOrEmpty(combo))
                        {
                            lock (_stateLock)
                            {
                                _activeHoldCombos[GetKeyName(vk)] = combo;
                            }
                            DispatchAsync(HotkeyDown, combo);
                        }
                    }
                }
                else if (isUp)
                {
                    var keyName = GetKeyName(vk);
                    string? activeCombo;
                    lock (_stateLock)
                    {
                        _pressedVks.Remove(vk);
                        _activeHoldCombos.Remove(keyName, out activeCombo);
                    }
                    if (activeCombo is not null)
                    {
                        DispatchAsync(HotkeyUp, activeCombo);
                    }
                }
            }
        }

        return CallNextHookEx(_kbHook, nCode, wParam, lParam);
    }

    private void HandleRawMouseInput(IntPtr hRawInput)
    {
        IntPtr buf = _rawInputBuf;
        if (buf == IntPtr.Zero) return;

        uint size = RawInputBufferBytes;
        uint copied = GetRawInputData(hRawInput, RID_INPUT, buf, ref size, RawInputHeaderSize);
        if (copied == unchecked((uint)-1) || copied < RawInputMouseSize)
            return;

        uint dwType = (uint)Marshal.ReadInt32(buf, 0);
        if (dwType != RIM_TYPEMOUSE)
            return;

        ushort flags = (ushort)Marshal.ReadInt16(buf, MouseButtonFlagsOffset);

        // Ignore pure mouse motion and standard left/right clicks completely
        const ushort supportedMouseFlags =
            RI_MOUSE_MIDDLE_BUTTON_DOWN | RI_MOUSE_MIDDLE_BUTTON_UP |
            RI_MOUSE_BUTTON_4_DOWN | RI_MOUSE_BUTTON_4_UP |
            RI_MOUSE_BUTTON_5_DOWN | RI_MOUSE_BUTTON_5_UP;
        if ((flags & supportedMouseFlags) == 0)
            return;

        if ((flags & RI_MOUSE_MIDDLE_BUTTON_DOWN) != 0) HandleMouseXButton("MouseMiddle", true);
        if ((flags & RI_MOUSE_MIDDLE_BUTTON_UP) != 0) HandleMouseXButton("MouseMiddle", false);
        if ((flags & RI_MOUSE_BUTTON_4_DOWN) != 0) HandleMouseXButton("MouseX1", true);
        if ((flags & RI_MOUSE_BUTTON_4_UP) != 0) HandleMouseXButton("MouseX1", false);
        if ((flags & RI_MOUSE_BUTTON_5_DOWN) != 0) HandleMouseXButton("MouseX2", true);
        if ((flags & RI_MOUSE_BUTTON_5_UP) != 0) HandleMouseXButton("MouseX2", false);
    }

    private void HandleMouseXButton(string btnName, bool isDown)
    {
        if (isDown)
        {
            var combo = BuildCombo(btnName);
            if (_isRecording)
            {
                _isRecording = false;
                RequestSyncMouseRegistration();
                DispatchAsync(HotkeyRecorded, combo);
                return;
            }
            lock (_stateLock)
            {
                _activeHoldCombos[btnName] = combo;
            }
            DispatchAsync(HotkeyDown, combo);
        }
        else
        {
            string? activeCombo;
            lock (_stateLock)
            {
                _activeHoldCombos.Remove(btnName, out activeCombo);
            }
            if (activeCombo is not null)
            {
                DispatchAsync(HotkeyUp, activeCombo);
            }
        }
    }

    private static void DispatchAsync(Action<string>? handler, string combo)
    {
        if (handler is null || string.IsNullOrEmpty(combo)) return;
        ThreadPool.QueueUserWorkItem(_ =>
        {
            try { handler(combo); } catch { }
        });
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

    public bool IsKeyNamePhysicallyDown(string keyName)
    {
        int vk = TryParseVkFromKeyName(keyName);
        if (vk <= 0) return true; // Unknown key: avoid false release
        return (GetAsyncKeyState(vk) & 0x8000) != 0;
    }

    public void ClearStalePressedKeys()
    {
        lock (_stateLock)
        {
            _pressedVks.RemoveWhere(vk => (GetAsyncKeyState(vk) & 0x8000) == 0);
            var staleCombos = _activeHoldCombos
                .Where(kv => !IsKeyNamePhysicallyDown(kv.Key))
                .Select(kv => kv.Key)
                .ToList();
            foreach (var k in staleCombos)
            {
                _activeHoldCombos.Remove(k);
            }
        }
    }

    internal static int TryParseVkFromKeyName(string? keyName)
    {
        if (string.IsNullOrWhiteSpace(keyName)) return 0;
        var k = keyName.Trim();
        int plus = k.LastIndexOf('+');
        if (plus >= 0) k = k[(plus + 1)..].Trim();

        if (string.Equals(k, "MouseMiddle", StringComparison.OrdinalIgnoreCase)) return 0x04;
        if (string.Equals(k, "MouseX1", StringComparison.OrdinalIgnoreCase)) return 0x05;
        if (string.Equals(k, "MouseX2", StringComparison.OrdinalIgnoreCase)) return 0x06;
        if (k.Length == 1 && k[0] >= '0' && k[0] <= '9') return (int)Keys.D0 + (k[0] - '0');

        int mapped = k switch
        {
            "`" => (int)Keys.Oemtilde,
            "-" => (int)Keys.OemMinus,
            "=" => (int)Keys.Oemplus,
            "[" => (int)Keys.OemOpenBrackets,
            "]" => (int)Keys.OemCloseBrackets,
            "\\" => (int)Keys.OemPipe,
            ";" => (int)Keys.OemSemicolon,
            "'" => (int)Keys.OemQuotes,
            "," => (int)Keys.Oemcomma,
            "." => (int)Keys.OemPeriod,
            "/" => (int)Keys.OemQuestion,
            "Space" => (int)Keys.Space,
            "Enter" => (int)Keys.Enter,
            "Esc" => (int)Keys.Escape,
            "Tab" => (int)Keys.Tab,
            "Backspace" => (int)Keys.Back,
            "Delete" => (int)Keys.Delete,
            "Insert" => (int)Keys.Insert,
            "Home" => (int)Keys.Home,
            "End" => (int)Keys.End,
            "PageUp" => (int)Keys.PageUp,
            "PageDown" => (int)Keys.PageDown,
            "Up" => (int)Keys.Up,
            "Down" => (int)Keys.Down,
            "Left" => (int)Keys.Left,
            "Right" => (int)Keys.Right,
            "Num*" => (int)Keys.Multiply,
            "Num+" => (int)Keys.Add,
            "Num-" => (int)Keys.Subtract,
            "Num/" => (int)Keys.Divide,
            "Num." => (int)Keys.Decimal,
            _ => 0
        };
        if (mapped != 0) return mapped;
        return Enum.TryParse<Keys>(k, ignoreCase: true, out var parsed) ? (int)parsed : 0;
    }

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
        if (_hookThreadId != 0)
        {
            PostThreadMessage(_hookThreadId, WM_QUIT, IntPtr.Zero, IntPtr.Zero);
        }
        _hookThread?.Join(1000);
        _startedEvent.Dispose();
    }

    private sealed class RawMouseWindow : NativeWindow
    {
        private static readonly IntPtr HwndMessage = new(-3);
        private readonly GlobalHotkeyService _owner;
        private bool _registered;

        public RawMouseWindow(GlobalHotkeyService owner)
        {
            _owner = owner;
            var cp = new CreateParams
            {
                Caption = "SideMicRawMouseSink",
                Parent = HwndMessage
            };
            CreateHandle(cp);
            Volatile.Write(ref _owner._rawMouseHwnd, Handle);
            SyncRegistration();
        }

        public void SyncRegistration()
        {
            bool want = _owner.ShouldCaptureMouse;
            if (want == _registered) return;

            var rid = new[]
            {
                new RAWINPUTDEVICE
                {
                    usUsagePage = 0x01,
                    usUsage = 0x02,
                    dwFlags = want ? RIDEV_INPUTSINK : RIDEV_REMOVE,
                    hwndTarget = want ? Handle : IntPtr.Zero
                }
            };
            bool ok = RegisterRawInputDevices(rid, (uint)rid.Length, (uint)Marshal.SizeOf<RAWINPUTDEVICE>());
            if (ok || !want)
            {
                _registered = want;
            }
        }

        public void Unregister()
        {
            if (!_registered) return;
            var rid = new[]
            {
                new RAWINPUTDEVICE
                {
                    usUsagePage = 0x01,
                    usUsage = 0x02,
                    dwFlags = RIDEV_REMOVE,
                    hwndTarget = IntPtr.Zero
                }
            };
            RegisterRawInputDevices(rid, (uint)rid.Length, (uint)Marshal.SizeOf<RAWINPUTDEVICE>());
            _registered = false;
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_INPUT)
            {
                _owner.HandleRawMouseInput(m.LParam);
            }
            else if (m.Msg == WM_APP_SYNC_MOUSE)
            {
                SyncRegistration();
                return;
            }
            base.WndProc(ref m);
        }
    }
}
