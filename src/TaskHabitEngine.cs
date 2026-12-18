using System;
using System.Collections.Generic;
using System.Globalization;

namespace WorklogDesktop
{
    /// <summary>
    /// Thread-safe Tasks (Micro-Kanban), Top-3 Daily Intentions, Everyday Habits,
    /// deterministic Upskill Skill-XP Tree, Evening Reading Queue, and Local Renewal Radar.
    /// </summary>
    public sealed class TaskHabitEngine
    {
        private readonly StorageService _storage;
        private readonly object _lock = new object();

        private List<TaskItem> _tasks;
        private HabitStoreData _habits;
        private List<DailyIntentionItem> _intentions;
        private List<LearningQueueItem> _learningQueue;
        private List<RenewalReminderItem> _renewals;
        private string _activeTaskId = "";

        public TaskHabitEngine(StorageService storage)
        {
            _storage = storage;
            _tasks = _storage.LoadTasks();
            _habits = _storage.LoadHabits();
            _intentions = _storage.LoadIntentions();
            _learningQueue = _storage.LoadLearningQueue();
            _renewals = _storage.LoadRenewals();
            EnsureDefaultHabits();
        }

        private void EnsureDefaultHabits()
        {
            if (_habits.definitions != null && _habits.definitions.Count > 0) return;
            _habits.definitions = new List<HabitDefinition>
            {
                new HabitDefinition { id = "hab-water", name = "Hydration (250ml)", cadence = "daily", type = "counter", targetCount = 8, autoRule = "", active = true },
                new HabitDefinition { id = "hab-eyes", name = "20-20-20 Eye Care", cadence = "daily", type = "auto", targetCount = 6, autoRule = "eye_breaks", active = true },
                new HabitDefinition { id = "hab-am-focus", name = "Zero Drift Before 13:00", cadence = "workdays", type = "auto", targetCount = 1, autoRule = "zero_am_distraction", active = true },
                new HabitDefinition { id = "hab-upskill", name = "Daily Upskill Study (30m)", cadence = "daily", type = "boolean", targetCount = 1, autoRule = "", active = true },
                new HabitDefinition { id = "hab-shutdown", name = "Clean EOD Shutdown", cadence = "workdays", type = "boolean", targetCount = 1, autoRule = "", active = true }
            };
            _storage.SaveHabits(_habits);
        }

        public string GetActiveTaskId()
        {
            lock (_lock) { return _activeTaskId ?? ""; }
        }

        public void AddTrackedSecondsToActiveTask(int stepSec)
        {
            if (stepSec <= 0) return;
            lock (_lock)
            {
                if (string.IsNullOrEmpty(_activeTaskId)) return;
                foreach (TaskItem t in _tasks)
                {
                    if (string.Equals(t.id, _activeTaskId, StringComparison.Ordinal))
                    {
                        t.trackedSeconds += stepSec;
                        break;
                    }
                }
            }
        }

        public void SaveNow()
        {
            lock (_lock)
            {
                _storage.SaveTasks(_tasks);
                _storage.SaveHabits(_habits);
            }
        }

        // --- TOP-3 DAILY INTENTIONS ---
        public List<DailyIntentionItem> GetIntentionsForDate(string dateStr)
        {
            lock (_lock)
            {
                var list = new List<DailyIntentionItem>();
                foreach (DailyIntentionItem it in _intentions)
                    if (string.Equals(it.date, dateStr, StringComparison.Ordinal)) list.Add(it);
                return list;
            }
        }

        public List<DailyIntentionItem> GetCarryOverCandidates(string todayStr)
        {
            lock (_lock)
            {
                var res = new List<DailyIntentionItem>();
                string yest = DateTime.Today.AddDays(-1).ToString("yyyy-MM-dd");
                bool todayHasItems = false;
                foreach (DailyIntentionItem it in _intentions)
                    if (string.Equals(it.date, todayStr, StringComparison.Ordinal)) todayHasItems = true;
                if (todayHasItems) return res;

                foreach (DailyIntentionItem it in _intentions)
                    if (string.Equals(it.date, yest, StringComparison.Ordinal) && !it.done) res.Add(it);
                return res;
            }
        }

