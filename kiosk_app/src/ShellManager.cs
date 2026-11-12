using System;
using System.Diagnostics;
using System.Security.Principal;
using System.Windows.Forms;
using Microsoft.Win32;

namespace EqmsKiosk
{
    /// <summary>
    /// Windows shell / logon integration.  While installed as the shell, Windows
    /// starts this EXE instead of explorer.exe, so the kiosk is the desktop the
    /// moment the machine boots.  Restoring puts explorer.exe back.
    /// </summary>
    internal static class ShellManager
    {
        private const string WinlogonKey = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Winlogon";
        private const string StateKey = @"SOFTWARE\EQMS\Kiosk";
        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string RunValue = "EQMSKiosk";

        public static bool IsAdministrator()
        {
            try
            {
                using (WindowsIdentity identity = WindowsIdentity.GetCurrent())
                {
                    return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
                }
            }
            catch
            {
                return false;
            }
        }

        /// <summary>Restarts this EXE elevated; returns false when UAC was cancelled.</summary>
        public static bool RelaunchElevated(string arguments)
        {
            try
            {
                ProcessStartInfo startInfo = new ProcessStartInfo(Application.ExecutablePath, arguments);
                startInfo.UseShellExecute = true;
                startInfo.Verb = "runas";
                Process.Start(startInfo);
                return true;
            }
            catch
            {
                return false;
            }
        }

        public static string CurrentShell()
        {
            try
            {
                using (RegistryKey key = Registry.LocalMachine.OpenSubKey(WinlogonKey, false))
                {
                    if (key == null)
                    {
                        return "";
                    }
                    object value = key.GetValue("Shell");
                    return value == null ? "" : value.ToString();
                }
            }
            catch
            {
                return "";
            }
        }

        public static bool IsInstalledAsShell()
        {
            string shell = CurrentShell();
            return shell.IndexOf(Application.ExecutablePath, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        public static void InstallAsShell()
        {
            using (RegistryKey winlogon = Registry.LocalMachine.OpenSubKey(WinlogonKey, true))
            {
                if (winlogon == null)
                {
                    throw new InvalidOperationException("Cannot open the Winlogon registry key.");
                }

                string previous = winlogon.GetValue("Shell") as string;
                using (RegistryKey state = Registry.LocalMachine.CreateSubKey(StateKey))
                {
                    if (state != null && !string.IsNullOrEmpty(previous))
                    {
                        state.SetValue("PreviousShell", previous, RegistryValueKind.String);
                    }
                }

                winlogon.SetValue("Shell", "\"" + Application.ExecutablePath + "\"", RegistryValueKind.String);
            }
        }

        public static void RestoreExplorerShell()
        {
            string previous = "explorer.exe";
            try
            {
                using (RegistryKey state = Registry.LocalMachine.OpenSubKey(StateKey, false))
                {
                    if (state != null)
                    {
                        object value = state.GetValue("PreviousShell");
                        if (value != null && value.ToString().Trim().Length > 0)
                        {
                            previous = value.ToString();
                        }
                    }
                }
            }
            catch
            {
                // keep explorer.exe
            }

            using (RegistryKey winlogon = Registry.LocalMachine.OpenSubKey(WinlogonKey, true))
            {
                if (winlogon == null)
                {
                    throw new InvalidOperationException("Cannot open the Winlogon registry key.");
                }
                winlogon.SetValue("Shell", previous, RegistryValueKind.String);
            }
        }

        public static void SetStartWithWindows(bool enabled)
        {
            using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKey, true))
            {
                if (key == null)
                {
                    throw new InvalidOperationException("Cannot open the Windows startup registry key.");
                }
                if (enabled)
                {
                    key.SetValue(RunValue, "\"" + Application.ExecutablePath + "\"", RegistryValueKind.String);
                }
                else if (key.GetValue(RunValue) != null)
                {
                    key.DeleteValue(RunValue, false);
                }
            }
        }

        public static bool StartsWithWindows()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKey, false))
                {
                    return key != null && key.GetValue(RunValue) != null;
                }
            }
            catch
            {
                return false;
            }
        }

        public static bool ExplorerRunning()
        {
            try
            {
                return Process.GetProcessesByName("explorer").Length > 0;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>Brings the taskbar/desktop back while the app is in service mode.</summary>
        public static void EnsureExplorerRunning()
        {
            if (ExplorerRunning())
            {
                return;
            }
            try
            {
                Process.Start("explorer.exe");
            }
            catch
            {
                // not fatal: the service panel still works without a desktop
            }
        }
    }
}
