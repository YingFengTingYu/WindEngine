# Test-only Windows driver for the pinned shadPS4 SDL window.
# Post to this process's window only. Never send global keyboard or mouse input.
if (!('PS4HostTest.Driver' -as [type])) {
    Add-Type -TypeDefinition @'
using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace PS4HostTest
{
    public static class Driver
    {
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, out int pid);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr h, StringBuilder name, int max);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint MapVirtualKey(uint key, uint type);

        private static void Post(Process emulator, uint message, int w, int l)
        {
            emulator.Refresh();
            var window = emulator.MainWindowHandle;
            var name = new StringBuilder(128);
            if (window == IntPtr.Zero || GetWindowThreadProcessId(window, out int owner) == 0 ||
                owner != emulator.Id || GetClassName(window, name, name.Capacity) < 1 ||
                !name.ToString().StartsWith("SDL", StringComparison.Ordinal) || emulator.HasExited)
                throw new InvalidOperationException("Expected the test process's SDL window, got " + name);
            if (!PostMessage(window, message, (IntPtr)w, (IntPtr)l))
                throw new InvalidOperationException("SDL window did not accept the test input");
        }

        public static void Key(Process emulator, int key, bool down)
        {
            int scan = (int)MapVirtualKey((uint)key, 0) << 16;
            Post(emulator, down ? 0x100u : 0x101u, key, scan | (down ? 1 : unchecked((int)0xc0000001)));
        }

        public static void Pointer(Process emulator)
        {
            Post(emulator, 0x200, 0, (32 << 16) | 24);
            Post(emulator, 0x200, 0, (48 << 16) | 72);
            Post(emulator, 0x201, 1, (48 << 16) | 72);
            Post(emulator, 0x202, 0, (48 << 16) | 72);
            Post(emulator, 0x20a, 120 << 16, 0);
        }

        public static void Wait(Process emulator, string directory, string marker)
        {
            string path = Path.Combine(directory, "user", "log", "shad_log.txt");
            var timer = Stopwatch.StartNew();
            while (!emulator.HasExited && timer.ElapsedMilliseconds < 18000) {
                if (File.Exists(path)) {
                    using var log = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                    using var reader = new StreamReader(log);
                    if (reader.ReadToEnd().Contains("[stdout] " + marker)) return;
                }
                Thread.Sleep(25);
            }
            throw new TimeoutException("No guest marker " + marker);
        }
    }
}
'@
}

$multiDriver = @{
    InputBindings = 'cross:1 = n','circle:2 = b','square:3 = v','triangle:4 = c',
        'touchpad_center:1 = space','touchpad_left:3 = l'
    ProcessStarted = {
        param($app,$directory)
        [PS4HostTest.Driver]::Wait($app,$directory,'MULTI WAIT attach')
        [PS4HostTest.Driver]::Key($app,0x74,$true)  # F5 adds the next virtual user.
        [PS4HostTest.Driver]::Key($app,0x74,$false)
        [PS4HostTest.Driver]::Wait($app,$directory,'MULTI WAIT full')
        foreach ($i in 1,2) {
            [PS4HostTest.Driver]::Key($app,0x74,$true)
            [PS4HostTest.Driver]::Key($app,0x74,$false)
            Start-Sleep -Milliseconds 100
        }
        [PS4HostTest.Driver]::Wait($app,$directory,'MULTI WAIT press')
        foreach ($key in 78,66,86,67,32,76) { [PS4HostTest.Driver]::Key($app,$key,$true) }
        [PS4HostTest.Driver]::Wait($app,$directory,'MULTI WAIT release')
        foreach ($key in 78,66,86,67,32,76) { [PS4HostTest.Driver]::Key($app,$key,$false) }
        [PS4HostTest.Driver]::Wait($app,$directory,'MULTI WAIT detach')
        foreach ($i in 1,2,3) {
            [PS4HostTest.Driver]::Key($app,0x73,$true)  # F4 removes the last virtual user.
            [PS4HostTest.Driver]::Key($app,0x73,$false)
            if ($i -lt 3) { Start-Sleep -Milliseconds 100 }
        }
    }
}

$hidDriver = @{
    Keyboard = $true
    ProcessStarted = {
        param($app,$directory)
        [PS4HostTest.Driver]::Wait($app,$directory,'HID WAIT press')
        foreach ($key in 78,66) { [PS4HostTest.Driver]::Key($app,$key,$true) }
        [PS4HostTest.Driver]::Wait($app,$directory,'HID WAIT release')
        foreach ($key in 78,66) { [PS4HostTest.Driver]::Key($app,$key,$false) }
    }
}

$pointerDriver = @{
    Mouse = $true
    GameArguments = 'mouse'
    ProcessStarted = {
        param($app,$directory)
        [PS4HostTest.Driver]::Wait($app,$directory,'HID WAIT press')
        # SDL ignores posted wheel messages in raw mode. Toggle the emulator's
        # mouse-as-stick mode on and off to release the relative mouse capture.
        foreach ($i in 1,2) {
            [PS4HostTest.Driver]::Key($app,0x76,$true)
            [PS4HostTest.Driver]::Key($app,0x76,$false)
            Start-Sleep -Milliseconds 150
        }
        [PS4HostTest.Driver]::Pointer($app)
    }
}

$imeDriver = @{
    ProcessStarted = {
        param($app,$directory)
        [PS4HostTest.Driver]::Wait($app,$directory,'IME WAIT edit')
        Start-Sleep -Milliseconds 450
        foreach ($key in 78,79) {
            [PS4HostTest.Driver]::Key($app,$key,$true)
            Start-Sleep -Milliseconds 130
            [PS4HostTest.Driver]::Key($app,$key,$false)
            Start-Sleep -Milliseconds 180
        }
        [PS4HostTest.Driver]::Wait($app,$directory,'IME WAIT reopen')
        [PS4HostTest.Driver]::Key($app,13,$true)
        Start-Sleep -Milliseconds 120
        [PS4HostTest.Driver]::Key($app,13,$false)
        [PS4HostTest.Driver]::Wait($app,$directory,'IME WAIT cancel')
        Start-Sleep -Milliseconds 450
        [PS4HostTest.Driver]::Key($app,66,$true)
        Start-Sleep -Milliseconds 130
        [PS4HostTest.Driver]::Key($app,66,$false)
    }
}