        public DailyIntentionItem SaveIntention(string id, string dateStr, string text, string project, string linkedTaskId, bool? done)
        {
            lock (_lock)
            {
                string d = string.IsNullOrWhiteSpace(dateStr) ? DateTime.Now.ToString("yyyy-MM-dd") : dateStr;
                DailyIntentionItem item = null;
                if (!string.IsNullOrEmpty(id))
                {
                    foreach (DailyIntentionItem ex in _intentions)
                        if (string.Equals(ex.id, id, StringComparison.Ordinal)) { item = ex; break; }
                }
                if (item == null)
                {
                    int todayCount = 0;
                    foreach (DailyIntentionItem ex in _intentions)
                        if (string.Equals(ex.date, d, StringComparison.Ordinal)) todayCount++;
                    if (todayCount >= 3) return null; // Intentional Top-3 cap
                    item = new DailyIntentionItem
                    {
                        id = "int-" + Guid.NewGuid().ToString("N").Substring(0, 8),
                        date = d,
                        text = (text ?? "").Trim(),
                        project = (project ?? "").Trim(),
                        linkedTaskId = linkedTaskId ?? "",
                        done = false
                    };
                    _intentions.Add(item);
                }
                else
                {
                    if (text != null) item.text = text.Trim();
                    if (project != null) item.project = project.Trim();
                    if (done.HasValue)
                    {
                        item.done = done.Value;
                        item.completedAt = done.Value ? DateTime.Now.ToString("HH:mm") : "";
                    }
                }
                PruneOldIntentions();
                _storage.SaveIntentions(_intentions);
                return item;
            }
        }

        public void DeleteIntention(string id)
        {
            lock (_lock)
            {
                _intentions.RemoveAll(delegate(DailyIntentionItem i) { return string.Equals(i.id, id, StringComparison.Ordinal); });
                _storage.SaveIntentions(_intentions);
            }
        }

        private void PruneOldIntentions()
        {
            string cutoff = DateTime.Today.AddDays(-60).ToString("yyyy-MM-dd");
            _intentions.RemoveAll(delegate(DailyIntentionItem i) { return string.Compare(i.date, cutoff, StringComparison.Ordinal) < 0; });
        }

        // --- TASKS MICRO-KANBAN ---
        public TaskItem SaveTask(string id, string title, string description, string status, string priority, string project, string tag, int estimatedMin, string dueDate, string linkedBranch)
        {
            lock (_lock)
            {
                TaskItem t = null;
                if (!string.IsNullOrEmpty(id))
                {
                    foreach (TaskItem ex in _tasks)
                        if (string.Equals(ex.id, id, StringComparison.Ordinal)) { t = ex; break; }
                }
                string nowIso = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss");
                if (t == null)
                {
                    t = new TaskItem
                    {
                        id = "tsk-" + Guid.NewGuid().ToString("N").Substring(0, 8),
                        title = string.IsNullOrWhiteSpace(title) ? "Untitled Task" : title.Trim(),
                        description = (description ?? "").Trim(),
                        status = string.IsNullOrWhiteSpace(status) ? "today" : status.Trim().ToLowerInvariant(),
                        priority = string.IsNullOrWhiteSpace(priority) ? "P2" : priority.Trim().ToUpperInvariant(),
                        project = (project ?? "").Trim(),
                        tag = (tag ?? "").Trim(),
                        dueDate = (dueDate ?? "").Trim(),
                        estimatedMinutes = Math.Max(0, estimatedMin),
                        trackedSeconds = 0,
                        subtasks = new List<SubTaskItem>(),
                        linkedBranch = (linkedBranch ?? "").Trim(),
                        createdAt = nowIso,
                        completedAt = ""
                    };
                    if (t.status == "done") t.completedAt = nowIso;
                    _tasks.Insert(0, t);
                }
                else
                {
                    if (title != null && !string.IsNullOrWhiteSpace(title)) t.title = title.Trim();
                    if (description != null) t.description = description.Trim();
                    if (!string.IsNullOrEmpty(status))
                    {
                        t.status = status.Trim().ToLowerInvariant();
                        if (t.status == "done" && string.IsNullOrEmpty(t.completedAt)) t.completedAt = nowIso;
                        else if (t.status != "done") t.completedAt = "";
                        if (t.status == "done" && string.Equals(_activeTaskId, t.id, StringComparison.Ordinal)) _activeTaskId = "";
                    }
                    if (!string.IsNullOrEmpty(priority)) t.priority = priority.Trim().ToUpperInvariant();
                    if (project != null) t.project = project.Trim();
                    if (tag != null) t.tag = tag.Trim();
                    if (estimatedMin >= 0) t.estimatedMinutes = estimatedMin;
                    if (dueDate != null) t.dueDate = dueDate.Trim();
                    if (linkedBranch != null) t.linkedBranch = linkedBranch.Trim();
                }
                _storage.SaveTasks(_tasks);
                return t;
            }
        }

