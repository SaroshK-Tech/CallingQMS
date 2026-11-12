using System;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;

namespace EqmsKiosk
{
    /// <summary>
    /// Settings for the standalone kiosk dispenser, stored next to the EXE in
    /// <c>kiosk_app.ini</c>.  Resolved against the executable (not the working
    /// directory) because the app may be started as the Windows shell, where the
    /// current directory is C:\Windows\System32.
    /// </summary>
    internal sealed class KioskConfig
    {
        public string ServerUrl = "http://localhost:8000";
        public string PrinterName = "";
        public int PaperWidthMm = 80;
        public string PrintMode = "Auto";          // Auto | Gdi | EscPos
        public bool PrintLogo = true;
        public int SecretTapCount = 5;
        public int SecretTapWindowMs = 3000;
        public string SecretPin = "2468";
        public bool RequirePin = true;
        public bool TopMost = true;
        public int PollSeconds = 30;

        public static string AppDir
        {
            get { return Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location); }
        }

        public static string ConfigPath
        {
            get { return Path.Combine(AppDir, "kiosk_app.ini"); }
        }

        public static string LogoPath
        {
            get { return Path.Combine(AppDir, "logo01.png"); }
        }

        public static string NormalizeServerUrl(string url)
        {
            url = (url ?? "").Trim();
            if (url.Length == 0)
            {
                return "";
            }
            if (!url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
                !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                url = "http://" + url;
            }
            while (url.EndsWith("/"))
            {
                url = url.Substring(0, url.Length - 1);
            }
            return url;
        }

        public static KioskConfig Load()
        {
            KioskConfig config = new KioskConfig();
            try
            {
                if (!File.Exists(ConfigPath))
                {
                    return config;
                }
                foreach (string rawLine in File.ReadAllLines(ConfigPath))
                {
                    string line = rawLine.Trim();
                    if (line.Length == 0 || line.StartsWith(";") || line.StartsWith("#") || line.StartsWith("["))
                    {
                        continue;
                    }
                    int split = line.IndexOf('=');
                    if (split <= 0)
                    {
                        continue;
                    }
                    string key = line.Substring(0, split).Trim();
                    string value = line.Substring(split + 1).Trim();
                    config.Apply(key, value);
                }
            }
            catch
            {
                // A broken INI must never stop the kiosk: fall back to defaults.
            }
            config.ServerUrl = NormalizeServerUrl(config.ServerUrl);
            return config;
        }

        private void Apply(string key, string value)
        {
            switch (key.ToLowerInvariant())
            {
                case "serverurl":
                    ServerUrl = value;
                    break;
                case "printername":
                    PrinterName = value;
                    break;
                case "paperwidthmm":
                    PaperWidthMm = ParseInt(value, PaperWidthMm);
                    break;
                case "printmode":
                    PrintMode = value;
                    break;
                case "printlogo":
                    PrintLogo = ParseBool(value, PrintLogo);
                    break;
                case "secrettapcount":
                    SecretTapCount = Clamp(ParseInt(value, SecretTapCount), 2, 20);
                    break;
                case "secrettapwindowms":
                    SecretTapWindowMs = Clamp(ParseInt(value, SecretTapWindowMs), 500, 20000);
                    break;
                case "secretpin":
                    SecretPin = value;
                    break;
                case "requirepin":
                    RequirePin = ParseBool(value, RequirePin);
                    break;
                case "topmost":
                    TopMost = ParseBool(value, TopMost);
                    break;
                case "pollseconds":
                    PollSeconds = Clamp(ParseInt(value, PollSeconds), 5, 600);
                    break;
            }
        }

        public void Save()
        {
            ServerUrl = NormalizeServerUrl(ServerUrl);
            StringBuilder builder = new StringBuilder();
            builder.AppendLine("; EQMS standalone kiosk dispenser");
            builder.AppendLine("; Edit with the in-app service mode (tap the logo " + SecretTapCount + " times).");
            builder.AppendLine("[Kiosk]");
            builder.AppendLine("ServerUrl=" + ServerUrl);
            builder.AppendLine("PrinterName=" + PrinterName);
            builder.AppendLine("PaperWidthMm=" + PaperWidthMm.ToString(CultureInfo.InvariantCulture));
            builder.AppendLine("PrintMode=" + PrintMode);
            builder.AppendLine("PrintLogo=" + PrintLogo);
            builder.AppendLine("SecretTapCount=" + SecretTapCount.ToString(CultureInfo.InvariantCulture));
            builder.AppendLine("SecretTapWindowMs=" + SecretTapWindowMs.ToString(CultureInfo.InvariantCulture));
            builder.AppendLine("SecretPin=" + SecretPin);
            builder.AppendLine("RequirePin=" + RequirePin);
            builder.AppendLine("TopMost=" + TopMost);
            builder.AppendLine("PollSeconds=" + PollSeconds.ToString(CultureInfo.InvariantCulture));
            File.WriteAllText(ConfigPath, builder.ToString(), Encoding.UTF8);
        }

        private static int ParseInt(string value, int fallback)
        {
            int parsed;
            if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed))
            {
                return parsed;
            }
            return fallback;
        }

        private static bool ParseBool(string value, bool fallback)
        {
            if (string.IsNullOrEmpty(value))
            {
                return fallback;
            }
            switch (value.Trim().ToLowerInvariant())
            {
                case "1":
                case "true":
                case "yes":
                case "on":
                    return true;
                case "0":
                case "false":
                case "no":
                case "off":
                    return false;
                default:
                    return fallback;
            }
        }

        private static int Clamp(int value, int min, int max)
        {
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }
    }
}
