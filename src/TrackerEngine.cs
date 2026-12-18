using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Win32;

namespace WorklogDesktop
{
    public sealed class TrackerEngine : IDisposable
    {
        private readonly StorageService _storage;
        private readonly JavaScriptSerializer _json;
        private readonly object _lock = new object();
        private readonly HashSet<string> _seenProcessKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly CalendarEngine _calendar;
        private readonly TaskHabitEngine _tasksHabits;
        private readonly ClipboardVaultService _clipboard;
        private readonly WellnessEngine _wellness;

        public CalendarEngine Calendar { get { return _calendar; } }
        public TaskHabitEngine TasksHabits { get { return _tasksHabits; } }
        public ClipboardVaultService Clipboard { get { return _clipboard; } }
        public WellnessEngine Wellness { get { return _wellness; } }
        public StorageService Storage { get { return _storage; } }

        private AppConfig _config;
        private DailySummary _today;
        private List<NoteItem> _notes;
        private string _currentDate;
        private string _lastAppName;
        private string _lastWindowTitle;
        private bool _isIdle;
        private bool _isLocked;
        private bool _isSuspended;
        private bool _isPaused;
        private bool _disposed;

        private System.Windows.Forms.Timer _pollTimer;
        private DateTime _lastSaveUtc = DateTime.UtcNow;
        private DateTime _lastSampleUtc = DateTime.UtcNow;
        private DateTime _lastUpdateCheckUtc = DateTime.MinValue;
        private UpdateInfo _updateInfo = new UpdateInfo();
        private bool _updateNotified;

        private IntPtr _mouseHook = IntPtr.Zero;
        private IntPtr _keyboardHook = IntPtr.Zero;
        private RawInputMonitor _rawMonitor;

        private bool _sprintActive;
        private DateTime _sprintEndUtc;
        private int _sprintDurationMin;
        private string _sprintLabel = "Deep Work";
        private string _lastWorkProject = "";
        private int _distractionStreakSec;
        private bool _nudgeSentForStreak;
        private DateTime _lastGitScanUtc = DateTime.MinValue;
        private DateTime _lastGitHubSyncUtc = DateTime.MinValue;
        private Dictionary<string, object> _gitSnapshot = new Dictionary<string, object>();
        private Dictionary<string, object> _githubSnapshot = new Dictionary<string, object>();

        private int _pendingLeftClicks;
        private int _pendingRightClicks;
        private int _pendingMiddleClicks;
        private int _pendingScrolls;
        private int _pendingKeystrokes;

        public event Action<string, string> NotificationRequested;
        public event Action UpdateInstallRequested;

        public TrackerEngine(StorageService storage)
        {
            _storage = storage;
            _json = new JavaScriptSerializer();
            _json.MaxJsonLength = 64 * 1024 * 1024;
            _config = _storage.LoadConfig();
            _notes = _storage.LoadNotes();
            _githubSnapshot = _storage.LoadGitHubCache() ?? new Dictionary<string, object>();
            _calendar = new CalendarEngine(_storage);
            _tasksHabits = new TaskHabitEngine(_storage);
            _clipboard = new ClipboardVaultService(_storage);
            _wellness = new WellnessEngine();

            LoadOrCreateToday();
            string nowIso = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss");
            _storage.AppendRawEvent(_currentDate, "session_start", "Worklog Started", "", "", nowIso);
            AddMilestone("Session Started", nowIso);
            _storage.AppendLog("WorklogDesktop started (v" + AppInfo.Version + ").");
        }

        public void Start(bool installHooks)
        {
            if (installHooks)
            {
                InstallInputHooks();
                SystemEvents.SessionSwitch += OnSessionSwitch;
                SystemEvents.PowerModeChanged += OnPowerModeChanged;
                SystemEvents.SessionEnding += OnSessionEnding;
                ThreadPool.QueueUserWorkItem(delegate
                {
                    RefreshGitSnapshot();
                    RefreshGitHubSnapshot();
                    Thread.Sleep(4000);
                    if (_config.autoCheckUpdates) CheckUpdatesNow();
                });
            }
            else
            {
                RefreshGitSnapshot();
            }

            SampleOnce();
            SaveNow();

            _pollTimer = new System.Windows.Forms.Timer();
            _pollTimer.Interval = Math.Max(500, _config.pollIntervalMs);
            _pollTimer.Tick += OnPollTick;
            _pollTimer.Start();
        }