        public void SetActiveFocusTask(string taskId)
        {
            lock (_lock)
            {
                if (string.IsNullOrEmpty(taskId)) { _activeTaskId = ""; return; }
                foreach (TaskItem t in _tasks)
                {
                    if (string.Equals(t.id, taskId, StringComparison.Ordinal))
                    {
                        _activeTaskId = t.id;
                        if (t.status == "inbox" || t.status == "today")
                        {
                            t.status = "doing";
                            _storage.SaveTasks(_tasks);
                        }
                        return;
                    }
                }
            }
        }

        public void DeleteTask(string id)
        {
            lock (_lock)
            {
                if (string.Equals(_activeTaskId, id, StringComparison.Ordinal)) _activeTaskId = "";
                _tasks.RemoveAll(delegate(TaskItem t) { return string.Equals(t.id, id, StringComparison.Ordinal); });
                _storage.SaveTasks(_tasks);
            }
        }

        public List<TaskItem> GetTasksSnapshot()
        {
            lock (_lock) { return new List<TaskItem>(_tasks); }
        }

        // --- HABITS ---
        public void SetHabitCount(string habitId, string dateStr, int countOrDelta, bool isDelta)
        {
            lock (_lock)
            {
                string d = string.IsNullOrWhiteSpace(dateStr) ? DateTime.Now.ToString("yyyy-MM-dd") : dateStr;
                HabitDayLog log = FindOrCreateHabitLog(d);
                int cur = log.counts.ContainsKey(habitId) ? log.counts[habitId] : 0;
                int next = isDelta ? Math.Max(0, cur + countOrDelta) : Math.Max(0, countOrDelta);
                log.counts[habitId] = next;
                _storage.SaveHabits(_habits);
            }
        }

        public int GetHabitCountToday(string habitId)
        {
            lock (_lock)
            {
                string today = DateTime.Now.ToString("yyyy-MM-dd");
                foreach (HabitDayLog l in _habits.logs)
                    if (string.Equals(l.date, today, StringComparison.Ordinal) && l.counts != null && l.counts.ContainsKey(habitId))
                        return l.counts[habitId];
                return 0;
            }
        }

        public HabitDefinition AddHabitDefinition(string name, string cadence, string type, int targetCount)
        {
            lock (_lock)
            {
                var h = new HabitDefinition
                {
                    id = "hab-" + Guid.NewGuid().ToString("N").Substring(0, 8),
                    name = string.IsNullOrWhiteSpace(name) ? "New Habit" : name.Trim(),
                    cadence = string.IsNullOrWhiteSpace(cadence) ? "daily" : cadence.Trim().ToLowerInvariant(),
                    type = string.IsNullOrWhiteSpace(type) ? "boolean" : type.Trim().ToLowerInvariant(),
                    targetCount = Math.Max(1, targetCount),
                    autoRule = "",
                    active = true
                };
                _habits.definitions.Add(h);
                _storage.SaveHabits(_habits);
                return h;
            }
        }

        public void DeleteHabitDefinition(string id)
        {
            lock (_lock)
            {
                _habits.definitions.RemoveAll(delegate(HabitDefinition h) { return string.Equals(h.id, id, StringComparison.Ordinal); });
                _storage.SaveHabits(_habits);
            }
        }

