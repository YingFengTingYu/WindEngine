using System.Diagnostics;

namespace WindEngine.Hosts.SDL3.Notifications
{
    internal static class NotificationProcess
    {
        internal static bool Run(string file, string[] args, out string output)
        {
            var start = new ProcessStartInfo(file) { UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true };
            foreach (var arg in args)
            {
                start.ArgumentList.Add(arg);
            }

            using var process = Process.Start(start);
            var read = process.StandardOutput.ReadToEndAsync();
            if (!process.WaitForExit(5000))
            {
                process.Kill();
                output = "";
                return false;
            }
            output = read.GetAwaiter().GetResult();
            return process.ExitCode == 0;
        }
    }
}
