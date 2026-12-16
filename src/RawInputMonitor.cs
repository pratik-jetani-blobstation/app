using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace WorklogDesktop
{
    public sealed class RawInputMonitor : NativeWindow, IDisposable
    {
        private const int WM_INPUT = 0x00FF;
        private const int RID_INPUT = 0x10000003;
        private const int RIM_TYPEMOUSE = 0;
        private const int RIM_TYPEKEYBOARD = 1;
        private const int RIDEV_INPUTSINK = 0x00000100;
        private const ushort RI_MOUSE_LEFT_BUTTON_DOWN = 0x0001;
        private const ushort RI_MOUSE_RIGHT_BUTTON_DOWN = 0x0004;
        private const ushort RI_MOUSE_MIDDLE_BUTTON_DOWN = 0x0010;
        private const ushort RI_MOUSE_WHEEL = 0x0400;
        private const ushort RI_MOUSE_HWHEEL = 0x0800;
        private const int WM_KEYDOWN = 0x0100;
        private const int WM_SYSKEYDOWN = 0x0104;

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

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool RegisterRawInputDevices(RAWINPUTDEVICE[] pRawInputDevices, uint uiNumDevices, uint cbSize);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern uint GetRawInputData(IntPtr hRawInput, uint uiCommand, IntPtr pData, ref uint pcbSize, uint cbSizeHeader);

        private readonly Action<int, int, int, int, int> _onActivity;
        private bool _registered;
        private bool _disposed;

        public RawInputMonitor(Action<int, int, int, int, int> onActivity)
        {
            _onActivity = onActivity;
            CreateParams cp = new CreateParams();
            cp.Caption = "WorklogRawInputSink";
            cp.Parent = new IntPtr(-3); // HWND_MESSAGE
            CreateHandle(cp);

            RAWINPUTDEVICE[] devices = new RAWINPUTDEVICE[2];
            devices[0].usUsagePage = 0x01; // Generic Desktop
            devices[0].usUsage = 0x02;     // Mouse
            devices[0].dwFlags = RIDEV_INPUTSINK;
            devices[0].hwndTarget = Handle;

            devices[1].usUsagePage = 0x01; // Generic Desktop
            devices[1].usUsage = 0x06;     // Keyboard
            devices[1].dwFlags = RIDEV_INPUTSINK;
            devices[1].hwndTarget = Handle;

            _registered = RegisterRawInputDevices(devices, (uint)devices.Length, (uint)Marshal.SizeOf(typeof(RAWINPUTDEVICE)));
        }

        public bool IsActive { get { return _registered && !_disposed; } }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_INPUT && !_disposed && _onActivity != null)
            {
                try { ProcessRawInput(m.LParam); }
                catch { }
            }
            base.WndProc(ref m);
        }

        private void ProcessRawInput(IntPtr hRawInput)
        {
            uint headerSize = (uint)Marshal.SizeOf(typeof(RAWINPUTHEADER));
            uint dwSize = 0;
            GetRawInputData(hRawInput, RID_INPUT, IntPtr.Zero, ref dwSize, headerSize);
            if (dwSize == 0 || dwSize > 4096) return;

            IntPtr buf = Marshal.AllocHGlobal((int)dwSize);
            try
            {
                if (GetRawInputData(hRawInput, RID_INPUT, buf, ref dwSize, headerSize) != dwSize) return;
                uint dwType = (uint)Marshal.ReadInt32(buf, 0);
                int offset = (int)headerSize;

                if (dwType == RIM_TYPEMOUSE && dwSize >= offset + 8)
                {
                    // RAWMOUSE: usFlags(2), padding(2), ulButtons(4) -> usButtonFlags is low 16 bits at offset+4
                    ushort btnFlags = unchecked((ushort)Marshal.ReadInt16(buf, offset + 4));
                    int l = (btnFlags & RI_MOUSE_LEFT_BUTTON_DOWN) != 0 ? 1 : 0;
                    int r = (btnFlags & RI_MOUSE_RIGHT_BUTTON_DOWN) != 0 ? 1 : 0;
                    int mid = (btnFlags & RI_MOUSE_MIDDLE_BUTTON_DOWN) != 0 ? 1 : 0;
                    int scr = ((btnFlags & RI_MOUSE_WHEEL) != 0 || (btnFlags & RI_MOUSE_HWHEEL) != 0) ? 1 : 0;
                    if (l + r + mid + scr > 0) _onActivity(l, r, mid, scr, 0);
                }
                else if (dwType == RIM_TYPEKEYBOARD && dwSize >= offset + 12)
                {
                    // RAWKEYBOARD: MakeCode(2), Flags(2), Reserved(2), VKey(2), Message(4 at offset+8)
                    int msg = Marshal.ReadInt32(buf, offset + 8);
                    if (msg == WM_KEYDOWN || msg == WM_SYSKEYDOWN) _onActivity(0, 0, 0, 0, 1);
                }
            }
            finally
            {
                Marshal.FreeHGlobal(buf);
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            try { if (Handle != IntPtr.Zero) DestroyHandle(); } catch { }
        }
    }
}