        public void SampleOnce()
        {
            int left = Interlocked.Exchange(ref _pendingLeftClicks, 0);
            int right = Interlocked.Exchange(ref _pendingRightClicks, 0);
            int middle = Interlocked.Exchange(ref _pendingMiddleClicks, 0);
            int scrolls = Interlocked.Exchange(ref _pendingScrolls, 0);
            int keys = Interlocked.Exchange(ref _pendingKeystrokes, 0);

            DateTime utcNow = DateTime.UtcNow;
            double gapSec = (utcNow - _lastSampleUtc).TotalSeconds;
            _lastSampleUtc = utcNow;
            if (gapSec > 8.0 && gapSec < 86400.0)
            {
                // Resume after sleep/hibernate: do not inflate elapsed seconds
            }

            DateTime now = DateTime.Now;
            string nowIso = now.ToString("yyyy-MM-ddTHH:mm:ss");
            int hour = Math.Max(0, Math.Min(23, now.Hour));
            int stepSec = Math.Max(1, _config.pollIntervalMs / 1000);
            uint idleSec = NativeWin32.GetIdleSeconds();
            bool nowIdle = _isLocked || _isSuspended || (idleSec >= (uint)Math.Max(30, _config.idleThresholdSeconds));
            bool naturalShortRest = idleSec >= 20;

            lock (_lock)
            {
                _today.lastSeen = nowIso;
                HourBucket bucket = _today.hourly[hour];

                if (_sprintActive && DateTime.UtcNow >= _sprintEndUtc)
                {
                    _sprintActive = false;
                }

                if (nowIdle)
                {
                    _distractionStreakSec = 0;
                    _nudgeSentForStreak = false;
                    _wellness.RecordIdleTick(stepSec, _config, _tasksHabits);
                    if (!_isIdle)
                    {
                        _isIdle = true;
                        _storage.AppendRawEvent(_currentDate, "idle_start", "Idle", "", "", nowIso);
                    }
                    _today.idleSeconds += stepSec;
                    bucket.idleSeconds += stepSec;
                    UpdateTimeline("idle", "Idle / Away", "Idle", "", nowIso, stepSec, 0, 0);
                    return;
                }
                if (naturalShortRest)
                {
                    _wellness.RecordIdleTick(stepSec, _config, _tasksHabits);
                }

                bool resumed = false;
                if (_isIdle)
                {
                    _isIdle = false;
                    resumed = true;
                    _storage.AppendRawEvent(_currentDate, "idle_end", "Active", "", "", nowIso);
                }

                string procName, appName, title, procKey;
                GetActiveWindowInfo(out procName, out appName, out title, out procKey);
                if (string.IsNullOrEmpty(appName)) return;
                if (_config.ignoredApps != null && _config.ignoredApps.Contains(procName)) return;
                if (IsSensitiveTitle(title)) title = "(Private / Masked Window)";

                bool isNewLaunch = !string.IsNullOrEmpty(procKey) && _seenProcessKeys.Add(procKey);
                bool appChanged = resumed || !string.Equals(_lastAppName, appName, StringComparison.OrdinalIgnoreCase);
                bool winChanged = appChanged || !string.Equals(_lastWindowTitle, title, StringComparison.Ordinal);

                string effCategory = DailyReportAnalyzer.ResolveEffectiveCategory(_config, appName, title);
                string proj = DailyReportAnalyzer.ExtractProjectName(appName, title);
                if (!string.IsNullOrEmpty(proj)) _lastWorkProject = proj;

                bool isDistract = DailyReportAnalyzer.IsDistraction(appName, title, effCategory);
                if (!naturalShortRest)
                {
                    _wellness.RecordActiveTick(stepSec, isDistract, _config, _tasksHabits);
                }
                if (!isDistract)
                {
                    _tasksHabits.AddTrackedSecondsToActiveTask(stepSec);
                }
                if (isDistract)
                {
                    _distractionStreakSec += stepSec;
                    if (_config.enableDistractionNudge && !_nudgeSentForStreak && now.Hour >= 10 && now.Hour < 19 &&
                        _distractionStreakSec >= Math.Max(1, _config.distractionNudgeMinutes) * 60)
                    {
                        _nudgeSentForStreak = true;
                        int mins = Math.Max(1, _distractionStreakSec / 60);
                        string targetBack = !string.IsNullOrEmpty(_lastWorkProject) ? _lastWorkProject : "your core work";
                        if (NotificationRequested != null)
                            NotificationRequested("Luffy Focus Nudge (" + mins + "m)", appName + " inside 10–7 — ready to jump back to " + targetBack + "?");
                    }
                }
                else
                {
                    _distractionStreakSec = 0;
                    _nudgeSentForStreak = false;
                }

                AppStats appStats;
                if (!_today.apps.TryGetValue(appName, out appStats))
                {
                    appStats = new AppStats { appName = appName, processName = procName, category = effCategory };
                    _today.apps[appName] = appStats;
                }
                appStats.category = effCategory;

                if (isNewLaunch)
                {
                    appStats.launchCount += 1;
                    _storage.AppendRawEvent(_currentDate, "app_open", appName, procName, title, nowIso);
                }

                if (appChanged)
                {
                    appStats.focusCount += 1;
                    _today.totalAppSwitches += 1;
                    bucket.switches += 1;
                    _storage.AppendRawEvent(_currentDate, "app_focus", appName, procName, title, nowIso);
                }
                else if (winChanged)
                {
                    _storage.AppendRawEvent(_currentDate, "tab_change", appName, procName, title, nowIso);
                }

                int totalClicks = left + right + middle;
                appStats.activeSeconds += stepSec;
                appStats.leftClicks += left;
                appStats.rightClicks += right;
                appStats.middleClicks += middle;
                appStats.scrolls += scrolls;
                appStats.keystrokes += keys;

                _today.activeSeconds += stepSec;
                _today.totalLeftClicks += left;
                _today.totalRightClicks += right;
                _today.totalMiddleClicks += middle;
                _today.totalScrolls += scrolls;
                _today.totalKeystrokes += keys;

                bucket.activeSeconds += stepSec;
                bucket.clicks += totalClicks;
                bucket.keystrokes += keys;

                UpdateWindowStats(appName, title, winChanged, stepSec, totalClicks, keys, nowIso);
                UpdateTimeline("app", appName, appName, title, nowIso, stepSec, totalClicks, keys);

                _lastAppName = appName;
                _lastWindowTitle = title;
            }
        }

        private string ResolveCategory(string appName)
        {
            return DailyReportAnalyzer.ResolveEffectiveCategory(_config, appName, "");
        }

        public Dictionary<string, object> RefreshGitSnapshot()
        {
            AppConfig cfg;
            lock (_lock) { cfg = GetConfigCopy(); }
            var snap = GitActivityScanner.ScanToday(cfg);
            lock (_lock)
            {
                _gitSnapshot = snap;
                _lastGitScanUtc = DateTime.UtcNow;
            }
            return snap;
        }

        public Dictionary<string, object> RefreshGitHubSnapshot()
        {
            string username, token;
            List<string> muted;
            lock (_lock)
            {
                username = _config != null ? _config.githubUsername : "pratik-jetani-blobstation";
                muted = _config != null && _config.mutedRepos != null ? new List<string>(_config.mutedRepos) : null;
                token = _storage.LoadGitHubToken();
            }
            var snap = GitHubApiService.FetchAll(username, token, muted);
            lock (_lock)
            {
                _githubSnapshot = snap;
                _lastGitHubSyncUtc = DateTime.UtcNow;
                _storage.SaveGitHubCache(snap);
            }
            return snap;
        }

        public Dictionary<string, object> SaveGitHubToken(string rawToken)
        {
            _storage.SaveGitHubToken(rawToken);
            string hint = _storage.GetGitHubTokenHint();
            bool connected = !string.IsNullOrEmpty(hint);
            var snap = RefreshGitHubSnapshot();
            return new Dictionary<string, object>
            {
                { "ok", true },
                { "connected", connected },
                { "tokenHint", hint },
                { "github", snap }
            };
        }

