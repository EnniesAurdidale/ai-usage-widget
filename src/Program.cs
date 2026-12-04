using System;
using System.Drawing;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace UsageWidget
{
    internal static class Program
    {
        internal const string AppName = "AI Usage Widget";
        internal const string HeaderName = "AI Usage";

        [STAThread]
        private static int Main(string[] args)
        {
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
            if (args.Length >= 1 && args[0] == "--read-open-panels")
                return Task.Run(() => OpenPanels.ReadWorker(args.Length == 2 &&
                    args[1] == "--wait-for-antigravity")).GetAwaiter().GetResult();
            if (args.Length >= 2 && Bridge.Supported(args[1]))
            {
                try
                {
                    if (args[0] == "--capture") return Bridge.Capture(args[1], args.Length > 2 ? args[2] : null);
                    if (args[0] == "--connect" || args[0] == "--disconnect")
                    {
                        var useDefaultClaude = args[1] == "claude" && args.Length == 3 && args[2] == "--default-profile";
                        Bridge.Configure(args[1], args[0] == "--connect", useDefaultClaude);
                        return 0;
                    }
                }
                catch (Exception) { return 1; }
            }
            var folded = args.Length == 1 && args[0] == "--folded";
            if (args.Length != 0 && !folded) return 2;

            bool created;
            using (var instance = new Mutex(false, Storage.InstanceName, out created))
            {
                if (!created) return 0;
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                using (var icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath))
                using (var widget = new Widget(icon, folded))
                    Application.Run(widget);
            }
            return 0;
        }
    }
}
