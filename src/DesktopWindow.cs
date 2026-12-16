using System;
using System.Drawing;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace WorklogDesktop
{
    public sealed class DesktopWindow : Form
    {
        private readonly string _baseUrl;
        private readonly string _userDataFolder;
        private readonly Action _fallbackBrowser;
        private WebView2 _webView;
        private bool _initialized;
        private string _pendingTab = "";

        public DesktopWindow(string baseUrl, Icon appIcon, Action fallbackBrowser)
        {
            _baseUrl = baseUrl;
            _fallbackBrowser = fallbackBrowser;
            _userDataFolder = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "WorklogDesktop", "webview2_data");

            Text = "Upskill";
            Icon = appIcon;
            AutoScaleMode = AutoScaleMode.Dpi;
            Rectangle wa = Screen.PrimaryScreen != null ? Screen.PrimaryScreen.WorkingArea : new Rectangle(0, 0, 1366, 768);
            int initW = Math.Min(1380, Math.Max(940, (int)(wa.Width * 0.90)));
            int initH = Math.Min(880, Math.Max(620, (int)(wa.Height * 0.88)));
            Size = new Size(initW, initH);
            MinimumSize = new Size(Math.Min(920, wa.Width), Math.Min(600, wa.Height));
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.FromArgb(11, 11, 16);
            ForeColor = Color.FromArgb(244, 244, 248);

            _webView = new WebView2
            {
                Dock = DockStyle.Fill,
                DefaultBackgroundColor = Color.FromArgb(11, 11, 16)
            };
            Controls.Add(_webView);

            HandleCreated += delegate
            {
                // #0b0b10 in COLORREF BGR = 0x00100B0B
                NativeWin32.ApplyDarkTitleBar(Handle, 0x00100B0B);
            };

            Resize += delegate
            {
                // Keep quiet background apps completely out of the taskbar when minimized
                if (WindowState == FormWindowState.Minimized)
                {
                    ShowInTaskbar = false;
                    Hide();
                }
            };

            FormClosing += delegate(object sender, FormClosingEventArgs e)
            {
                if (e.CloseReason == CloseReason.UserClosing)
                {
                    e.Cancel = true;
                    ShowInTaskbar = false;
                    Hide();
                }
            };

            InitWebViewAsync();
        }

        private void InitWebViewAsync()
        {
            try
            {
                Directory.CreateDirectory(_userDataFolder);
                Task<CoreWebView2Environment> envTask = CoreWebView2Environment.CreateAsync(null, _userDataFolder);
                envTask.ContinueWith(delegate(Task<CoreWebView2Environment> t)
                {
                    if (t.IsFaulted || t.IsCanceled || IsDisposed)
                    {
                        HandleWebViewFallback();
                        return;
                    }
                    try
                    {
                        Task initTask = _webView.EnsureCoreWebView2Async(t.Result);
                        initTask.ContinueWith(delegate(Task it)
                        {
                            if (it.IsFaulted || it.IsCanceled || IsDisposed || _webView.CoreWebView2 == null)
                            {
                                HandleWebViewFallback();
                                return;
                            }
                            _webView.CoreWebView2.Settings.IsStatusBarEnabled = false;
                            _webView.CoreWebView2.Settings.AreDevToolsEnabled = false;
                            _webView.CoreWebView2.Settings.AreDefaultScriptDialogsEnabled = true;
                            _webView.CoreWebView2.DocumentTitleChanged += delegate
                            {
                                if (!IsDisposed && !string.IsNullOrEmpty(_webView.CoreWebView2.DocumentTitle))
                                    Text = _webView.CoreWebView2.DocumentTitle;
                            };
                            _initialized = true;
                            NavigateToTab(_pendingTab);
                        }, TaskScheduler.FromCurrentSynchronizationContext());
                    }
                    catch { HandleWebViewFallback(); }
                }, TaskScheduler.FromCurrentSynchronizationContext());
            }
            catch
            {
                HandleWebViewFallback();
            }
        }

        private void HandleWebViewFallback()
        {
            try
            {
                Hide();
                if (_fallbackBrowser != null) _fallbackBrowser();
            }
            catch { }
        }

        public void ShowTab(string tabName)
        {
            _pendingTab = tabName ?? "";
            ShowInTaskbar = true;
            if (!Visible) Show();
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            Activate();
            BringToFront();
            if (_initialized) NavigateToTab(_pendingTab);
        }

        private void NavigateToTab(string tabName)
        {
            if (_webView == null || _webView.CoreWebView2 == null) return;
            string current = _webView.CoreWebView2.Source ?? "";
            if (!string.IsNullOrEmpty(current) && current.StartsWith(_baseUrl, StringComparison.OrdinalIgnoreCase))
            {
                string safeTab = (tabName ?? "").Replace("'", "");
                _webView.CoreWebView2.ExecuteScriptAsync("if (window.onExternalTabSwitch) { window.onExternalTabSwitch('" + safeTab + "'); }");
                return;
            }
            string url = string.IsNullOrEmpty(tabName) ? _baseUrl : (_baseUrl + "?tab=" + tabName);
            _webView.CoreWebView2.Navigate(url);
        }
    }
}