        private HabitDayLog FindOrCreateHabitLog(string dateStr)
        {
            foreach (HabitDayLog l in _habits.logs)
            {
                if (string.Equals(l.date, dateStr, StringComparison.Ordinal))
                {
                    if (l.counts == null) l.counts = new Dictionary<string, int>();
                    return l;
                }
            }
            var created = new HabitDayLog { date = dateStr, counts = new Dictionary<string, int>() };
            _habits.logs.Add(created);
            if (_habits.logs.Count > 120) _habits.logs.Sort(delegate(HabitDayLog a, HabitDayLog b) { return string.Compare(b.date, a.date, StringComparison.Ordinal); });
            if (_habits.logs.Count > 120) _habits.logs = _habits.logs.GetRange(0, 120);
            return created;
        }

        public Dictionary<string, object> BuildHabitsPayload(string todayStr)
        {
            lock (_lock)
            {
                HabitDayLog todayLog = null;
                foreach (HabitDayLog l in _habits.logs)
                    if (string.Equals(l.date, todayStr, StringComparison.Ordinal)) { todayLog = l; break; }

                int completedToday = 0, activeDefs = 0;
                var items = new List<Dictionary<string, object>>();
                foreach (HabitDefinition h in _habits.definitions)
                {
                    if (!h.active) continue;
                    activeDefs++;
                    int cnt = (todayLog != null && todayLog.counts != null && todayLog.counts.ContainsKey(h.id)) ? todayLog.counts[h.id] : 0;
                    bool done = cnt >= Math.Max(1, h.targetCount);
                    if (done) completedToday++;
                    items.Add(new Dictionary<string, object>
                    {
                        { "id", h.id },
                        { "name", h.name },
                        { "cadence", h.cadence },
                        { "type", h.type },
                        { "targetCount", Math.Max(1, h.targetCount) },
                        { "autoRule", h.autoRule ?? "" },
                        { "count", cnt },
                        { "done", done }
                    });
                }

                // 7-day consistency percentage
                int totalChecks = 0, totalTargets = 0;
                for (int d = 0; d < 7; d++)
                {
                    DateTime dt = DateTime.Today.AddDays(-d);
                    string ds = dt.ToString("yyyy-MM-dd");
                    bool weekend = dt.DayOfWeek == DayOfWeek.Saturday || dt.DayOfWeek == DayOfWeek.Sunday;
                    HabitDayLog log = null;
                    foreach (HabitDayLog l in _habits.logs) if (l.date == ds) { log = l; break; }
                    foreach (HabitDefinition h in _habits.definitions)
                    {
                        if (!h.active) continue;
                        if (weekend && h.cadence == "workdays") continue;
                        totalTargets++;
                        int cnt = (log != null && log.counts != null && log.counts.ContainsKey(h.id)) ? log.counts[h.id] : 0;
                        if (cnt >= Math.Max(1, h.targetCount)) totalChecks++;
                    }
                }
                int consistency7d = totalTargets > 0 ? (int)Math.Round(100.0 * totalChecks / totalTargets) : 0;

                return new Dictionary<string, object>
                {
                    { "items", items },
                    { "completedToday", completedToday },
                    { "totalToday", activeDefs },
                    { "consistency7dPct", consistency7d }
                };
            }
        }

        // --- LEARNING QUEUE & RENEWAL RADAR ---
        public LearningQueueItem SaveLearningItem(string id, string title, string url, string tag, int estMinutes, bool? done)
        {
            lock (_lock)
            {
                LearningQueueItem item = null;
                if (!string.IsNullOrEmpty(id))
                    foreach (LearningQueueItem ex in _learningQueue) if (ex.id == id) { item = ex; break; }

                if (item == null)
                {
                    item = new LearningQueueItem
                    {
                        id = "lrn-" + Guid.NewGuid().ToString("N").Substring(0, 8),
                        title = string.IsNullOrWhiteSpace(title) ? (url ?? "Study Article") : title.Trim(),
                        url = (url ?? "").Trim(),
                        tag = string.IsNullOrWhiteSpace(tag) ? "#upskill" : tag.Trim(),
                        estMinutes = Math.Max(5, estMinutes <= 0 ? 15 : estMinutes),
                        done = false,
                        addedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm"),
                        completedAt = ""
                    };
                    _learningQueue.Insert(0, item);
                }
                else
                {
                    if (title != null) item.title = title.Trim();
                    if (done.HasValue)
                    {
                        item.done = done.Value;
                        item.completedAt = done.Value ? DateTime.Now.ToString("yyyy-MM-dd HH:mm") : "";
                    }
                }
                _storage.SaveLearningQueue(_learningQueue);
                return item;
            }
        }

