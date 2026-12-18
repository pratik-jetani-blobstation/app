using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

namespace WorklogDesktop
{
    public sealed class StorageService
    {
        public static readonly Encoding Utf8NoBom = new UTF8Encoding(false);
        private readonly string _dataDir;
        private readonly string _configPath;
        private readonly string _notesPath;
        private readonly JavaScriptSerializer _json;

        public string DataDir { get { return _dataDir; } }

        public StorageService(string dataDir, string configPath)
        {
            _dataDir = dataDir;
            _configPath = configPath;
            _notesPath = Path.Combine(_dataDir, "notes.json");
            _json = new JavaScriptSerializer();
            _json.MaxJsonLength = 64 * 1024 * 1024;
            EnsureDirs();
        }

        public void EnsureDirs()
        {
            Directory.CreateDirectory(_dataDir);
            Directory.CreateDirectory(Path.Combine(_dataDir, "daily"));
            Directory.CreateDirectory(Path.Combine(_dataDir, "raw"));
        }

        public AppConfig LoadConfig()
        {
            AppConfig cfg = new AppConfig();
            cfg.dataDir = _dataDir;
            if (!File.Exists(_configPath))
            {
                SaveConfig(cfg);
                return cfg;
            }
            try
            {
                string raw = File.ReadAllText(_configPath, Encoding.UTF8).TrimStart('\uFEFF');
                AppConfig parsed = _json.Deserialize<AppConfig>(raw);
                if (parsed != null)
                {
                    AppConfig defaults = new AppConfig();
                    if (string.IsNullOrEmpty(parsed.dataDir)) parsed.dataDir = _dataDir;
                    if (parsed.pollIntervalMs < 500) parsed.pollIntervalMs = 1000;
                    if (parsed.idleThresholdSeconds < 30) parsed.idleThresholdSeconds = 180;
                    if (parsed.saveIntervalSeconds < 5) parsed.saveIntervalSeconds = 10;
                    if (parsed.dailyGoalHours <= 0) parsed.dailyGoalHours = 8.0;
                    if (parsed.distractionNudgeMinutes <= 0) parsed.distractionNudgeMinutes = 10;
                    if (string.IsNullOrEmpty(parsed.heatmapTheme)) parsed.heatmapTheme = "anime-gear5";
                    if (string.IsNullOrEmpty(parsed.githubUsername)) parsed.githubUsername = "pratik-jetani-blobstation";
                    if (string.IsNullOrEmpty(parsed.uiThemeMode)) parsed.uiThemeMode = "obsidian-pro";
                    if (parsed.dailyDistractionLimitMinutes <= 0) parsed.dailyDistractionLimitMinutes = 35;
                    if (parsed.preferredPort <= 0) parsed.preferredPort = 48210;
                    if (parsed.clipboardRetentionDays <= 0) parsed.clipboardRetentionDays = 14;
                    if (parsed.clipboardMaxItems <= 0) parsed.clipboardMaxItems = 500;
                    if (parsed.eyeBreakMinutes <= 0) parsed.eyeBreakMinutes = 20;
                    if (parsed.hydrationMinutes <= 0) parsed.hydrationMinutes = 45;
                    if (parsed.dailyWaterTarget <= 0) parsed.dailyWaterTarget = 8;
                    if (string.IsNullOrEmpty(parsed.ollamaModel)) parsed.ollamaModel = "llama3.2";
                    if (parsed.mutedRepos == null) parsed.mutedRepos = new List<string>();
                    // Note: booleans loaded from legacy config default false in C# serializer; preserve intentional v4 defaults only when migrating
                    if (!raw.Contains("enableClipboardVault")) parsed.enableClipboardVault = defaults.enableClipboardVault;
                    if (!raw.Contains("enableEyeCareCue")) parsed.enableEyeCareCue = defaults.enableEyeCareCue;
                    if (!raw.Contains("showSkillXp")) parsed.showSkillXp = defaults.showSkillXp;
                    if (parsed.projectRules == null) parsed.projectRules = defaults.projectRules;
                    else
                    {
                        foreach (ProjectRule pr in parsed.projectRules)
                            if (string.Equals(pr.matchPattern, "interntraining|testing", StringComparison.OrdinalIgnoreCase))
                                pr.matchPattern = "interntraining";
                    }
                    if (parsed.ignoredApps == null) parsed.ignoredApps = defaults.ignoredApps;
                    else
                    {
                        foreach (string ia in defaults.ignoredApps)
                        {
                            if (!parsed.ignoredApps.Contains(ia)) parsed.ignoredApps.Add(ia);
                        }
                    }
                    if (parsed.ignoredTitleKeywords == null) parsed.ignoredTitleKeywords = defaults.ignoredTitleKeywords;
                    if (parsed.appAliases == null) parsed.appAliases = defaults.appAliases;
                    else
                    {
                        foreach (KeyValuePair<string, string> kv in defaults.appAliases)
                        {
                            if (!parsed.appAliases.ContainsKey(kv.Key)) parsed.appAliases[kv.Key] = kv.Value;
                        }
                    }
                    if (parsed.appCategories == null) parsed.appCategories = defaults.appCategories;
                    else
                    {
                        foreach (KeyValuePair<string, string> kv in defaults.appCategories)
                        {
                            if (!parsed.appCategories.ContainsKey(kv.Key)) parsed.appCategories[kv.Key] = kv.Value;
                        }
                    }
                    return parsed;
                }
            }
            catch { }
            return cfg;
        }