        public void LogOfflineEntry(string activity, string category, string project, int minutes, string startHHMM)
        {
            int mins = Math.Max(1, Math.Min(480, minutes));
            string act = string.IsNullOrWhiteSpace(activity) ? "Offline Focus" : activity.Trim();
            string cat = string.IsNullOrWhiteSpace(category) ? "Offline Work" : category.Trim();
            string lbl = string.IsNullOrWhiteSpace(project) ? act : (act + " [" + project.Trim() + "]");
            DateTime now = DateTime.Now;
            DateTime endDt = now;
            DateTime startDt = now.AddMinutes(-mins);
            if (!string.IsNullOrWhiteSpace(startHHMM))
            {
                DateTime parsed;
                if (DateTime.TryParseExact(now.ToString("yyyy-MM-dd") + " " + startHHMM.Trim(), "yyyy-MM-dd HH:mm",
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out parsed))
                {
                    startDt = parsed;
                    endDt = parsed.AddMinutes(mins);
                }
            }
            lock (_lock)
            {
                _today.activeSeconds += mins * 60;
                int h = Math.Max(0, Math.Min(23, startDt.Hour));
                if (_today.hourly != null && h < _today.hourly.Count) _today.hourly[h].activeSeconds += mins * 60;
                _today.timeline.Add(new TimelineEntry
                {
                    type = "offline",
                    label = lbl,
                    app = cat,
                    title = project ?? "",
                    start = startDt.ToString("yyyy-MM-ddTHH:mm:ss"),
                    end = endDt.ToString("yyyy-MM-ddTHH:mm:ss"),
                    seconds = mins * 60
                });
                _storage.SaveDaily(_today);
            }
        }

        public NoteItem SaveNoteItem(string id, string content, string color, bool? archived, string tag = null, bool? pinned = null)
        {
            string nowIso = DateTime.Now.ToString("yyyy-MM-dd HH:mm");
            lock (_lock)
            {
                NoteItem item = null;
                if (!string.IsNullOrEmpty(id))
                {
                    foreach (NoteItem n in _notes)
                    {
                        if (string.Equals(n.id, id, StringComparison.Ordinal)) { item = n; break; }
                    }
                }
                if (item == null)
                {
                    item = new NoteItem
                    {
                        id = Guid.NewGuid().ToString("N").Substring(0, 10),
                        createdAt = nowIso,
                        color = "default",
                        archived = false,
                        pinned = false,
                        tag = ""
                    };
                    _notes.Insert(0, item);
                }
                item.title = "";
                if (content != null) item.content = content.Trim();
                if (tag != null) item.tag = tag.Trim();
                if (pinned.HasValue) item.pinned = pinned.Value;
                if (!string.IsNullOrEmpty(color)) item.color = color.Trim().ToLowerInvariant();
                if (archived.HasValue) item.archived = archived.Value;
                item.updatedAt = nowIso;
                _storage.SaveNotesList(_notes);
                return item;
            }
        }

        public void ToggleNoteArchive(string id, bool archived)
        {
            lock (_lock)
            {
                foreach (NoteItem n in _notes)
                {
                    if (string.Equals(n.id, id, StringComparison.Ordinal))
                    {
                        n.archived = archived;
                        n.updatedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm");
                        break;
                    }
                }
                _storage.SaveNotesList(_notes);
            }
        }

        public void StartSprint(int minutes, string label)
        {
            int mins = Math.Max(5, Math.Min(180, minutes <= 0 ? 50 : minutes));
            string lbl = string.IsNullOrWhiteSpace(label) ? (!string.IsNullOrEmpty(_lastWorkProject) ? _lastWorkProject : "Deep Work") : label.Trim();
            string nowIso = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss");
            lock (_lock)
            {
                _sprintActive = true;
                _sprintDurationMin = mins;
                _sprintLabel = lbl;
                _sprintEndUtc = DateTime.UtcNow.AddMinutes(mins);
                AddMilestone("Sprint Started (" + mins + "m: " + lbl + ")", nowIso);
            }
        }

        public void StopSprint()
        {
            string nowIso = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss");
            lock (_lock)
            {
                if (_sprintActive)
                {
                    _sprintActive = false;
                    AddMilestone("Sprint Ended Early (" + _sprintLabel + ")", nowIso);
                }
            }
        }

        public void DeleteNoteItem(string id)
        {
            lock (_lock)
            {
                _notes.RemoveAll(delegate(NoteItem n) { return string.Equals(n.id, id, StringComparison.Ordinal); });
                _storage.SaveNotesList(_notes);
            }
        }

        public string BuildDailyReportHtml(string dateStr)
        {
            List<DailySummary> days;
            AppConfig cfg;
            List<NoteItem> notes;
            lock (_lock)
            {
                cfg = GetConfigCopy();
                days = _storage.LoadAllDaily(_today);
                notes = new List<NoteItem>(_notes);
            }
            DailySummary target = null;
            foreach (DailySummary d in days)
            {
                if (string.Equals(d.date, dateStr, StringComparison.Ordinal)) { target = d; break; }
            }
            if (target == null && days.Count > 0) target = days[days.Count - 1];
            return DailyReportAnalyzer.BuildStandaloneHtml(target, cfg, notes);
        }

        public void SaveNow() { lock (_lock) { _storage.SaveDaily(_today); } }
        public AppConfig GetConfigCopy() { lock (_lock) { return _json.Deserialize<AppConfig>(_json.Serialize(_config)); } }
        public string GetConfigJson() { lock (_lock) { return _json.Serialize(_config); } }

