using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace CamTune
{
    public sealed class HotkeyManager : IDisposable
    {
        private const int WmHotkey = 0x0312;
        private const uint ModAlt = 0x0001;
        private const uint ModControl = 0x0002;
        private const uint ModNoRepeat = 0x4000;

        private const uint VkN = 0x4E;

        public const int HotkeyToggleShow = 2001;

        private HwndSource? _source;
        private IntPtr _hwnd;
        private readonly List<int> _registered = new List<int>();
        private bool _disposed;

        public event Action<int>? HotkeyPressed;

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        public void Attach(Window window)
        {
            var helper = new WindowInteropHelper(window);
            _hwnd = helper.EnsureHandle();
            _source = HwndSource.FromHwnd(_hwnd);
            _source?.AddHook(WndProc);
        }

        public List<string> SetEnabled(bool enabled)
        {
            var failed = new List<string>();
            UnregisterAll();
            if (!enabled || _hwnd == IntPtr.Zero) return failed;

            uint mods = ModControl | ModAlt | ModNoRepeat;
            if (!TryRegister(HotkeyToggleShow, mods, VkN)) failed.Add("Ctrl+Alt+N");
            return failed;
        }

        private bool TryRegister(int id, uint mods, uint vk)
        {
            if (RegisterHotKey(_hwnd, id, mods, vk))
            {
                _registered.Add(id);
                return true;
            }
            return false;
        }

        private void UnregisterAll()
        {
            if (_hwnd == IntPtr.Zero) return;
            foreach (int id in _registered)
            {
                try { UnregisterHotKey(_hwnd, id); } catch { }
            }
            _registered.Clear();
        }

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == WmHotkey)
            {
                HotkeyPressed?.Invoke(wParam.ToInt32());
                handled = true;
            }
            return IntPtr.Zero;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            UnregisterAll();
            _source?.RemoveHook(WndProc);
            _source = null;
        }
    }
}