        public void SaveConfig(AppConfig cfg)
        {
            try
            {
                string dir = Path.GetDirectoryName(_configPath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                File.WriteAllText(_configPath, _json.Serialize(cfg), Utf8NoBom);
            }
            catch { }
        }

        public List<NoteItem> LoadNotes()
        {
            if (!File.Exists(_notesPath)) return new List<NoteItem>();
            try
            {
                string raw = File.ReadAllText(_notesPath, Encoding.UTF8).TrimStart('\uFEFF');
                return _json.Deserialize<List<NoteItem>>(raw) ?? new List<NoteItem>();
            }
            catch { return new List<NoteItem>(); }
        }

        public void SaveNotesList(List<NoteItem> notes)
        {
            AtomicWriteText(_notesPath, _json.Serialize(notes ?? new List<NoteItem>()));
        }

        public List<TaskItem> LoadTasks()
        {
            return LoadJsonSafe(Path.Combine(_dataDir, "tasks.json"), delegate { return new List<TaskItem>(); });
        }

        public void SaveTasks(List<TaskItem> tasks)
        {
            AtomicWriteText(Path.Combine(_dataDir, "tasks.json"), _json.Serialize(tasks ?? new List<TaskItem>()));
        }

        public HabitStoreData LoadHabits()
        {
            return LoadJsonSafe(Path.Combine(_dataDir, "habits.json"), delegate { return new HabitStoreData(); });
        }

        public void SaveHabits(HabitStoreData data)
        {
            AtomicWriteText(Path.Combine(_dataDir, "habits.json"), _json.Serialize(data ?? new HabitStoreData()));
        }

        public List<DailyIntentionItem> LoadIntentions()
        {
            return LoadJsonSafe(Path.Combine(_dataDir, "intentions.json"), delegate { return new List<DailyIntentionItem>(); });
        }

        public void SaveIntentions(List<DailyIntentionItem> list)
        {
            AtomicWriteText(Path.Combine(_dataDir, "intentions.json"), _json.Serialize(list ?? new List<DailyIntentionItem>()));
        }

        public List<CalendarSourceConfig> LoadCalendarSources()
        {
            return LoadJsonSafe(Path.Combine(_dataDir, "calendar-sources.json"), delegate { return new List<CalendarSourceConfig>(); });
        }

        public void SaveCalendarSources(List<CalendarSourceConfig> list)
        {
            AtomicWriteText(Path.Combine(_dataDir, "calendar-sources.json"), _json.Serialize(list ?? new List<CalendarSourceConfig>()));
        }

        public List<CalendarEventItem> LoadCalendarEvents()
        {
            return LoadJsonSafe(Path.Combine(_dataDir, "calendar-events.json"), delegate { return new List<CalendarEventItem>(); });
        }

        public void SaveCalendarEvents(List<CalendarEventItem> list)
        {
            AtomicWriteText(Path.Combine(_dataDir, "calendar-events.json"), _json.Serialize(list ?? new List<CalendarEventItem>()));
        }

        public List<LearningQueueItem> LoadLearningQueue()
        {
            return LoadJsonSafe(Path.Combine(_dataDir, "learning-queue.json"), delegate { return new List<LearningQueueItem>(); });
        }

        public void SaveLearningQueue(List<LearningQueueItem> list)
        {
            AtomicWriteText(Path.Combine(_dataDir, "learning-queue.json"), _json.Serialize(list ?? new List<LearningQueueItem>()));
        }

        public List<RenewalReminderItem> LoadRenewals()
        {
            return LoadJsonSafe(Path.Combine(_dataDir, "renewals.json"), delegate { return new List<RenewalReminderItem>(); });
        }

        public void SaveRenewals(List<RenewalReminderItem> list)
        {
            AtomicWriteText(Path.Combine(_dataDir, "renewals.json"), _json.Serialize(list ?? new List<RenewalReminderItem>()));
        }

        public List<SnippetTemplate> LoadSnippets()
        {
            return LoadJsonSafe(Path.Combine(_dataDir, "snippets.json"), delegate { return new List<SnippetTemplate>(); });
        }

        public void SaveSnippets(List<SnippetTemplate> list)
        {
            AtomicWriteText(Path.Combine(_dataDir, "snippets.json"), _json.Serialize(list ?? new List<SnippetTemplate>()));
        }

        public List<ClipboardEntry> LoadClipboardEncrypted()
        {
            string path = Path.Combine(_dataDir, "clipboard.dpapi");
            try
            {
                if (!File.Exists(path)) return new List<ClipboardEntry>();
                byte[] enc = File.ReadAllBytes(path);
                byte[] plain = ProtectedData.Unprotect(enc, null, DataProtectionScope.CurrentUser);
                string raw = Encoding.UTF8.GetString(plain).TrimStart('\uFEFF');
                return _json.Deserialize<List<ClipboardEntry>>(raw) ?? new List<ClipboardEntry>();
            }
            catch { return new List<ClipboardEntry>(); }
        }

        public void SaveClipboardEncrypted(List<ClipboardEntry> entries)
        {
            string path = Path.Combine(_dataDir, "clipboard.dpapi");
            try
            {
                string json = _json.Serialize(entries ?? new List<ClipboardEntry>());
                byte[] plain = Utf8NoBom.GetBytes(json);
                byte[] enc = ProtectedData.Protect(plain, null, DataProtectionScope.CurrentUser);
                AtomicWriteBytes(path, enc);
            }
            catch { }
        }

        private T LoadJsonSafe<T>(string path, Func<T> fallbackFactory) where T : class
        {
            string[] candidates = new[] { path, path + ".bak" };
            foreach (string cand in candidates)
            {
                if (!File.Exists(cand)) continue;
                try
                {
                    string raw = File.ReadAllText(cand, Encoding.UTF8).TrimStart('\uFEFF');
                    if (string.IsNullOrWhiteSpace(raw)) continue;
                    T parsed = _json.Deserialize<T>(raw);
                    if (parsed != null) return parsed;
                }
                catch (Exception ex)
                {
                    AppendLog("Corrupt JSON fallback (" + Path.GetFileName(cand) + "): " + ex.Message);
                    if (string.Equals(cand, path, StringComparison.OrdinalIgnoreCase))
                    {
                        try { File.Copy(path, path + ".corrupt." + DateTime.Now.ToString("yyyyMMddHHmmss"), true); } catch { }
                    }
                }
            }
            return fallbackFactory();
        }

        public void AtomicWriteText(string path, string content)
        {
            AtomicWriteBytes(path, Utf8NoBom.GetBytes(content ?? ""));
        }

        public void AtomicWriteBytes(string path, byte[] bytes)
        {
            try
            {
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                string tmp = path + ".tmp";
                string bak = path + ".bak";
                File.WriteAllBytes(tmp, bytes ?? new byte[0]);
                if (File.Exists(path))
                {
                    try { File.Replace(tmp, path, bak, true); }
                    catch
                    {
                        File.Delete(path);
                        File.Move(tmp, path);
                    }
                }
                else
                {
                    File.Move(tmp, path);
                }
            }
            catch { }
        }

        public string GetDailyPath(string dateStr) { return Path.Combine(_dataDir, "daily", dateStr + ".json"); }
        public string GetRawPath(string dateStr) { return Path.Combine(_dataDir, "raw", dateStr + ".jsonl"); }

        public void SaveGitHubToken(string rawToken)
        {
            string path = Path.Combine(_dataDir, "gh_token.dpapi");
            try
            {
                if (string.IsNullOrWhiteSpace(rawToken))
                {
                    if (File.Exists(path)) File.Delete(path);
                    return;
                }
                byte[] plain = Encoding.UTF8.GetBytes(rawToken.Trim());
                byte[] enc = ProtectedData.Protect(plain, null, DataProtectionScope.CurrentUser);
                File.WriteAllBytes(path, enc);
            }
            catch { }
        }

        public string LoadGitHubToken()
        {
            string path = Path.Combine(_dataDir, "gh_token.dpapi");
            try
            {
                if (!File.Exists(path)) return "";
                byte[] enc = File.ReadAllBytes(path);
                byte[] plain = ProtectedData.Unprotect(enc, null, DataProtectionScope.CurrentUser);
                return Encoding.UTF8.GetString(plain).Trim();
            }
            catch { return ""; }
        }

        public string GetGitHubTokenHint()
        {
            string tok = LoadGitHubToken();
            if (string.IsNullOrEmpty(tok)) return "";
            if (tok.Length <= 8) return "Configured";
            return tok.Substring(0, 4) + "••••" + tok.Substring(tok.Length - 4);
        }

        public Dictionary<string, object> LoadGitHubCache()
        {
            string path = Path.Combine(_dataDir, "github-cache.json");
            if (!File.Exists(path)) return null;
            try
            {
                string raw = File.ReadAllText(path, Encoding.UTF8).TrimStart('\uFEFF');
                return _json.Deserialize<Dictionary<string, object>>(raw);
            }
            catch { return null; }
        }

        public void SaveGitHubCache(Dictionary<string, object> data)
        {
            if (data == null) return;
            try
            {
                string path = Path.Combine(_dataDir, "github-cache.json");
                File.WriteAllText(path, _json.Serialize(data), Utf8NoBom);
            }
            catch { }
        }

        public void AppendRawEvent(string dateStr, string eventType, string app, string proc, string title, string tsIso)
        {
            try
            {
                var payload = new Dictionary<string, object>();
                payload["ts"] = tsIso;
                payload["event"] = eventType;
                payload["app"] = app ?? "";
                payload["proc"] = proc ?? "";
                payload["title"] = title ?? "";
                File.AppendAllText(GetRawPath(dateStr), _json.Serialize(payload) + Environment.NewLine, Utf8NoBom);
            }
            catch { }
        }

        public void SaveDaily(DailySummary summary)
        {
            if (summary == null || string.IsNullOrEmpty(summary.date)) return;
            try
            {
                string path = GetDailyPath(summary.date);
                string tmp = path + ".tmp";
                File.WriteAllText(tmp, _json.Serialize(summary), Utf8NoBom);
                if (File.Exists(path)) File.Delete(path);
                File.Move(tmp, path);
            }
            catch { }
        }

        public DailySummary LoadDaily(string dateStr)
        {
            string path = GetDailyPath(dateStr);
            if (!File.Exists(path)) return null;
            try
            {
                string raw = File.ReadAllText(path, Encoding.UTF8).TrimStart('\uFEFF');
                return NormalizeDaily(_json.Deserialize<DailySummary>(raw));
            }
            catch { return null; }
        }

        private static DailySummary NormalizeDaily(DailySummary ds)
        {
            if (ds == null) return null;
            if (ds.apps == null) ds.apps = new Dictionary<string, AppStats>(StringComparer.OrdinalIgnoreCase);
            else ds.apps = new Dictionary<string, AppStats>(ds.apps, StringComparer.OrdinalIgnoreCase);

            var cleanWins = new Dictionary<string, WindowStats>(StringComparer.OrdinalIgnoreCase);
            if (ds.windows != null)
            {
                foreach (KeyValuePair<string, WindowStats> kv in ds.windows)
                {
                    WindowStats ex;
                    if (cleanWins.TryGetValue(kv.Key, out ex))
                    {
                        ex.activeSeconds += kv.Value.activeSeconds;
                        ex.focusCount += kv.Value.focusCount;
                        ex.clicks += kv.Value.clicks;
                        ex.keystrokes += kv.Value.keystrokes;
                    }
                    else cleanWins[kv.Key] = kv.Value;
                }
            }
            ds.windows = cleanWins;
            return ds;
        }

        public List<DailySummary> LoadAllDaily(DailySummary liveToday)
        {
            var map = new SortedDictionary<string, DailySummary>(StringComparer.Ordinal);
            string dailyDir = Path.Combine(_dataDir, "daily");
            if (Directory.Exists(dailyDir))
            {
                foreach (string file in Directory.GetFiles(dailyDir, "????-??-??.json"))
                {
                    try
                    {
                        string raw = File.ReadAllText(file, Encoding.UTF8).TrimStart('\uFEFF');
                        DailySummary ds = NormalizeDaily(_json.Deserialize<DailySummary>(raw));
                        if (ds != null && !string.IsNullOrEmpty(ds.date)) map[ds.date] = ds;
                    }
                    catch { }
                }
            }
            if (liveToday != null && !string.IsNullOrEmpty(liveToday.date)) map[liveToday.date] = liveToday;
            return new List<DailySummary>(map.Values);
        }

        public void AppendLog(string message)
        {
            try
            {
                string line = string.Format("[{0}] {1}{2}", DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"), message, Environment.NewLine);
                File.AppendAllText(Path.Combine(_dataDir, "desktop.log"), line, Utf8NoBom);
            }
            catch { }
        }

        public static StreakSummary ComputeStreaks(List<DailySummary> days, double goalHours, string todayStr, bool workdaysOnly)
        {
            StreakSummary result = new StreakSummary();
            HashSet<string> activeDates = new HashSet<string>(StringComparer.Ordinal);
            HashSet<string> goalDates = new HashSet<string>(StringComparer.Ordinal);
            int goalSec = (int)Math.Round(goalHours * 3600.0);

            foreach (DailySummary d in days)
            {
                if (d.activeSeconds >= 60) activeDates.Add(d.date);
                if (d.activeSeconds >= goalSec) goalDates.Add(d.date);
            }

            result.activeDaysCount = activeDates.Count;
            result.activity = CalcStreakPair(activeDates, todayStr, workdaysOnly);
            result.goal = CalcStreakPair(goalDates, todayStr, workdaysOnly);
            return result;
        }

        private static bool IsWeekend(DateTime d)
        {
            return d.DayOfWeek == DayOfWeek.Saturday || d.DayOfWeek == DayOfWeek.Sunday;
        }

        private static bool OnlyWeekendsBetween(DateTime prev, DateTime cur)
        {
            DateTime p = prev.AddDays(1);
            while (p < cur)
            {
                if (!IsWeekend(p)) return false;
                p = p.AddDays(1);
            }
            return cur > prev;
        }

        private static StreakPair CalcStreakPair(HashSet<string> dateSet, string todayStr, bool workdaysOnly)
        {
            StreakPair pair = new StreakPair();
            if (dateSet.Count == 0) return pair;
            List<string> sorted = new List<string>(dateSet);
            sorted.Sort(StringComparer.Ordinal);

            int longest = 0, run = 0;
            DateTime prev = DateTime.MinValue;
            foreach (string s in sorted)
            {
                DateTime cur;
                if (!DateTime.TryParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out cur)) continue;
                if (prev != DateTime.MinValue && ((int)(cur - prev).TotalDays == 1 || (workdaysOnly && OnlyWeekendsBetween(prev, cur))))
                    run++;
                else run = 1;
                if (run > longest) longest = run;
                prev = cur;
            }
            pair.longest = longest;

            DateTime refDate;
            if (!DateTime.TryParseExact(todayStr, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out refDate))
                refDate = DateTime.Today;

            DateTime cursor = refDate;
            int skipBack = 0;
            while (!dateSet.Contains(cursor.ToString("yyyy-MM-dd")) && skipBack < 4)
            {
                if (cursor == refDate || (workdaysOnly && IsWeekend(cursor)))
                {
                    cursor = cursor.AddDays(-1);
                    skipBack++;
                }
                else break;
            }
            if (!dateSet.Contains(cursor.ToString("yyyy-MM-dd"))) { pair.current = 0; return pair; }

            int current = 0;
            int safety = 0;
            while (safety++ < 4000)
            {
                string key = cursor.ToString("yyyy-MM-dd");
                if (dateSet.Contains(key))
                {
                    current++;
                    cursor = cursor.AddDays(-1);
                }
                else if (workdaysOnly && IsWeekend(cursor))
                {
                    cursor = cursor.AddDays(-1);
                }
                else break;
            }
            pair.current = current;
            return pair;
        }

        public static string BuildCsvExport(List<DailySummary> days, double goalHours)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("Date,BootTime,FirstSeen,LastSeen,ShutdownTime,ActiveSeconds,ExtraSeconds,IdleSeconds,TotalClicks,Keystrokes,AppSwitches,TopApp");
            int goalSec = (int)Math.Round(goalHours * 3600.0);
            foreach (DailySummary d in days)
            {
                int clicks = d.totalLeftClicks + d.totalRightClicks + d.totalMiddleClicks;
                int extra = Math.Max(0, d.activeSeconds - goalSec);
                sb.AppendLine(string.Format(
                    "{0},{1},{2},{3},{4},{5},{6},{7},{8},{9},{10},\"{11}\"",
                    d.date, d.bootTime ?? "", d.firstSeen ?? "", d.lastSeen ?? "", d.shutdownTime ?? "",
                    d.activeSeconds, extra, d.idleSeconds, clicks, d.totalKeystrokes, d.totalAppSwitches,
                    GetTopAppName(d).Replace("\"", "\"\"")
                ));
            }
            return sb.ToString();
        }

        public static string GetTopAppName(DailySummary d)
        {
            if (d == null || d.apps == null || d.apps.Count == 0) return "-";
            string best = "-";
            int bestSec = -1;
            foreach (AppStats a in d.apps.Values)
            {
                if (a.activeSeconds > bestSec) { bestSec = a.activeSeconds; best = a.appName; }
            }
            return best;
        }
    }
}