        public void UpdateConfigFromJson(string body)
        {
            Dictionary<string, object> incoming = _json.Deserialize<Dictionary<string, object>>(body);
            if (incoming == null) return;

            bool autostartChanged = false, autostartVal = false;
            lock (_lock)
            {
                if (incoming.ContainsKey("dailyGoalHours"))
                {
                    double g = Convert.ToDouble(incoming["dailyGoalHours"]);
                    if (g >= 0.5 && g <= 24.0) _config.dailyGoalHours = g;
                }
                if (incoming.ContainsKey("idleThresholdSeconds"))
                {
                    int idle = Convert.ToInt32(incoming["idleThresholdSeconds"]);
                    if (idle >= 30 && idle <= 3600) _config.idleThresholdSeconds = idle;
                }
                if (incoming.ContainsKey("autoCheckUpdates")) _config.autoCheckUpdates = Convert.ToBoolean(incoming["autoCheckUpdates"]);
                if (incoming.ContainsKey("workdaysOnlyStreak")) _config.workdaysOnlyStreak = Convert.ToBoolean(incoming["workdaysOnlyStreak"]);
                if (incoming.ContainsKey("enableDistractionNudge")) _config.enableDistractionNudge = Convert.ToBoolean(incoming["enableDistractionNudge"]);
                if (incoming.ContainsKey("distractionNudgeMinutes"))
                {
                    int dm = Convert.ToInt32(incoming["distractionNudgeMinutes"]);
                    if (dm >= 3 && dm <= 60) _config.distractionNudgeMinutes = dm;
                }
                if (incoming.ContainsKey("enableAmbientFx")) _config.enableAmbientFx = Convert.ToBoolean(incoming["enableAmbientFx"]);
                if (incoming.ContainsKey("quietBackgroundMode")) _config.quietBackgroundMode = Convert.ToBoolean(incoming["quietBackgroundMode"]);
                if (incoming.ContainsKey("sidebarCollapsed")) _config.sidebarCollapsed = Convert.ToBoolean(incoming["sidebarCollapsed"]);
                if (incoming.ContainsKey("githubUsername"))
                {
                    string u = Convert.ToString(incoming["githubUsername"]);
                    if (!string.IsNullOrWhiteSpace(u)) _config.githubUsername = u.Trim();
                }
                if (incoming.ContainsKey("uiThemeMode"))
                {
                    string tm = Convert.ToString(incoming["uiThemeMode"]);
                    if (!string.IsNullOrWhiteSpace(tm)) _config.uiThemeMode = tm.Trim();
                }
                if (incoming.ContainsKey("hideAnimeAccents")) _config.hideAnimeAccents = Convert.ToBoolean(incoming["hideAnimeAccents"]);
                if (incoming.ContainsKey("dailyDistractionLimitMinutes"))
                {
                    int dl = Convert.ToInt32(incoming["dailyDistractionLimitMinutes"]);
                    if (dl >= 5 && dl <= 240) _config.dailyDistractionLimitMinutes = dl;
                }
                if (incoming.ContainsKey("enableClipboardVault")) _config.enableClipboardVault = Convert.ToBoolean(incoming["enableClipboardVault"]);
                if (incoming.ContainsKey("clipboardRetentionDays"))
                {
                    int cr = Convert.ToInt32(incoming["clipboardRetentionDays"]);
                    if (cr >= 1 && cr <= 90) _config.clipboardRetentionDays = cr;
                }
                if (incoming.ContainsKey("enableGlobalQuickCapture")) _config.enableGlobalQuickCapture = Convert.ToBoolean(incoming["enableGlobalQuickCapture"]);
                if (incoming.ContainsKey("enableEyeCareCue")) _config.enableEyeCareCue = Convert.ToBoolean(incoming["enableEyeCareCue"]);
                if (incoming.ContainsKey("eyeBreakMinutes"))
                {
                    int em = Convert.ToInt32(incoming["eyeBreakMinutes"]);
                    if (em >= 10 && em <= 90) _config.eyeBreakMinutes = em;
                }
                if (incoming.ContainsKey("hydrationMinutes"))
                {
                    int hm = Convert.ToInt32(incoming["hydrationMinutes"]);
                    if (hm >= 15 && hm <= 180) _config.hydrationMinutes = hm;
                }
                if (incoming.ContainsKey("dailyWaterTarget"))
                {
                    int wt = Convert.ToInt32(incoming["dailyWaterTarget"]);
                    if (wt >= 2 && wt <= 20) _config.dailyWaterTarget = wt;
                }
                if (incoming.ContainsKey("enableFocusShield")) _config.enableFocusShield = Convert.ToBoolean(incoming["enableFocusShield"]);
                if (incoming.ContainsKey("showSkillXp")) _config.showSkillXp = Convert.ToBoolean(incoming["showSkillXp"]);
                if (incoming.ContainsKey("ollamaEnabled")) _config.ollamaEnabled = Convert.ToBoolean(incoming["ollamaEnabled"]);
                if (incoming.ContainsKey("ollamaModel"))
                {
                    string om = Convert.ToString(incoming["ollamaModel"]);
                    if (!string.IsNullOrWhiteSpace(om)) _config.ollamaModel = om.Trim();
                }
                if (incoming.ContainsKey("toggleMuteRepo"))
                {
                    string mr = Convert.ToString(incoming["toggleMuteRepo"]) ?? "";
                    if (!string.IsNullOrWhiteSpace(mr))
                    {
                        if (_config.mutedRepos == null) _config.mutedRepos = new List<string>();
                        int idx = _config.mutedRepos.FindIndex(delegate(string x) { return string.Equals(x, mr.Trim(), StringComparison.OrdinalIgnoreCase); });
                        if (idx >= 0) _config.mutedRepos.RemoveAt(idx);
                        else _config.mutedRepos.Add(mr.Trim());
                    }
                }
                if (incoming.ContainsKey("projectRules") && incoming["projectRules"] is System.Collections.IEnumerable && !(incoming["projectRules"] is string))
                {
                    var newRules = new List<ProjectRule>();
                    foreach (object rObj in (System.Collections.IEnumerable)incoming["projectRules"])
                    {
                        var rd = rObj as Dictionary<string, object>;
                        if (rd == null) continue;
                        string rName = rd.ContainsKey("name") ? Convert.ToString(rd["name"]) : "";
                        string rPat = rd.ContainsKey("matchPattern") ? Convert.ToString(rd["matchPattern"]) : "";
                        string rCat = rd.ContainsKey("category") ? Convert.ToString(rd["category"]) : "Coding & DevTools";
                        string rCol = rd.ContainsKey("color") ? Convert.ToString(rd["color"]) : "#8b5cf6";
                        if (!string.IsNullOrWhiteSpace(rName) && !string.IsNullOrWhiteSpace(rPat))
                            newRules.Add(new ProjectRule { name = rName.Trim(), matchPattern = rPat.Trim(), category = rCat, color = rCol });
                    }
                    _config.projectRules = newRules;
                }
                if (incoming.ContainsKey("gitRepoRootsText"))
                {
                    string rawRoots = Convert.ToString(incoming["gitRepoRootsText"]) ?? "";
                    var roots = new List<string>();
                    foreach (string line in rawRoots.Split(new[] { '\r', '\n', ',' }, StringSplitOptions.RemoveEmptyEntries))
                    {
                        string tr = line.Trim();
                        if (!string.IsNullOrEmpty(tr)) roots.Add(tr);
                    }
                    _config.gitRepoRoots = roots;
                }
                if (incoming.ContainsKey("heatmapTheme"))
                {
                    string t = Convert.ToString(incoming["heatmapTheme"]);
                    if (!string.IsNullOrEmpty(t)) _config.heatmapTheme = t;
                }
                if (incoming.ContainsKey("trackClicks")) _config.trackClicks = Convert.ToBoolean(incoming["trackClicks"]);
                if (incoming.ContainsKey("trackKeyCount")) _config.trackKeyCount = Convert.ToBoolean(incoming["trackKeyCount"]);
                if (incoming.ContainsKey("startWithWindows"))
                {
                    autostartVal = Convert.ToBoolean(incoming["startWithWindows"]);
                    autostartChanged = (_config.startWithWindows != autostartVal);
                    _config.startWithWindows = autostartVal;
                }
                _storage.SaveConfig(_config);
            }
            if (autostartChanged) ApplyWindowsAutostart(autostartVal);
        }

