using System;
using System.IO;
using System.Runtime.InteropServices;

namespace WindEngine.Platforms.Switch.Homebrew
{
    // Horizon rename cannot overwrite a file. Keep the previous save under a
    // reserved suffix until promotion succeeds; recover interrupted commits
    // before loading any game data. This is recoverable, not POSIX-atomic.
    internal sealed class SwitchSaveCommit
    {
        internal const string BackupSuffix = ".libnx-save-backup";
        private readonly object gate = new object();
        [DllImport("__Internal", EntryPoint = "SystemNative_Rename", SetLastError = true)]
        private static extern int Rename([MarshalAs(UnmanagedType.LPUTF8Str)] string source, [MarshalAs(UnmanagedType.LPUTF8Str)] string target);
        internal void Commit(string temporaryPath, string destinationPath)
        {
            lock (gate)
            {
                if (!File.Exists(temporaryPath))
                {
                    throw new FileNotFoundException("The staged save is missing.", temporaryPath);
                }

                RecoverFile(destinationPath);
                string backupPath = destinationPath + BackupSuffix;
                bool backedUp = File.Exists(destinationPath);
                if (backedUp)
                {
                    RenameNoReplace(destinationPath, backupPath);
                }

                try
                {
                    RenameNoReplace(temporaryPath, destinationPath);
                }
                catch
                {
                    if (backedUp && !File.Exists(destinationPath))
                    {
                        RenameNoReplace(backupPath, destinationPath);
                    }

                    throw;
                }

                if (backedUp)
                {
                    // The new destination is already committed. A remaining
                    // backup can be removed by recovery on the next startup.
                    try
                    {
                        File.Delete(backupPath);
                    }
                    catch (IOException)
                    {
                    }
                    catch (UnauthorizedAccessException)
                    {
                    }
                }
            }
        }

        internal void RecoverFile(string destinationPath)
        {
            string backup = destinationPath + BackupSuffix;
            if (!File.Exists(backup))
            {
                return;
            }

            if (File.Exists(destinationPath))
            {
                File.Delete(backup);
            }
            else
            {
                RenameNoReplace(backup, destinationPath);
            }
        }

        internal void RenameNoReplace(string source, string target)
        {
            if (Rename(source, target) != 0)
            {
                throw new IOException($"libnx rename failed with errno {Marshal.GetLastPInvokeError()}.");
            }
        }
    }
}
