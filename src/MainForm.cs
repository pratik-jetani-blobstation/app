using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace WorklogDesktop
{
    public sealed class MainForm : Form
    {
        private readonly TrackerEngine _engine;
        private readonly LocalWebServer _server;
        private readonly NotifyIcon _tray;
        private readonly EventWaitHandle _openSignal;
        private readonly Thread _signalThread;
        private DesktopWindow _desktopWin;
        private volatile bool _exiting;

        public MainForm(TrackerEngine engine, LocalWebServer server, bool startMinimized)
        {
            _engine = engine;
            _server = server;

            Text = "Upskill";
            ShowInTaskbar = false;
            WindowState = FormWindowState.Minimized;
            FormBorderStyle = FormBorderStyle.FixedToolWindow;
            Opacity = 0;
            Size = new Size(1, 1);

            Icon appIcon = LoadAppIcon();
            Icon = appIcon;

            ContextMenuStrip trayMenu = new ContextMenuStrip();
            trayMenu.Items.Add("Open Upskill", null, delegate { OpenDashboardWindow(""); });
            trayMenu.Items.Add("GitHub Studio", null, delegate { OpenDashboardWindow("github"); });
            trayMenu.Items.Add("Timeline & Daily Audit", null, delegate { OpenDashboardWindow("report"); });
            trayMenu.Items.Add("Notebook", null, delegate { OpenDashboardWindow("notebook"); });
            trayMenu.Items.Add("Start 50m Focus Sprint", null, delegate { _engine.StartSprint(50, ""); });
            trayMenu.Items.Add(new ToolStripSeparator());
            trayMenu.Items.Add("Check for Updates", null, delegate { OnCheckUpdates(); });
            trayMenu.Items.Add("Export CSV", null, delegate { OnExportCsv(); });
            trayMenu.Items.Add(new ToolStripSeparator());
            trayMenu.Items.Add("Quit Upskill", null, delegate { QuitApp(); });

            _tray = new NotifyIcon
            {
                Icon = appIcon,
                Text = "Upskill — Focus & Worklog",
                ContextMenuStrip = trayMenu,
                Visible = true
            };
            _tray.DoubleClick += delegate { OpenDashboardWindow(""); };

            _engine.NotificationRequested += delegate(string title, string body)
            {
                try
                {
                    AppConfig cfg = _engine.GetConfigCopy();
                    if (cfg != null && cfg.quietBackgroundMode) return;
                    if (_tray != null) _tray.ShowBalloonTip(4000, title, body, ToolTipIcon.Info);
                }
                catch { }
            };
            _engine.UpdateInstallRequested += delegate
            {
                try { BeginInvoke(new MethodInvoker(QuitApp)); } catch { }
            };

            _openSignal = new EventWaitHandle(false, EventResetMode.AutoReset, Program.OpenSignalName);
            _signalThread = new Thread(ListenForOpenSignal) { IsBackground = true };
            _signalThread.Start();

            FormClosing += delegate { Cleanup(); };

            if (!startMinimized)
            {
                Shown += delegate
                {
                    Hide();
                    OpenDashboardWindow("");
                };
            }
            else
            {
                Shown += delegate { Hide(); };
            }
        }

        private void ListenForOpenSignal()
        {
            while (!_exiting)
            {
                try
                {
                    if (_openSignal.WaitOne(1000) && !_exiting)
                    {
                        BeginInvoke(new MethodInvoker(delegate { OpenDashboardWindow(""); }));
                    }
                }
                catch
                {
                    if (_exiting) break;
                }
            }
        }

        private void OpenDashboardWindow(string tabName)
        {
            try
            {
                if (_desktopWin == null || _desktopWin.IsDisposed)
                {
                    _desktopWin = new DesktopWindow(_server.BaseUrl, Icon, delegate { OpenExternalBrowser(tabName); });
                }
                _desktopWin.ShowTab(tabName);
                return;
            }
            catch
            {
                OpenExternalBrowser(tabName);
            }
        }

        private void OpenExternalBrowser(string tabName)
        {
            try
            {
                string url = string.IsNullOrEmpty(tabName) ? _server.BaseUrl : (_server.BaseUrl + "?tab=" + tabName);
                string[] edgePaths = new[]
                {
                    @"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe",
                    @"C:\Program Files\Microsoft\Edge\Application\msedge.exe",
                    @"C:\Program Files\Google\Chrome\Application\chrome.exe"
                };
                foreach (string browser in edgePaths)
                {
                    if (File.Exists(browser))
                    {
                        string args = string.Format("--app=\"{0}\" --window-size=1280,840", url);
                        Process.Start(new ProcessStartInfo(browser, args) { UseShellExecute = false });
                        return;
                    }
                }
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            }
            catch { }
        }

        private void OnTogglePause()
        {
            bool paused = _engine.TogglePause();
            _tray.Text = paused ? "Worklog (Paused)" : "Worklog (Active)";
        }

        private void OnCheckUpdates()
        {
            ThreadPool.QueueUserWorkItem(delegate
            {
                UpdateInfo info = _engine.CheckUpdatesNow();
                if (_tray == null) return;
                if (info.updateAvailable)
                {
                    _tray.ShowBalloonTip(5000, "Worklog Update Available (v" + info.latestVersion + ")", "Open Dashboard -> Settings to install & restart.", ToolTipIcon.Info);
                }
                else
                {
                    _tray.ShowBalloonTip(3000, "Worklog Up to Date", "Running latest version v" + AppInfo.Version, ToolTipIcon.Info);
                }
            });
        }

        private void OnExportCsv()
        {
            using (SaveFileDialog sfd = new SaveFileDialog())
            {
                sfd.Filter = "CSV files (*.csv)|*.csv";
                sfd.FileName = "worklog-export-" + DateTime.Now.ToString("yyyy-MM-dd") + ".csv";
                if (sfd.ShowDialog() == DialogResult.OK)
                {
                    File.WriteAllText(sfd.FileName, _engine.BuildCsv(), StorageService.Utf8NoBom);
                }
            }
        }

        private void QuitApp()
        {
            Cleanup();
            Application.Exit();
        }

        private void Cleanup()
        {
            if (_exiting) return;
            _exiting = true;
            try
            {
                _openSignal.Set();
                _openSignal.Dispose();
                _engine.FinalizeShutdown("Desktop App Closed");
                _engine.Dispose();
                _server.Dispose();
                if (_tray != null)
                {
                    _tray.Visible = false;
                    _tray.Dispose();
                }
            }
            catch { }
        }

        private static Icon LoadAppIcon()
        {
            try
            {
                Icon associated = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                if (associated != null) return associated;
            }
            catch { }
            return SystemIcons.Application;
        }
    }
}