        public void DeleteLearningItem(string id)
        {
            lock (_lock)
            {
                _learningQueue.RemoveAll(delegate(LearningQueueItem x) { return x.id == id; });
                _storage.SaveLearningQueue(_learningQueue);
            }
        }

        public List<LearningQueueItem> GetLearningQueueSnapshot()
        {
            lock (_lock) { return new List<LearningQueueItem>(_learningQueue); }
        }

        public RenewalReminderItem SaveRenewal(string id, string title, string dueDate, string cadence, int leadDays, string notes, bool? paid)
        {
            lock (_lock)
            {
                RenewalReminderItem item = null;
                if (!string.IsNullOrEmpty(id))
                    foreach (RenewalReminderItem ex in _renewals) if (ex.id == id) { item = ex; break; }

                if (item == null)
                {
                    item = new RenewalReminderItem
                    {
                        id = "ren-" + Guid.NewGuid().ToString("N").Substring(0, 8),
                        title = string.IsNullOrWhiteSpace(title) ? "Reminder" : title.Trim(),
                        dueDate = string.IsNullOrWhiteSpace(dueDate) ? DateTime.Today.AddDays(7).ToString("yyyy-MM-dd") : dueDate.Trim(),
                        cadence = string.IsNullOrWhiteSpace(cadence) ? "monthly" : cadence.Trim().ToLowerInvariant(),
                        leadDays = Math.Max(1, leadDays <= 0 ? 5 : leadDays),
                        notes = (notes ?? "").Trim(),
                        paid = false
                    };
                    _renewals.Add(item);
                }
                else
                {
                    if (paid.HasValue && paid.Value)
                    {
                        DateTime dt;
                        if (DateTime.TryParseExact(item.dueDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out dt))
                        {
                            if (item.cadence == "monthly") { item.dueDate = dt.AddMonths(1).ToString("yyyy-MM-dd"); item.paid = false; }
                            else if (item.cadence == "yearly") { item.dueDate = dt.AddYears(1).ToString("yyyy-MM-dd"); item.paid = false; }
                            else item.paid = true;
                        }
                        else item.paid = true;
                    }
                    else if (paid.HasValue) item.paid = paid.Value;
                    if (title != null) item.title = title.Trim();
                }
                _storage.SaveRenewals(_renewals);
                return item;
            }
        }

        public void DeleteRenewal(string id)
        {
            lock (_lock)
            {
                _renewals.RemoveAll(delegate(RenewalReminderItem r) { return r.id == id; });
                _storage.SaveRenewals(_renewals);
            }
        }

        public List<Dictionary<string, object>> GetRenewalsWithUrgency()
        {
            lock (_lock)
            {
                var list = new List<Dictionary<string, object>>();
                DateTime today = DateTime.Today;
                foreach (RenewalReminderItem r in _renewals)
                {
                    DateTime dt;
                    int daysLeft = 999;
                    if (DateTime.TryParseExact(r.dueDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out dt))
                        daysLeft = (int)(dt.Date - today).TotalDays;
                    bool urgent = !r.paid && daysLeft <= Math.Max(1, r.leadDays);
                    list.Add(new Dictionary<string, object>
                    {
                        { "id", r.id },
                        { "title", r.title },
                        { "dueDate", r.dueDate },
                        { "cadence", r.cadence },
                        { "leadDays", r.leadDays },
                        { "notes", r.notes ?? "" },
                        { "paid", r.paid },
                        { "daysLeft", daysLeft },
                        { "urgent", urgent }
                    });
                }
                list.Sort(delegate(Dictionary<string, object> a, Dictionary<string, object> b) { return ((int)a["daysLeft"]).CompareTo((int)b["daysLeft"]); });
                return list;
            }
        }

