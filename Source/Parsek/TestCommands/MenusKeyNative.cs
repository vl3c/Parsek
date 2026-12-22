using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Parsek.TestCommands
{
    /// <summary>
    /// The user32 calls behind <c>MenusKey op=press</c>: a posted WM_KEYDOWN / WM_KEYUP to KSP's
    /// own window. Posting needs no focus, so the press reaches the game whatever window is in
    /// front. Windows only: the imports bind lazily inside NoInlining cores, and every entry
    /// point checks <see cref="OwnProcessWindowFinder.IsWindowsHost"/> first, so a mono host never
    /// binds them. Never throws: a bind or call failure answers false.
    /// </summary>
    internal static class MenusKeyNative
    {
        internal const uint WmKeyDown = 0x0100;
        internal const uint WmKeyUp = 0x0101;
        private const uint MapVkVkToVsc = 0;

        /// <summary>The scan code of <paramref name="vk"/>, or 0 when it cannot be read.</summary>
        internal static uint ScanCodeFor(ushort vk)
        {
            if (!OwnProcessWindowFinder.IsWindowsHost()) return 0;
            try
            {
                return ScanCodeForCore(vk);
            }
            catch (Exception)
            {
                return 0;
            }
        }

        /// <summary>Posts one key message to <paramref name="hwnd"/>; false when it was not posted.</summary>
        internal static bool PostKey(IntPtr hwnd, ushort vk, uint scanCode, bool keyUp)
        {
            if (hwnd == IntPtr.Zero || !OwnProcessWindowFinder.IsWindowsHost()) return false;
            try
            {
                return PostKeyCore(hwnd, vk, scanCode, keyUp);
            }
            catch (Exception)
            {
                return false;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static uint ScanCodeForCore(ushort vk) => MapVirtualKey(vk, MapVkVkToVsc);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool PostKeyCore(IntPtr hwnd, ushort vk, uint scanCode, bool keyUp)
        {
            uint lParam = TestCommandMenusKey.BuildKeyLParam(scanCode, keyUp);
            return PostMessage(hwnd, keyUp ? WmKeyUp : WmKeyDown, new IntPtr(vk),
                new IntPtr(unchecked((int)lParam)));
        }

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern uint MapVirtualKey(uint code, uint mapType);
    }
}
