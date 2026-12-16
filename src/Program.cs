using System;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

namespace WorklogDesktop
{
    internal static class Program
    {
        public const string OpenSignalName = @"Local\WorklogDesktop_OpenUI";
        private static string _wv2BinDir = "";

        [STAThread]
        private static void Main(string[] args)
        {
            NativeWin32.EnableHighDpiAwareness();

            bool runOnce = false;
            bool minimized = false;
            bool noMutex = false;
            string customDataDir = null;
            int customPort = 0;

            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                if (string.Equals(a, "--once", StringComparison.OrdinalIgnoreCase)) runOnce = true;
                else if (string.Equals(a, "--minimized", StringComparison.OrdinalIgnoreCase)) minimized = true;
                else if (string.Equals(a, "--no-mutex", StringComparison.OrdinalIgnoreCase)) noMutex = true;
                else if (string.Equals(a, "--data-dir", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                    customDataDir = args[++i];
                else if (string.Equals(a, "--port", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                    int.TryParse(args[++i], out customPort);
            }

            string dataDir = !string.IsNullOrEmpty(customDataDir)
                ? customDataDir
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WorklogDesktop", "data");
            string configPath = Path.Combine(dataDir, "settings.json");

            StorageService storage = new StorageService(dataDir, configPath);

            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += delegate(object sender, ThreadExceptionEventArgs ex)
            {
                storage.AppendLog("UI ThreadException: " + (ex.Exception != null ? ex.Exception.ToString() : "unknown"));
            };
            AppDomain.CurrentDomain.UnhandledException += delegate(object sender, UnhandledExceptionEventArgs ex)
            {
                storage.AppendLog("AppDomain UnhandledException (terminating=" + ex.IsTerminating + "): " + Convert.ToString(ex.ExceptionObject));
            };

            AppConfig cfg = storage.LoadConfig();
            if (customPort > 0) cfg.preferredPort = customPort;

            if (runOnce)
            {
                using (TrackerEngine engine = new TrackerEngine(storage))
                {
                    engine.Start(false);
                    engine.SaveNow();
                    string json = engine.GetDashboardPayloadJson();
                    if (string.IsNullOrEmpty(json)) throw new InvalidOperationException("Empty payload");
                }
                return;
            }

            EnsureWebView2RuntimeDeps();

            bool createdNew;
            string mutexName = noMutex ? (@"Local\WorklogDesktop_Test_" + Guid.NewGuid().ToString("N")) : @"Local\WorklogDesktop_SingleInstance";
            using (Mutex mutex = new Mutex(true, mutexName, out createdNew))
            {
                if (!createdNew)
                {
                    if (!minimized)
                    {
                        try
                        {
                            using (EventWaitHandle evt = EventWaitHandle.OpenExisting(OpenSignalName))
                            {
                                evt.Set();
                            }
                        }
                        catch { }
                    }
                    return;
                }

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);

                TrackerEngine engine = new TrackerEngine(storage);
                engine.Start(true);

                LocalWebServer server = new LocalWebServer(engine, cfg.preferredPort);
                server.Start();

                Application.Run(new MainForm(engine, server, minimized));
            }
        }

        private static void EnsureWebView2RuntimeDeps()
        {
            try
            {
                _wv2BinDir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "WorklogDesktop", "wv2_bin");
                Directory.CreateDirectory(_wv2BinDir);

                string[] files = new[]
                {
                    "Microsoft.Web.WebView2.Core.dll",
                    "Microsoft.Web.WebView2.WinForms.dll",
                    "WebView2Loader.dll"
                };

                Assembly asm = Assembly.GetExecutingAssembly();
                foreach (string f in files)
                {
                    string target = Path.Combine(_wv2BinDir, f);
                    using (Stream s = asm.GetManifestResourceStream("WorklogDesktop." + f))
                    {
                        if (s == null) continue;
                        if (!File.Exists(target) || new FileInfo(target).Length != s.Length)
                        {
                            using (FileStream fs = new FileStream(target, FileMode.Create, FileAccess.Write, FileShare.Read))
                            {
                                s.CopyTo(fs);
                            }
                        }
                    }
                }

                string loader = Path.Combine(_wv2BinDir, "WebView2Loader.dll");
                if (File.Exists(loader)) NativeWin32.LoadLibrary(loader);

                AppDomain.CurrentDomain.AssemblyResolve += delegate(object sender, ResolveEventArgs ra)
                {
                    string name = new AssemblyName(ra.Name).Name + ".dll";
                    string candidate = Path.Combine(_wv2BinDir, name);
                    if (File.Exists(candidate)) return Assembly.LoadFrom(candidate);
                    return null;
                };
            }
            catch { }
        }
    }
}