        // --- DETERMINISTIC UPSKILL SKILL TREE ---
        public List<SkillNode> ComputeSkillTree(List<DailySummary> days, AppConfig cfg, Dictionary<string, object> githubSnap, List<NoteItem> notes)
        {
            int codingSec = 0, designDocsSec = 0, devOpsSec = 0, studySec = 0;
            foreach (DailySummary d in days)
            {
                if (d.apps == null) continue;
                foreach (AppStats a in d.apps.Values)
                {
                    string n = (a.appName ?? "").ToLowerInvariant();
                    string cat = DailyReportAnalyzer.ResolveEffectiveCategory(cfg, a.appName, "");
                    if (n.Contains("terminal") || n.Contains("powershell") || n.Contains("docker") || n.Contains("dbeaver") || n.Contains("github"))
                        devOpsSec += a.activeSeconds;
                    else if (cat == "Coding & DevTools")
                        codingSec += a.activeSeconds;
                    else if (cat == "Design" || cat == "Notes & Docs" || cat == "Browser")
                        designDocsSec += a.activeSeconds;
                }
            }

            int ghCommits = 0, ghPrs = 0;
            if (githubSnap != null && githubSnap.ContainsKey("stats"))
            {
                var st = githubSnap["stats"] as Dictionary<string, object>;
                if (st != null)
                {
                    ghCommits = Convert.ToInt32(st.ContainsKey("totalCommitsYear") ? st["totalCommitsYear"] : 0);
                    ghPrs = Convert.ToInt32(st.ContainsKey("totalPRsYear") ? st["totalPRsYear"] : 0);
                }
            }

            int doneTasks = 0, tilNotes = 0, studyDone = 0;
            lock (_lock)
            {
                foreach (TaskItem t in _tasks)
                {
                    if (t.status == "done")
                    {
                        doneTasks++;
                        if ((t.tag ?? "").IndexOf("learn", StringComparison.OrdinalIgnoreCase) >= 0) studyDone++;
                    }
                }
                foreach (LearningQueueItem q in _learningQueue) if (q.done) studySec += q.estMinutes * 60;
            }
            if (notes != null)
            {
                foreach (NoteItem n in notes)
                    if (((n.content ?? "") + " " + (n.tag ?? "")).IndexOf("#til", StringComparison.OrdinalIgnoreCase) >= 0) tilNotes++;
            }

            int habitChecks = 0;
            lock (_lock)
            {
                foreach (HabitDayLog l in _habits.logs)
                    if (l.counts != null) foreach (int v in l.counts.Values) if (v > 0) habitChecks++;
            }

            return new List<SkillNode>
            {
                BuildNode("Core Engineering & Coding", (codingSec / 60) * 2 + doneTasks * 30 + ghCommits * 10, "#8b5cf6", (codingSec / 3600) + "h deep IDE · " + doneTasks + " shipped tasks"),
                BuildNode("DevOps, Git & Tooling", (devOpsSec / 60) * 2 + ghPrs * 45 + ghCommits * 12, "#38bdf8", (devOpsSec / 3600) + "h CLI/Docker/DB · " + ghPrs + " PRs"),
                BuildNode("Architecture & Upskilling", (studySec / 60) * 3 + tilNotes * 45 + studyDone * 50 + (designDocsSec / 180), "#34d399", tilNotes + " #til notes · " + (studySec / 60) + "m study"),
                BuildNode("Consistency & Craft", habitChecks * 20, "#fbbf24", habitChecks + " daily habit check-ins")
            };
        }

        private static SkillNode BuildNode(string name, int xp, string color, string summary)
        {
            xp = Math.Max(0, xp);
            int level = 1;
            int prevFloor = 0;
            int nextCap = 250;
            while (xp >= nextCap && level < 99)
            {
                level++;
                prevFloor = nextCap;
                nextCap += level * 250;
            }
            int span = Math.Max(1, nextCap - prevFloor);
            int pct = (int)Math.Max(4, Math.Min(100, Math.Round(100.0 * (xp - prevFloor) / span)));
            return new SkillNode
            {
                name = name,
                level = level,
                xp = xp,
                nextLevelXp = nextCap,
                progressPct = pct,
                color = color,
                summary = summary
            };
        }
    }
}
