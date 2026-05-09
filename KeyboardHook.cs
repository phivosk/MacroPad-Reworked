using System;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using RSoft.MacroPad.BLL.Infrasturture.Model;

namespace MacroPad_Reworked
{
    public delegate bool KeyboardHookEventHandler(KeyInfo keyInfo);

    public sealed class KeyInfo
    {
        public KeyInfo(VirtualKey key, int scanCode, bool isKeyPress)
        {
            Key = key;
            ScanCode = scanCode;
            IsKeyPress = isKeyPress;
        }

        public VirtualKey Key { get; }
        public int ScanCode { get; }
        public bool IsKeyPress { get; }
    }

    public sealed class KeyboardHook : IDisposable
    {
        private const int WhKeyboardLl = 13;
        private const int WmKeyDown = 0x0100;
        private const int WmKeyUp = 0x0101;
        private const int WmSysKeyDown = 0x0104;
        private const int WmSysKeyUp = 0x0105;

        private readonly LowLevelKeyboardProc _proc;
        private IntPtr _hookId;

        public KeyboardHook()
        {
            _proc = HookCallback;
            _hookId = SetHook(_proc);
        }

        public event KeyboardHookEventHandler? OnKeyPressRelease;

        public void Dispose()
        {
            if (_hookId != IntPtr.Zero)
            {
                UnhookWindowsHookEx(_hookId);
                _hookId = IntPtr.Zero;
            }

            GC.SuppressFinalize(this);
        }

        private IntPtr SetHook(LowLevelKeyboardProc proc)
        {
            using var process = Process.GetCurrentProcess();
            using var module = process.MainModule;
            return SetWindowsHookEx(WhKeyboardLl, proc, GetModuleHandle(module?.ModuleName), 0);
        }

        private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0)
            {
                var data = Marshal.PtrToStructure<KbdLlHookStruct>(lParam);
                var isPress = wParam == (IntPtr)WmKeyDown || wParam == (IntPtr)WmSysKeyDown;
                var isRelease = wParam == (IntPtr)WmKeyUp || wParam == (IntPtr)WmSysKeyUp;

                if (isPress || isRelease)
                {
                    var info = new KeyInfo((VirtualKey)data.VkCode, (int)data.ScanCode, isPress);
                    var allow = true;

                    var handlers = OnKeyPressRelease;
                    if (handlers != null)
                    {
                        foreach (KeyboardHookEventHandler handler in handlers.GetInvocationList())
                        {
                            allow &= handler(info);
                        }
                    }

                    if (!allow)
                    {
                        return (IntPtr)1;
                    }
                }
            }

            return CallNextHookEx(_hookId, nCode, wParam, lParam);
        }

        private delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential)]
        private struct KbdLlHookStruct
        {
            public uint VkCode;
            public uint ScanCode;
            public uint Flags;
            public uint Time;
            public IntPtr ExtraInfo;
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool UnhookWindowsHookEx(IntPtr hhk);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern IntPtr GetModuleHandle(string? lpModuleName);
    }
}