        public static void ApplyWindowsAutostart(bool enable)
        {
            try
            {
                string startupDir = Environment.GetFolderPath(Environment.SpecialFolder.Startup);
                if (string.IsNullOrEmpty(startupDir)) return;
                string legacy1 = Path.Combine(startupDir, "WorklogDesktop.lnk");
                string legacy2 = Path.Combine(startupDir, "Worklog Desktop.lnk");
                if (File.Exists(legacy1)) File.Delete(legacy1);
                if (File.Exists(legacy2)) File.Delete(legacy2);
                string lnkPath = Path.Combine(startupDir, "Upskill.lnk");
                if (!enable) { if (File.Exists(lnkPath)) File.Delete(lnkPath); return; }

                string exePath = Process.GetCurrentProcess().MainModule.FileName;
                Type shellType = Type.GetTypeFromProgID("WScript.Shell");
                if (shellType == null) return;
                object shell = Activator.CreateInstance(shellType);
                object shortcut = shellType.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { lnkPath });
                Type scType = shortcut.GetType();
                scType.InvokeMember("TargetPath", BindingFlags.SetProperty, null, shortcut, new object[] { exePath });
                scType.InvokeMember("Arguments", BindingFlags.SetProperty, null, shortcut, new object[] { "--minimized" });
                scType.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, shortcut, new object[] { Path.GetDirectoryName(exePath) });
                scType.InvokeMember("Description", BindingFlags.SetProperty, null, shortcut, new object[] { "Worklog Activity Tracker" });
                scType.InvokeMember("Save", BindingFlags.InvokeMethod, null, shortcut, null);
            }
            catch { }
        }

        public bool TogglePause() { _isPaused = !_isPaused; return _isPaused; }

        public UpdateInfo CheckUpdatesNow()
        {
            UpdateInfo info = AutoUpdater.CheckForUpdate();
            lock (_lock)
            {
                _updateInfo = info;
                _lastUpdateCheckUtc = DateTime.UtcNow;
            }
            if (info.updateAvailable && !_updateNotified)
            {
                _updateNotified = true;
                if (NotificationRequested != null)
                    NotificationRequested("Update Available: v" + info.latestVersion, "Open Upskill Settings or click the banner to install.");
            }
            return info;
        }

        public string CheckUpdatesJson() { return _json.Serialize(CheckUpdatesNow()); }

        public bool StartUpdateInstall(out string errorMsg)
        {
            UpdateInfo info;
            lock (_lock) { info = _updateInfo; }
            if (info == null || !info.updateAvailable || string.IsNullOrEmpty(info.downloadUrl)) info = CheckUpdatesNow();
            if (!info.updateAvailable) { errorMsg = "Already on latest version (v" + AppInfo.Version + ")."; return false; }
            bool ok = AutoUpdater.DownloadAndLaunchInstaller(info, out errorMsg);
            if (ok && UpdateInstallRequested != null)
            {
                ThreadPool.QueueUserWorkItem(delegate { Thread.Sleep(500); if (UpdateInstallRequested != null) UpdateInstallRequested(); });
            }
            return ok;
        }

        public string BuildCsv()
        {
            List<DailySummary> days;
            double goal;
            lock (_lock) { days = _storage.LoadAllDaily(_today); goal = _config.dailyGoalHours; }
            return StorageService.BuildCsvExport(days, goal);
        }

        public string GetDashboardPayloadJson()
        {
            List<DailySummary> days;
            AppConfig cfg;
            List<NoteItem> notes;
            string todayStr;
            bool paused = _isPaused;

            string liveApp, liveTitle;
            bool sprintActive;
            int sprintRemainingSec = 0, sprintTotalMin = 50;
            string sprintLabel;

            Dictionary<string, object> gitSnap;
            Dictionary<string, object> ghSnap;
            string ghTokenHint = _storage.GetGitHubTokenHint();

            lock (_lock)
            {
                todayStr = _currentDate;
                cfg = GetConfigCopy();
                days = _storage.LoadAllDaily(_today);
                notes = new List<NoteItem>(_notes);
                liveApp = _lastAppName ?? "";
                liveTitle = _lastWindowTitle ?? "";
                sprintActive = _sprintActive;
                sprintTotalMin = _sprintDurationMin;
                sprintLabel = _sprintLabel ?? "Deep Work";
                if (_sprintActive) sprintRemainingSec = Math.Max(0, (int)Math.Ceiling((_sprintEndUtc - DateTime.UtcNow).TotalSeconds));
                gitSnap = _gitSnapshot ?? new Dictionary<string, object>();
                ghSnap = _githubSnapshot ?? new Dictionary<string, object>();
            }

            StreakSummary streaks = StorageService.ComputeStreaks(days, cfg.dailyGoalHours, todayStr, cfg.workdaysOnlyStreak);
            int goalSec = (int)Math.Round(cfg.dailyGoalHours * 3600.0);

            var serializedDays = new List<Dictionary<string, object>>();
            foreach (DailySummary d in days)
            {
                var apps = new List<Dictionary<string, object>>();
                foreach (AppStats a in d.apps.Values)
                {
                    if (cfg.ignoredApps != null && cfg.ignoredApps.Contains(a.processName)) continue;
                    apps.Add(new Dictionary<string, object>
                    {
                        { "appName", a.appName },
                        { "category", DailyReportAnalyzer.ResolveEffectiveCategory(cfg, a.appName, "") },
                        { "launchCount", a.launchCount },
                        { "focusCount", a.focusCount },
                        { "activeSeconds", a.activeSeconds },
                        { "clicks", a.leftClicks + a.rightClicks + a.middleClicks },
                        { "keystrokes", a.keystrokes }
                    });
                }
                apps.Sort(delegate(Dictionary<string, object> x, Dictionary<string, object> y) { return ((int)y["activeSeconds"]).CompareTo((int)x["activeSeconds"]); });

                var wins = new List<WindowStats>(d.windows.Values);
                wins.Sort(delegate(WindowStats x, WindowStats y) { return y.activeSeconds.CompareTo(x.activeSeconds); });
                if (wins.Count > 150) wins = wins.GetRange(0, 150);

                serializedDays.Add(new Dictionary<string, object>
                {
                    { "date", d.date },
                    { "bootTime", d.bootTime ?? "" },
                    { "firstSeen", d.firstSeen ?? "" },
                    { "lastSeen", d.lastSeen ?? "" },
                    { "shutdownTime", d.shutdownTime ?? "" },
                    { "activeSeconds", d.activeSeconds },
                    { "extraSeconds", Math.Max(0, d.activeSeconds - goalSec) },
                    { "idleSeconds", d.idleSeconds },
                    { "totalClicks", d.totalLeftClicks + d.totalRightClicks + d.totalMiddleClicks },
                    { "leftClicks", d.totalLeftClicks },
                    { "rightClicks", d.totalRightClicks },
                    { "middleClicks", d.totalMiddleClicks },
                    { "scrolls", d.totalScrolls },
                    { "totalKeystrokes", d.totalKeystrokes },
                    { "totalAppSwitches", d.totalAppSwitches },
                    { "topApp", StorageService.GetTopAppName(d) },
                    { "apps", apps },
                    { "windows", wins },
                    { "hourly", d.hourly },
                    { "timeline", d.timeline },
                    { "report", DailyReportAnalyzer.Analyze(d, cfg, notes, string.Equals(d.date, todayStr, StringComparison.Ordinal) ? gitSnap : null, string.Equals(d.date, todayStr, StringComparison.Ordinal) ? ghSnap : null) }
                });
            }

            var sprintObj = new Dictionary<string, object>
            {
                { "active", sprintActive },
                { "remainingSec", sprintRemainingSec },
                { "durationMin", sprintTotalMin },
                { "label", sprintLabel }
            };
            var liveNowObj = new Dictionary<string, object>
            {
                { "app", liveApp },
                { "project", DailyReportAnalyzer.ExtractProjectName(liveApp, liveTitle) },
                { "category", DailyReportAnalyzer.ResolveEffectiveCategory(cfg, liveApp, liveTitle) }
            };

            List<TaskItem> tasksSnap = _tasksHabits.GetTasksSnapshot();
            List<SkillNode> skillsList = _tasksHabits.ComputeSkillTree(days, cfg, ghSnap, notes);
            DailySummary todaySummary = days.Count > 0 ? days[days.Count - 1] : null;
            var payload = new Dictionary<string, object>
            {
                { "appVersion", AppInfo.Version },
                { "generatedAt", DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") },
                { "todayStr", todayStr },
                { "paused", paused },
                { "goalHours", cfg.dailyGoalHours },
                { "workdaysOnlyStreak", cfg.workdaysOnlyStreak },
                { "heatmapTheme", cfg.heatmapTheme },
                { "enableAmbientFx", cfg.enableAmbientFx },
                { "streaks", streaks },
                { "config", cfg },
                { "updateInfo", _updateInfo },
                { "notesList", notes },
                { "sprint", sprintObj },
                { "liveNow", liveNowObj },
                { "gitActivity", gitSnap },
                { "githubActivity", ghSnap },
                { "githubConnected", !string.IsNullOrEmpty(ghTokenHint) },
                { "githubTokenHint", ghTokenHint },
                { "weeklyInsights", DailyReportAnalyzer.BuildWeeklyInsights(days, cfg, todayStr) },
                { "calendar", _calendar.GetSnapshot() },
                { "intentions", _tasksHabits.GetIntentionsForDate(todayStr) },
                { "carryOverIntentions", _tasksHabits.GetCarryOverCandidates(todayStr) },
                { "tasks", tasksSnap },
                { "activeTaskId", _tasksHabits.GetActiveTaskId() },
                { "habits", _tasksHabits.BuildHabitsPayload(todayStr) },
                { "skills", skillsList },
                { "learningQueue", _tasksHabits.GetLearningQueueSnapshot() },
                { "renewals", _tasksHabits.GetRenewalsWithUrgency() },
                { "wellness", _wellness.BuildSnapshot(todaySummary, days, cfg, _tasksHabits, _distractionStreakSec) },
                { "days", serializedDays }
            };
            return _json.Serialize(payload);
        }

        private void OnPollTick(object sender, EventArgs e)
        {
            if (_disposed) return;

            DateTime utcNow = DateTime.UtcNow;
            if (_isPaused) return;

            string today = DateTime.Now.ToString("yyyy-MM-dd");
            if (!string.Equals(today, _currentDate, StringComparison.Ordinal))
            {
                lock (_lock)
                {
                    _storage.SaveDaily(_today);
                    _seenProcessKeys.Clear();
                    _lastAppName = null;
                    _lastWindowTitle = null;
                    LoadOrCreateToday();
                    AddMilestone("Day Rollover", DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss"));
                }
            }

            SampleOnce();

            if ((utcNow - _lastSaveUtc).TotalSeconds >= Math.Max(5, _config.saveIntervalSeconds))
            {
                SaveNow();
                _tasksHabits.SaveNow();
                _clipboard.PruneAndSaveIfDirty(_config.clipboardRetentionDays);
                _lastSaveUtc = utcNow;
            }
            if ((utcNow - _lastGitScanUtc).TotalSeconds >= 90)
            {
                _lastGitScanUtc = utcNow;
                ThreadPool.QueueUserWorkItem(delegate { RefreshGitSnapshot(); });
                ThreadPool.QueueUserWorkItem(delegate { _calendar.SyncDueSourcesAsyncIfNeeded(); });
            }
            if ((utcNow - _lastGitHubSyncUtc).TotalSeconds >= 600)
            {
                _lastGitHubSyncUtc = utcNow;
                ThreadPool.QueueUserWorkItem(delegate { RefreshGitHubSnapshot(); });
            }
            if (_config.autoCheckUpdates && _lastUpdateCheckUtc != DateTime.MinValue && (utcNow - _lastUpdateCheckUtc).TotalHours >= 6)
            {
                _lastUpdateCheckUtc = utcNow;
                ThreadPool.QueueUserWorkItem(delegate { CheckUpdatesNow(); });
            }
        }

        private void LoadOrCreateToday()
        {
            _currentDate = DateTime.Now.ToString("yyyy-MM-dd");
            DailySummary loaded = _storage.LoadDaily(_currentDate);
            DateTime bootTime = NativeWin32.GetSystemBootTime();
            string nowIso = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss");

            if (loaded == null)
            {
                loaded = new DailySummary { date = _currentDate, bootTime = bootTime.ToString("yyyy-MM-ddTHH:mm:ss"), firstSeen = nowIso, lastSeen = nowIso };
                for (int h = 0; h < 24; h++) loaded.hourly.Add(new HourBucket { hour = h });
                if (bootTime.Date == DateTime.Now.Date)
                    loaded.timeline.Add(new TimelineEntry { type = "event", label = "Laptop Booted", app = "", title = "", start = loaded.bootTime, end = loaded.bootTime });
            }
            else
            {
                if (loaded.apps == null) loaded.apps = new Dictionary<string, AppStats>(StringComparer.OrdinalIgnoreCase);
                if (loaded.windows == null) loaded.windows = new Dictionary<string, WindowStats>();
                if (loaded.hourly == null || loaded.hourly.Count != 24)
                {
                    loaded.hourly = new List<HourBucket>();
                    for (int h = 0; h < 24; h++) loaded.hourly.Add(new HourBucket { hour = h });
                }
                if (loaded.timeline == null) loaded.timeline = new List<TimelineEntry>();
                loaded.shutdownTime = null;
            }
            _today = loaded;
        }

        private void InstallInputHooks()
        {
            try
            {
                _rawMonitor = new RawInputMonitor(delegate(int l, int r, int mid, int scr, int keys)
                {
                    if (_isPaused) return;
                    if (_config.trackClicks)
                    {
                        if (l > 0) Interlocked.Add(ref _pendingLeftClicks, l);
                        if (r > 0) Interlocked.Add(ref _pendingRightClicks, r);
                        if (mid > 0) Interlocked.Add(ref _pendingMiddleClicks, mid);
                        if (scr > 0) Interlocked.Add(ref _pendingScrolls, scr);
                    }
                    if (_config.trackKeyCount && keys > 0)
                    {
                        Interlocked.Add(ref _pendingKeystrokes, keys);
                    }
                });
            }
            catch { }
        }

        private void GetActiveWindowInfo(out string procName, out string appName, out string title, out string procKey)
        {
            procName = ""; appName = ""; title = ""; procKey = "";
            IntPtr hwnd = NativeWin32.GetForegroundWindow();
            if (hwnd == IntPtr.Zero) return;

            StringBuilder sb = new StringBuilder(512);
            NativeWin32.GetWindowText(hwnd, sb, sb.Capacity);
            title = sb.ToString().Trim();

            uint pid;
            NativeWin32.GetWindowThreadProcessId(hwnd, out pid);
            if (pid == 0) return;

            uint realPid = pid;
            try
            {
                using (Process p = Process.GetProcessById((int)pid))
                {
                    procName = p.ProcessName;
                    if (string.Equals(procName, "ApplicationFrameHost", StringComparison.OrdinalIgnoreCase))
                    {
                        uint child = NativeWin32.FindRealChildPid(hwnd, pid);
                        if (child != 0) realPid = child;
                    }
                }
                using (Process rp = Process.GetProcessById((int)realPid))
                {
                    procName = rp.ProcessName;
                    string startStamp;
                    try { startStamp = rp.StartTime.ToString("yyyyMMddHHmmss"); }
                    catch { startStamp = realPid.ToString(); }
                    procKey = procName + ":" + realPid + ":" + startStamp;
                }
            }
            catch { return; }

            appName = (_config.appAliases != null && _config.appAliases.ContainsKey(procName)) ? _config.appAliases[procName] : procName;
        }

        private bool IsSensitiveTitle(string title)
        {
            if (string.IsNullOrEmpty(title) || _config.ignoredTitleKeywords == null) return false;
            foreach (string kw in _config.ignoredTitleKeywords)
            {
                if (!string.IsNullOrEmpty(kw) && title.IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            }
            return false;
        }

        private void UpdateWindowStats(string appName, string title, bool changed, int stepSec, int clicks, int keys, string nowIso)
        {
            string cleanTitle = string.IsNullOrEmpty(title) ? "(Untitled)" : title;
            if (cleanTitle.Length > 160) cleanTitle = cleanTitle.Substring(0, 157) + "...";
            string key = appName + "\t" + cleanTitle;

            WindowStats ws;
            if (!_today.windows.TryGetValue(key, out ws))
            {
                if (_today.windows.Count >= 800) key = appName + "\t(Other windows)";
                if (!_today.windows.TryGetValue(key, out ws))
                {
                    ws = new WindowStats { appName = appName, title = cleanTitle, firstSeen = nowIso, lastSeen = nowIso };
                    _today.windows[key] = ws;
                }
            }
            if (changed) ws.focusCount += 1;
            ws.activeSeconds += stepSec;
            ws.clicks += clicks;
            ws.keystrokes += keys;
            ws.lastSeen = nowIso;
        }

        private void UpdateTimeline(string type, string label, string app, string title, string nowIso, int stepSec, int clicks, int keys)
        {
            if (_today.timeline.Count > 0)
            {
                TimelineEntry last = _today.timeline[_today.timeline.Count - 1];
                if (string.Equals(last.type, type, StringComparison.Ordinal) && string.Equals(last.app, app, StringComparison.OrdinalIgnoreCase))
                {
                    last.end = nowIso;
                    last.seconds += stepSec;
                    last.clicks += clicks;
                    last.keystrokes += keys;
                    if (!string.IsNullOrEmpty(title)) last.title = title;
                    return;
                }
            }
            _today.timeline.Add(new TimelineEntry { type = type, label = label, app = app, title = title, start = nowIso, end = nowIso, seconds = stepSec, clicks = clicks, keystrokes = keys });
        }

        private void AddMilestone(string label, string nowIso)
        {
            _today.timeline.Add(new TimelineEntry { type = "event", label = label, app = "", title = "", start = nowIso, end = nowIso, seconds = 0 });
        }

        private void OnSessionSwitch(object sender, SessionSwitchEventArgs e)
        {
            string nowIso = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss");
            lock (_lock)
            {
                if (e.Reason == SessionSwitchReason.SessionLock) { _isLocked = true; AddMilestone("Screen Locked", nowIso); SaveNow(); }
                else if (e.Reason == SessionSwitchReason.SessionUnlock) { _isLocked = false; AddMilestone("Screen Unlocked", nowIso); }
            }
        }

        private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
        {
            string nowIso = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss");
            lock (_lock)
            {
                if (e.Mode == PowerModes.Suspend) { _isSuspended = true; AddMilestone("Laptop Sleep", nowIso); SaveNow(); }
                else if (e.Mode == PowerModes.Resume) { _isSuspended = false; AddMilestone("Laptop Woke Up", nowIso); }
            }
        }

        private void OnSessionEnding(object sender, SessionEndingEventArgs e) { FinalizeShutdown("Laptop Shutdown / Logoff"); }

        public void CaptureClipboardText(string text)
        {
            string app, title;
            AppConfig cfg;
            lock (_lock)
            {
                app = _lastAppName ?? "";
                title = _lastWindowTitle ?? "";
                cfg = _config;
            }
            _clipboard.TryCaptureText(text, app, title, cfg);
        }

        public Dictionary<string, object> BuildBragDocument(int rangeDays)
        {
            List<DailySummary> days;
            AppConfig cfg;
            List<NoteItem> notes;
            Dictionary<string, object> ghSnap;
            lock (_lock)
            {
                cfg = GetConfigCopy();
                days = _storage.LoadAllDaily(_today);
                notes = new List<NoteItem>(_notes);
                ghSnap = _githubSnapshot ?? new Dictionary<string, object>();
            }
            List<TaskItem> tasks = _tasksHabits.GetTasksSnapshot();
            List<SkillNode> skills = _tasksHabits.ComputeSkillTree(days, cfg, ghSnap, notes);
            return DailyReportAnalyzer.BuildBragDocument(days, cfg, tasks, notes, ghSnap, skills, rangeDays);
        }

        public Dictionary<string, object> ExpandSnippetText(string body)
        {
            string repo = "workspace", branch = "main";
            DailySummary todaySnap;
            AppConfig cfg;
            Dictionary<string, object> gitSnap, ghSnap;
            lock (_lock)
            {
                todaySnap = _today;
                cfg = GetConfigCopy();
                gitSnap = _gitSnapshot;
                ghSnap = _githubSnapshot;
                var repos = gitSnap != null && gitSnap.ContainsKey("repos") ? gitSnap["repos"] as List<Dictionary<string, object>> : null;
                if (repos != null && repos.Count > 0)
                {
                    repo = Convert.ToString(repos[0]["name"]);
                    branch = Convert.ToString(repos[0]["branch"]);
                }
            }
            string standup = "";
            try
            {
                var rep = DailyReportAnalyzer.Analyze(todaySnap, cfg, null, gitSnap, ghSnap);
                standup = rep.ContainsKey("eodSummary") ? Convert.ToString(rep["eodSummary"]) : "";
            }
            catch { }
            return new Dictionary<string, object>
            {
                { "text", ClipboardVaultService.ExpandTemplateVariables(body, repo, branch, standup) }
            };
        }

        public void FinalizeShutdown(string label)
        {
            if (_disposed) return;
            string nowIso = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss");
            lock (_lock)
            {
                _today.lastSeen = nowIso;
                _today.shutdownTime = nowIso;
                AddMilestone(label, nowIso);
                _storage.SaveDaily(_today);
            }
            _tasksHabits.SaveNow();
            _clipboard.FlushNow();
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            try
            {
                if (_pollTimer != null) _pollTimer.Stop();
                if (_rawMonitor != null) _rawMonitor.Dispose();
                if (_mouseHook != IntPtr.Zero) NativeWin32.UnhookWindowsHookEx(_mouseHook);
                if (_keyboardHook != IntPtr.Zero) NativeWin32.UnhookWindowsHookEx(_keyboardHook);
                SystemEvents.SessionSwitch -= OnSessionSwitch;
                SystemEvents.PowerModeChanged -= OnPowerModeChanged;
                SystemEvents.SessionEnding -= OnSessionEnding;
            }
            catch { }
        }
    }
}
