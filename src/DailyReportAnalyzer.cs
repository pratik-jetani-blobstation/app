using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace WorklogDesktop
{
    public static class DailyReportAnalyzer
    {
        private static readonly string[] WasteKeywords =
        {
            "youtube", "shorts", "reels", "netflix", "prime video", "hotstar", "disney+", "jiocinema",
            "instagram", "facebook", "twitter", "x.com", "reddit", "tiktok", "twitch", "9gag",
            "cricbuzz", "espn", "spotify", "steam", "epic games", "valorant", "bgmi", "chess.com"
        };

        private static readonly string[] WorkBrowserKeywords =
        {
            "localhost", "127.0.0.1", "github", "gitlab", "bitbucket", "stackoverflow", "stackexchange",
            "docs.", "learn.microsoft", "developer.", "devdocs", "figma", "notion", "linear", "jira",
            "confluence", "postman", "swagger", "chatgpt", "claude", "gemini", "antigravity", "openai",
            "aws", "azure", "gcp", "vercel", "netlify", "supabase", "firebase", "docker", "kubernetes",
            "pull request", "issue", "commit", "console", "portal", "dashboard", "admin", "api", "nuget", "npmjs", "pypi"
        };

        private static readonly string[] CodingHints =
        {
            "code", "cursor", "antigravity", "terminal", "powershell", "pwsh", "postman", "dbeaver",
            "github", "docker", "studio", "pycharm", "intellij", "rider", "webstorm", "sublime",
            "neovim", "vim", "git", "cmd", "wsl", "datagrip", "insomnia", "bruno"
        };

        private static readonly string[] CallHints =
        {
            "teams", "slack", "discord", "zoom", "outlook", "whatsapp", "meet", "olk"
        };

        private static readonly string[] SystemHints =
        {
            "explorer", "calculator", "snipping", "taskmgr", "settings", "notepad"
        };

        public static bool IsDistraction(string app, string title, string category)
        {
            if (string.Equals(category, "Entertainment", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(category, "Entertainment / Social", StringComparison.OrdinalIgnoreCase))
                return true;
            string hay = ((app ?? "") + " " + (title ?? "")).ToLowerInvariant();
            foreach (string kw in WasteKeywords)
            {
                if (hay.Contains(kw)) return true;
            }
            return false;
        }

        public static string ResolveEffectiveCategory(AppConfig cfg, string app, string title)
        {
            string appLow = (app ?? "").ToLowerInvariant();
            string titleLow = (title ?? "").ToLowerInvariant();

            if (IsDistraction(app, title, "")) return "Entertainment / Social";

            bool isBrowser = appLow.Contains("chrome") || appLow.Contains("edge") || appLow.Contains("brave") ||
                             appLow.Contains("firefox") || appLow.Contains("tor-browser") || appLow.Contains("arc") || appLow.Contains("opera");
            if (isBrowser)
            {
                foreach (string wk in WorkBrowserKeywords)
                {
                    if (titleLow.Contains(wk)) return "Work Research";
                }
                return "General Browsing";
            }

            if (cfg != null && cfg.appCategories != null && !string.IsNullOrEmpty(app) && cfg.appCategories.ContainsKey(app))
            {
                string c = cfg.appCategories[app];
                if (!string.Equals(c, "Other", StringComparison.OrdinalIgnoreCase) && !string.Equals(c, "Browser", StringComparison.OrdinalIgnoreCase))
                    return c == "Coding" ? "Coding & DevTools" : (c == "Chat" ? "Meetings & Calls" : c);
            }

            foreach (string h in CodingHints) { if (appLow.Contains(h)) return "Coding & DevTools"; }
            foreach (string h in CallHints) { if (appLow.Contains(h)) return "Meetings & Calls"; }
            foreach (string h in SystemHints) { if (appLow.Contains(h)) return "System"; }
            return "Other";
        }

        public static string ExtractProjectName(string app, string title)
        {
            if (string.IsNullOrWhiteSpace(title) || title == "(Untitled)" || title == "(Private / Masked Window)") return "";
            string appLow = (app ?? "").ToLowerInvariant();
            string t = title.Trim();

            if (appLow.Contains("cursor") || appLow.Contains("vs code") || appLow.Contains("code") || appLow.Contains("antigravity"))
            {
                string clean = Regex.Replace(t, @"\s+[-—]\s*(Cursor|Visual Studio Code|Antigravity IDE|Antigravity)\s*$", "", RegexOptions.IgnoreCase).Trim();
                string[] parts = clean.Split(new[] { " - ", " — " }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length >= 2)
                {
                    string candidate = parts[parts.Length - 1].Trim();
                    if (!string.IsNullOrEmpty(candidate) && candidate.Length <= 42) return candidate;
                }
                if (parts.Length == 1 && !string.IsNullOrEmpty(parts[0]) && parts[0].Length <= 42) return parts[0];
            }

            if (appLow.Contains("dbeaver"))
            {
                string[] parts = t.Split(new[] { " - " }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length >= 2) return "DB: " + parts[parts.Length - 1].Trim();
            }

            if (appLow.Contains("github"))
            {
                string clean = Regex.Replace(t, @"\s*[-—]\s*GitHub Desktop\s*$", "", RegexOptions.IgnoreCase).Trim();
                if (!string.IsNullOrEmpty(clean) && clean.Length <= 42) return clean;
            }

            if (appLow.Contains("terminal") || appLow.Contains("powershell") || appLow.Contains("pwsh"))
            {
                Match m = Regex.Match(t, @"([A-Za-z0-9_.-]+)\\?$");
                if (m.Success && m.Groups[1].Value.Length > 1 && m.Groups[1].Value.Length <= 36)
                    return m.Groups[1].Value;
            }

            if (appLow.Contains("chrome") || appLow.Contains("edge") || appLow.Contains("brave") || appLow.Contains("firefox"))
            {
                Match gh = Regex.Match(t, @"github\.com/([A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+)", RegexOptions.IgnoreCase);
                if (gh.Success) return gh.Groups[1].Value;
                if (t.IndexOf("localhost", StringComparison.OrdinalIgnoreCase) >= 0 || t.IndexOf("127.0.0.1", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "Localhost Dev";
            }

            return "";
        }

        private static bool IsCoreProductiveCategory(string cat)
        {
            return string.Equals(cat, "Coding & DevTools", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(cat, "Work Research", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(cat, "Notes & Docs", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(cat, "Design", StringComparison.OrdinalIgnoreCase);
        }

        private static string ShortTime(string iso)
        {
            if (string.IsNullOrEmpty(iso)) return "--:--";
            int t = iso.IndexOf('T');
            return t >= 0 && iso.Length >= t + 6 ? iso.Substring(t + 1, 5) : "--:--";
        }

        private static string FmtDur(int sec)
        {
            sec = Math.Max(0, sec);
            int h = sec / 3600;
            int m = (sec % 3600) / 60;
            int s = sec % 60;
            if (h > 0) return h + "h " + m + "m";
            if (m > 0) return m + "m";
            return s + "s";
        }

        private static string HtmlEsc(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");
        }

        public static Dictionary<string, object> Analyze(DailySummary d, AppConfig cfg, List<NoteItem> notes)
        {
            return Analyze(d, cfg, notes, null);
        }

        public static Dictionary<string, object> Analyze(DailySummary d, AppConfig cfg, List<NoteItem> notes, Dictionary<string, object> gitActivity)
        {
            return Analyze(d, cfg, notes, gitActivity, null);
        }

        public static Dictionary<string, object> Analyze(DailySummary d, AppConfig cfg, List<NoteItem> notes, Dictionary<string, object> gitActivity, Dictionary<string, object> ghActivity)
        {
            var result = new Dictionary<string, object>();
            if (d == null) return result;

            int officeActive = 0, officeProductive = 0, officeWaste = 0, officeIdle = 0, officeLongIdle = 0;
            int preOfficeActive = 0, preOfficeWaste = 0, preOfficeIdle = 0;
            int postOfficeActive = 0, postOfficeWaste = 0, postOfficeIdle = 0;
            int coreOfficeActive = 0, coreOfficeWaste = 0, coreOfficeIdle = 0;
            int deepWorkBlocks = 0, longestDeepBlockSec = 0, currentDeepRun = 0;

            var wasteItems = new List<Dictionary<string, object>>();
            var wasteByApp = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var catTotals = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var projTotals = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var projApps = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var ribbonBlocks = new List<Dictionary<string, object>>();

            int timelineTotalSec = 0;
            DateTime baseDate;
            if (!DateTime.TryParseExact(d.date ?? "", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out baseDate))
                baseDate = DateTime.Today;

            DateTime win9Start = baseDate.AddHours(9);
            DateTime win10Start = baseDate.AddHours(10);
            DateTime win7End = baseDate.AddHours(19);
            DateTime win8End = baseDate.AddHours(20);

            if (d.timeline != null)
            {
                foreach (TimelineEntry e in d.timeline)
                {
                    if (e.type == "event" || e.seconds <= 0) continue;
                    timelineTotalSec += e.seconds;

                    DateTime st, en;
                    if (!DateTime.TryParse(e.start, out st) || !DateTime.TryParse(e.end, out en) || en <= st)
                        en = st.AddSeconds(e.seconds);
                    double spanSec = Math.Max(1.0, (en - st).TotalSeconds);

                    int secPre = OverlapSeconds(st, en, baseDate, win9Start, e.seconds, spanSec);
                    int secOff = OverlapSeconds(st, en, win9Start, win8End, e.seconds, spanSec);
                    int secCore = OverlapSeconds(st, en, win10Start, win7End, e.seconds, spanSec);
                    int secPost = Math.Max(0, e.seconds - secPre - secOff);

                    if (e.type == "idle")
                    {
                        if (currentDeepRun >= 1500) deepWorkBlocks++;
                        if (currentDeepRun > longestDeepBlockSec) longestDeepBlockSec = currentDeepRun;
                        currentDeepRun = 0;

                        preOfficeIdle += secPre;
                        officeIdle += secOff;
                        coreOfficeIdle += secCore;
                        postOfficeIdle += secPost;
                        if (secOff >= 300)
                        {
                            officeLongIdle += secOff;
                            wasteItems.Add(new Dictionary<string, object>
                            {
                                { "window", secCore > 0 ? "Core 10–7" : "Office 9–8" },
                                { "range", ShortTime(e.start) + " → " + ShortTime(e.end) },
                                { "app", "Idle Break" },
                                { "detail", "Unplanned away / idle gap >= 5m" },
                                { "seconds", secOff },
                                { "reason", "Long Idle Break" }
                            });
                        }
                        if (secOff > 0 || e.seconds >= 60)
                        {
                            ribbonBlocks.Add(new Dictionary<string, object>
                            {
                                { "kind", "idle" }, { "start", ShortTime(e.start) }, { "end", ShortTime(e.end) },
                                { "seconds", e.seconds }, { "label", "Idle" }
                            });
                        }
                        continue;
                    }

                    string effCat = ResolveEffectiveCategory(cfg, e.app, e.title);
                    catTotals[effCat] = (catTotals.ContainsKey(effCat) ? catTotals[effCat] : 0) + e.seconds;

                    string proj = ExtractProjectName(e.app, e.title);
                    if (!string.IsNullOrEmpty(proj))
                    {
                        projTotals[proj] = (projTotals.ContainsKey(proj) ? projTotals[proj] : 0) + e.seconds;
                        if (!projApps.ContainsKey(proj)) projApps[proj] = e.app ?? "";
                    }

                    bool waste = string.Equals(effCat, "Entertainment / Social", StringComparison.OrdinalIgnoreCase);
                    bool microSwitchWaste = !waste && e.seconds < 45 && !IsCoreProductiveCategory(effCat);

                    if (IsCoreProductiveCategory(effCat))
                    {
                        currentDeepRun += e.seconds;
                        if (currentDeepRun > longestDeepBlockSec) longestDeepBlockSec = currentDeepRun;
                    }
                    else
                    {
                        if (currentDeepRun >= 1500) deepWorkBlocks++;
                        currentDeepRun = 0;
                    }

                    preOfficeActive += secPre;
                    officeActive += secOff;
                    coreOfficeActive += secCore;
                    postOfficeActive += secPost;

                    string rKind = waste ? "waste" : (string.Equals(effCat, "Meetings & Calls", StringComparison.OrdinalIgnoreCase) ? "call" : (IsCoreProductiveCategory(effCat) ? "focus" : "other"));
                    if (e.seconds >= 15)
                    {
                        ribbonBlocks.Add(new Dictionary<string, object>
                        {
                            { "kind", rKind }, { "start", ShortTime(e.start) }, { "end", ShortTime(e.end) },
                            { "seconds", e.seconds }, { "label", string.IsNullOrEmpty(proj) ? (e.app ?? effCat) : proj },
                            { "cat", effCat }
                        });
                    }

                    if (waste)
                    {
                        preOfficeWaste += secPre;
                        officeWaste += secOff;
                        coreOfficeWaste += secCore;
                        postOfficeWaste += secPost;

                        string appKey = string.IsNullOrEmpty(e.app) ? "Distraction" : e.app;
                        wasteByApp[appKey] = (wasteByApp.ContainsKey(appKey) ? wasteByApp[appKey] : 0) + e.seconds;

                        if (e.seconds >= 60)
                        {
                            wasteItems.Add(new Dictionary<string, object>
                            {
                                { "window", secOff > 0 ? (secCore > 0 ? "Core 10–7" : "Office 9–8") : "Outside 9–8" },
                                { "range", ShortTime(e.start) + " → " + ShortTime(e.end) },
                                { "app", appKey },
                                { "detail", string.IsNullOrEmpty(e.title) ? effCat : e.title },
                                { "seconds", e.seconds },
                                { "reason", "Distraction / Leisure" }
                            });
                        }
                    }
                    else if (secOff > 0)
                    {
                        if (microSwitchWaste) officeWaste += secOff;
                        else officeProductive += secOff;
                    }
                }
                if (currentDeepRun >= 1500) deepWorkBlocks++;
            }

            // Recompute accurate categories & projects from WindowStats / AppStats when timeline is sparse
            if (catTotals.Count == 0 && d.apps != null)
            {
                if (d.windows != null && d.windows.Count > 0)
                {
                    foreach (WindowStats w in d.windows.Values)
                    {
                        string ec = ResolveEffectiveCategory(cfg, w.appName, w.title);
                        catTotals[ec] = (catTotals.ContainsKey(ec) ? catTotals[ec] : 0) + w.activeSeconds;
                        string pr = ExtractProjectName(w.appName, w.title);
                        if (!string.IsNullOrEmpty(pr))
                        {
                            projTotals[pr] = (projTotals.ContainsKey(pr) ? projTotals[pr] : 0) + w.activeSeconds;
                            if (!projApps.ContainsKey(pr)) projApps[pr] = w.appName ?? "";
                        }
                    }
                }
                else
                {
                    foreach (AppStats a in d.apps.Values)
                    {
                        string ec = ResolveEffectiveCategory(cfg, a.appName, "");
                        catTotals[ec] = (catTotals.ContainsKey(ec) ? catTotals[ec] : 0) + a.activeSeconds;
                    }
                }
            }

            if (timelineTotalSec < (d.activeSeconds + d.idleSeconds) / 2 && d.hourly != null)
            {
                officeActive = 0; officeIdle = 0; officeProductive = 0; officeWaste = 0;
                preOfficeActive = 0; preOfficeIdle = 0;
                postOfficeActive = 0; postOfficeIdle = 0;
                coreOfficeActive = 0; coreOfficeIdle = 0;

                foreach (HourBucket hb in d.hourly)
                {
                    if (hb.hour < 9) { preOfficeActive += hb.activeSeconds; preOfficeIdle += hb.idleSeconds; }
                    else if (hb.hour < 20)
                    {
                        officeActive += hb.activeSeconds; officeIdle += hb.idleSeconds; officeProductive += hb.activeSeconds;
                        if (hb.hour >= 10 && hb.hour < 19) { coreOfficeActive += hb.activeSeconds; coreOfficeIdle += hb.idleSeconds; }
                    }
                    else { postOfficeActive += hb.activeSeconds; postOfficeIdle += hb.idleSeconds; }
                }
                int wSum = 0;
                if (catTotals.ContainsKey("Entertainment / Social")) wSum = catTotals["Entertainment / Social"];
                if (wSum > 0)
                {
                    officeWaste = Math.Min(officeProductive, wSum);
                    officeProductive = Math.Max(0, officeProductive - officeWaste);
                }
            }

            var categoryList = new List<Dictionary<string, object>>();
            foreach (KeyValuePair<string, int> kv in catTotals)
            {
                if (kv.Value > 0) categoryList.Add(new Dictionary<string, object> { { "name", kv.Key }, { "seconds", kv.Value } });
            }
            categoryList.Sort(delegate(Dictionary<string, object> a, Dictionary<string, object> b) { return ((int)b["seconds"]).CompareTo((int)a["seconds"]); });

            var projectList = new List<Dictionary<string, object>>();
            foreach (KeyValuePair<string, int> kv in projTotals)
            {
                if (kv.Value >= 15)
                    projectList.Add(new Dictionary<string, object> { { "name", kv.Key }, { "seconds", kv.Value }, { "app", projApps.ContainsKey(kv.Key) ? projApps[kv.Key] : "" } });
            }
            projectList.Sort(delegate(Dictionary<string, object> a, Dictionary<string, object> b) { return ((int)b["seconds"]).CompareTo((int)a["seconds"]); });
            if (projectList.Count > 10) projectList = projectList.GetRange(0, 10);

            int outsideActive = preOfficeActive + postOfficeActive;
            int outsideWaste = preOfficeWaste + postOfficeWaste;
            int outsideIdle = preOfficeIdle + postOfficeIdle;
            int officeSwitches = 0, outsideSwitches = 0;

            var hourlyBreakdown = new List<Dictionary<string, object>>();
            if (d.hourly != null)
            {
                foreach (HourBucket hb in d.hourly)
                {
                    if (hb.hour >= 9 && hb.hour < 20) officeSwitches += hb.switches;
                    else outsideSwitches += hb.switches;

                    if (hb.activeSeconds > 0 || hb.idleSeconds > 0 || (hb.hour >= 9 && hb.hour < 20))
                    {
                        string slotTag = hb.hour < 9 ? "Before 9 AM" : (hb.hour < 10 ? "Office Prep (9–10)" : (hb.hour < 19 ? "Core Office (10–7)" : (hb.hour < 20 ? "Office Wrap (7–8)" : "After 8 PM")));
                        hourlyBreakdown.Add(new Dictionary<string, object>
                        {
                            { "hour", hb.hour }, { "label", hb.hour.ToString("00") + ":00" }, { "slot", slotTag },
                            { "inOffice", hb.hour >= 9 && hb.hour < 20 },
                            { "activeSeconds", hb.activeSeconds }, { "idleSeconds", hb.idleSeconds },
                            { "switches", hb.switches }, { "clicks", hb.clicks }, { "keystrokes", hb.keystrokes }
                        });
                    }
                }
            }

            wasteItems.Sort(delegate(Dictionary<string, object> a, Dictionary<string, object> b) { return ((int)b["seconds"]).CompareTo((int)a["seconds"]); });
            if (wasteItems.Count > 20) wasteItems = wasteItems.GetRange(0, 20);

            int officeTrackedTotal = officeActive + officeIdle;
            int excessIdleWaste = Math.Max(0, officeLongIdle - 1800);
            int totalOfficeWasted = officeWaste + excessIdleWaste;
            int officeDenom = Math.Max(1, officeActive + excessIdleWaste);
            int focusScore = (int)Math.Round(Math.Max(0.0, Math.Min(100.0, (officeProductive * 100.0) / officeDenom)));
            if (officeActive == 0 && d.activeSeconds == 0) focusScore = 0;

            string topWaster = ""; int topWasterSec = 0;
            foreach (KeyValuePair<string, int> kv in wasteByApp)
            {
                if (kv.Value > topWasterSec) { topWasterSec = kv.Value; topWaster = kv.Key; }
            }

            var improvements = BuildImprovementSteps(d, officeActive, officeProductive, officeWaste, officeLongIdle, officeSwitches, preOfficeActive, postOfficeActive, topWaster, topWasterSec);
            string eodSummary = BuildEodSummary(d, focusScore, officeProductive, totalOfficeWasted, topWaster, topWasterSec, officeLongIdle, officeSwitches, categoryList, projectList, improvements, gitActivity, ghActivity);

            int upskillSec = 0;
            foreach (KeyValuePair<string, int> kv in catTotals)
            {
                if (IsCoreProductiveCategory(kv.Key)) upskillSec += kv.Value;
            }
            int upskillPct = d.activeSeconds > 0 ? (int)Math.Round(Math.Min(100.0, (upskillSec * 100.0) / d.activeSeconds)) : 0;

            var worklogFeed = BuildWorklogFeed(d, cfg, gitActivity);
            var hourlyGrid = BuildHourlyGrid(d, cfg, gitActivity);
            var sessionLogs = BuildSessionLogs(d, cfg, gitActivity);

            result["date"] = d.date;
            result["bootLabel"] = ShortTime(d.bootTime);
            result["firstSeenLabel"] = ShortTime(d.firstSeen);
            result["endLabel"] = ShortTime(!string.IsNullOrEmpty(d.shutdownTime) ? d.shutdownTime : d.lastSeen);
            result["focusScore"] = focusScore;
            result["upskillSec"] = upskillSec;
            result["upskillPct"] = upskillPct;
            result["deepWorkBlocks"] = deepWorkBlocks;
            result["longestDeepBlockSec"] = longestDeepBlockSec;
            result["officeActiveSec"] = officeActive;
            result["officeProductiveSec"] = officeProductive;
            result["officeWasteSec"] = officeWaste;
            result["officeIdleSec"] = officeIdle;
            result["officeLongIdleSec"] = officeLongIdle;
            result["officeTotalWastedSec"] = totalOfficeWasted;
            result["officeSwitches"] = officeSwitches;
            result["coreOfficeActiveSec"] = coreOfficeActive;
            result["outsideActiveSec"] = outsideActive;
            result["outsideWasteSec"] = outsideWaste;
            result["outsideIdleSec"] = outsideIdle;
            result["outsideSwitches"] = outsideSwitches;
            result["preOfficeActiveSec"] = preOfficeActive;
            result["postOfficeActiveSec"] = postOfficeActive;
            result["officeTrackedSec"] = officeTrackedTotal;
            result["effectiveCategories"] = categoryList;
            result["projects"] = projectList;
            result["ribbonBlocks"] = ribbonBlocks;
            result["wasteItems"] = wasteItems;
            result["hourlyBreakdown"] = hourlyBreakdown;
            result["hourlyGrid"] = hourlyGrid;
            result["sessionLogs"] = sessionLogs;
            result["improvements"] = improvements;
            result["worklogFeed"] = worklogFeed;
            result["eodSummary"] = eodSummary;
            return result;
        }

        private static List<Dictionary<string, object>> BuildHourlyGrid(DailySummary d, AppConfig cfg, Dictionary<string, object> gitActivity)
        {
            var grid = new List<Dictionary<string, object>>();
            DateTime baseDate;
            if (!DateTime.TryParseExact(d.date ?? "", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out baseDate))
                baseDate = DateTime.Today;

            var hourAppSec = new Dictionary<int, Dictionary<string, int>>();
            var hourProjSec = new Dictionary<int, Dictionary<string, int>>();
            var hourWinSec = new Dictionary<int, Dictionary<string, int>>();
            var hourDeep = new int[24];
            var hourDoc = new int[24];
            var hourMeet = new int[24];
            var hourWaste = new int[24];
            var hourOff = new int[24];
            var hourIdle = new int[24];
            var hourCommits = new int[24];

            for (int h = 0; h < 24; h++)
            {
                hourAppSec[h] = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                hourProjSec[h] = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                hourWinSec[h] = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            }

            if (d.timeline != null)
            {
                foreach (TimelineEntry e in d.timeline)
                {
                    if (e.type == "event" || e.seconds <= 0) continue;
                    DateTime st, en;
                    if (!DateTime.TryParse(e.start, out st) || !DateTime.TryParse(e.end, out en) || en <= st)
                        en = st.AddSeconds(e.seconds);
                    double spanSec = Math.Max(1.0, (en - st).TotalSeconds);

                    for (int h = 8; h <= 21; h++)
                    {
                        DateTime hs = baseDate.AddHours(h);
                        DateTime he = hs.AddHours(1);
                        int ov = OverlapSeconds(st, en, hs, he, e.seconds, spanSec);
                        if (ov <= 0) continue;

                        if (e.type == "idle") { hourIdle[h] += ov; continue; }
                        if (e.type == "offline")
                        {
                            hourOff[h] += ov;
                            string offKey = string.IsNullOrEmpty(e.label) ? "Offline Work" : e.label;
                            hourAppSec[h][offKey] = (hourAppSec[h].ContainsKey(offKey) ? hourAppSec[h][offKey] : 0) + ov;
                            continue;
                        }

                        string effCat = ResolveEffectiveCategory(cfg, e.app, e.title);
                        string appNm = string.IsNullOrEmpty(e.app) ? effCat : e.app;
                        hourAppSec[h][appNm] = (hourAppSec[h].ContainsKey(appNm) ? hourAppSec[h][appNm] : 0) + ov;

                        string proj = ExtractProjectName(e.app, e.title);
                        if (!string.IsNullOrEmpty(proj))
                            hourProjSec[h][proj] = (hourProjSec[h].ContainsKey(proj) ? hourProjSec[h][proj] : 0) + ov;

                        if (!string.IsNullOrEmpty(e.title))
                        {
                            string wk = appNm + " — " + (e.title.Length > 48 ? e.title.Substring(0, 45) + "..." : e.title);
                            hourWinSec[h][wk] = (hourWinSec[h].ContainsKey(wk) ? hourWinSec[h][wk] : 0) + ov;
                        }

                        if (string.Equals(effCat, "Entertainment / Social", StringComparison.OrdinalIgnoreCase)) hourWaste[h] += ov;
                        else if (string.Equals(effCat, "Meetings & Calls", StringComparison.OrdinalIgnoreCase)) hourMeet[h] += ov;
                        else if (string.Equals(effCat, "Coding & DevTools", StringComparison.OrdinalIgnoreCase)) hourDeep[h] += ov;
                        else hourDoc[h] += ov;
                    }
                }
            }

            if (gitActivity != null && gitActivity.ContainsKey("commits"))
            {
                var commits = gitActivity["commits"] as List<Dictionary<string, object>>;
                if (commits != null)
                {
                    foreach (var c in commits)
                    {
                        string t = c.ContainsKey("time") ? Convert.ToString(c["time"]) : "";
                        int hh;
                        if (t.Length >= 2 && int.TryParse(t.Substring(0, 2), out hh) && hh >= 0 && hh < 24)
                            hourCommits[hh]++;
                    }
                }
            }

            for (int h = 8; h <= 21; h++)
            {
                int act = hourDeep[h] + hourDoc[h] + hourMeet[h] + hourWaste[h] + hourOff[h];
                if (act == 0 && d.hourly != null && h < d.hourly.Count && d.hourly[h].activeSeconds > 0)
                {
                    act = d.hourly[h].activeSeconds;
                    hourDeep[h] = act;
                    if (hourIdle[h] == 0) hourIdle[h] = d.hourly[h].idleSeconds;
                }

                string topApp = ""; int topAppS = 0;
                foreach (var kv in hourAppSec[h]) { if (kv.Value > topAppS) { topAppS = kv.Value; topApp = kv.Key; } }
                string topProj = ""; int topProjS = 0;
                foreach (var kv in hourProjSec[h]) { if (kv.Value > topProjS) { topProjS = kv.Value; topProj = kv.Key; } }

                string dom = "empty";
                if (act > 0)
                {
                    int mx = hourDeep[h]; dom = "deep";
                    if (hourOff[h] > mx) { mx = hourOff[h]; dom = "offline"; }
                    if (hourDoc[h] > mx) { mx = hourDoc[h]; dom = "doc"; }
                    if (hourMeet[h] > mx) { mx = hourMeet[h]; dom = "meet"; }
                    if (hourWaste[h] > mx) { dom = "waste"; }
                }
                else if (hourIdle[h] >= 300) dom = "idle";

                var breakdown = new List<Dictionary<string, object>>();
                var winList = new List<KeyValuePair<string, int>>(hourWinSec[h].Count > 0 ? hourWinSec[h] : hourAppSec[h]);
                winList.Sort(delegate(KeyValuePair<string, int> a, KeyValuePair<string, int> b) { return b.Value.CompareTo(a.Value); });
                for (int i = 0; i < Math.Min(6, winList.Count); i++)
                    breakdown.Add(new Dictionary<string, object> { { "label", winList[i].Key }, { "seconds", winList[i].Value } });

                grid.Add(new Dictionary<string, object>
                {
                    { "hour", h },
                    { "startHHMM", h.ToString("00") + ":00" },
                    { "label", h.ToString("00") + ":00–" + (h + 1).ToString("00") + ":00" },
                    { "activeSec", act },
                    { "deepSec", hourDeep[h] },
                    { "docSec", hourDoc[h] },
                    { "meetSec", hourMeet[h] },
                    { "wasteSec", hourWaste[h] },
                    { "offlineSec", hourOff[h] },
                    { "idleSec", hourIdle[h] },
                    { "topApp", topApp },
                    { "topProject", topProj },
                    { "commitsCount", hourCommits[h] },
                    { "dominant", dom },
                    { "items", breakdown }
                });
            }
            return grid;
        }

        private static List<Dictionary<string, object>> BuildSessionLogs(DailySummary d, AppConfig cfg, Dictionary<string, object> gitActivity)
        {
            var merged = new List<Dictionary<string, object>>();
            if (d.timeline != null)
            {
                foreach (TimelineEntry e in d.timeline)
                {
                    if (e.seconds <= 0 && e.type != "event") continue;
                    if (e.type == "event")
                    {
                        if (!string.IsNullOrEmpty(e.label) && e.label.StartsWith("Sprint", StringComparison.OrdinalIgnoreCase)) continue;
                        continue; // Keep Session Logs focused strictly on actual work/idle/offline blocks & commits
                    }

                    string kind = "doc";
                    string appName = string.IsNullOrEmpty(e.app) ? "System" : e.app;
                    string proj = "";
                    string detail = e.title ?? "";

                    if (e.type == "idle")
                    {
                        if (e.seconds < 120) continue;
                        kind = "idle"; appName = "Idle / Away"; detail = "Unplanned away time";
                    }
                    else if (e.type == "offline")
                    {
                        kind = "offline"; proj = e.title ?? ""; detail = e.label ?? "Offline Block";
                    }
                    else
                    {
                        string effCat = ResolveEffectiveCategory(cfg, e.app, e.title);
                        proj = ExtractProjectName(e.app, e.title);
                        if (string.Equals(effCat, "Entertainment / Social", StringComparison.OrdinalIgnoreCase)) kind = "waste";
                        else if (string.Equals(effCat, "Meetings & Calls", StringComparison.OrdinalIgnoreCase)) kind = "meet";
                        else if (string.Equals(effCat, "Coding & DevTools", StringComparison.OrdinalIgnoreCase)) kind = "deep";
                        else kind = "doc";
                    }

                    string stTime = ShortTime(e.start);
                    string enTime = ShortTime(e.end);

                    // Merge adjacent blocks of identical kind + app
                    if (merged.Count > 0)
                    {
                        var prev = merged[merged.Count - 1];
                        if ((string)prev["kind"] == kind && string.Equals((string)prev["app"], appName, StringComparison.OrdinalIgnoreCase))
                        {
                            prev["seconds"] = (int)prev["seconds"] + e.seconds;
                            prev["end"] = enTime;
                            prev["range"] = (string)prev["start"] + " → " + enTime;
                            if (string.IsNullOrEmpty((string)prev["project"]) && !string.IsNullOrEmpty(proj)) prev["project"] = proj;
                            continue;
                        }
                    }

                    merged.Add(new Dictionary<string, object>
                    {
                        { "kind", kind },
                        { "start", stTime },
                        { "end", enTime },
                        { "range", stTime + " → " + enTime },
                        { "seconds", e.seconds },
                        { "app", appName },
                        { "project", proj },
                        { "detail", detail },
                        { "sortKey", stTime }
                    });
                }
            }

            if (gitActivity != null && gitActivity.ContainsKey("commits"))
            {
                var commits = gitActivity["commits"] as List<Dictionary<string, object>>;
                if (commits != null)
                {
                    foreach (var c in commits)
                    {
                        string tm = Convert.ToString(c["time"]) ?? "--:--";
                        merged.Add(new Dictionary<string, object>
                        {
                            { "kind", "commit" },
                            { "start", tm },
                            { "end", tm },
                            { "range", tm },
                            { "seconds", 0 },
                            { "app", Convert.ToString(c["repo"]) },
                            { "project", Convert.ToString(c["branch"]) + " (" + Convert.ToString(c["hash"]) + ")" },
                            { "detail", Convert.ToString(c["message"]) },
                            { "sortKey", tm }
                        });
                    }
                }
            }

            merged.RemoveAll(delegate(Dictionary<string, object> s) { return (string)s["kind"] != "commit" && (int)s["seconds"] < 60; });
            merged.Sort(delegate(Dictionary<string, object> a, Dictionary<string, object> b)
            {
                return string.Compare((string)b["sortKey"], (string)a["sortKey"], StringComparison.Ordinal);
            });
            if (merged.Count > 60) merged = merged.GetRange(0, 60);
            return merged;
        }

        private static List<Dictionary<string, object>> BuildWorklogFeed(DailySummary d, AppConfig cfg, Dictionary<string, object> gitActivity)
        {
            var feed = new List<Dictionary<string, object>>();
            if (d.timeline != null)
            {
                foreach (TimelineEntry e in d.timeline)
                {
                    if (e.type == "event" && !string.IsNullOrEmpty(e.label) &&
                        e.label.StartsWith("Laptop", StringComparison.OrdinalIgnoreCase))
                    {
                        feed.Add(new Dictionary<string, object>
                        {
                            { "time", ShortTime(e.start) },
                            { "kind", "milestone" },
                            { "title", e.label },
                            { "detail", "" }
                        });
                    }
                    else if (e.type == "app" && e.seconds >= 600)
                    {
                        string cat = ResolveEffectiveCategory(cfg, e.app, e.title);
                        if (IsCoreProductiveCategory(cat))
                        {
                            string proj = ExtractProjectName(e.app, e.title);
                            feed.Add(new Dictionary<string, object>
                            {
                                { "time", ShortTime(e.start) },
                                { "kind", "focus" },
                                { "title", (string.IsNullOrEmpty(proj) ? e.app : proj) + " (" + FmtDur(e.seconds) + ")" },
                                { "detail", cat + " · " + ShortTime(e.start) + " → " + ShortTime(e.end) }
                            });
                        }
                    }
                }
            }
            if (gitActivity != null && gitActivity.ContainsKey("commits"))
            {
                var commits = gitActivity["commits"] as List<Dictionary<string, object>>;
                if (commits != null)
                {
                    foreach (var c in commits)
                    {
                        feed.Add(new Dictionary<string, object>
                        {
                            { "time", (string)c["time"] },
                            { "kind", "commit" },
                            { "title", c["repo"] + " · " + c["message"] },
                            { "detail", c["branch"] + " (" + c["hash"] + ")" }
                        });
                    }
                }
            }
            feed.Sort(delegate(Dictionary<string, object> a, Dictionary<string, object> b)
            {
                return string.Compare((string)b["time"], (string)a["time"], StringComparison.Ordinal);
            });
            if (feed.Count > 24) feed = feed.GetRange(0, 24);
            return feed;
        }

        private static string BuildEodSummary(
            DailySummary d, int focusScore, int officeProductive, int totalOfficeWasted,
            string topWaster, int topWasterSec, int officeLongIdle, int officeSwitches,
            List<Dictionary<string, object>> categories, List<Dictionary<string, object>> projects,
            List<Dictionary<string, object>> improvements, Dictionary<string, object> gitActivity, Dictionary<string, object> ghActivity)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("Upskill EOD Standup · " + d.date);
            sb.AppendLine();

            // 1. Daily Progress
            sb.AppendLine("1. Daily Progress");
            sb.AppendLine("- Total Active: " + FmtDur(d.activeSeconds) + " | Deep Focus (9–8): " + FmtDur(officeProductive) + " (" + focusScore + "% Focus Score)");
            if (categories != null && categories.Count > 0)
            {
                var catBits = new List<string>();
                for (int i = 0; i < Math.Min(4, categories.Count); i++)
                    catBits.Add(categories[i]["name"] + ": " + FmtDur((int)categories[i]["seconds"]));
                sb.AppendLine("- Time Split: " + string.Join(" · ", catBits));
            }

            // 2. What Was Done Today (Projects, Top Apps, Git Commits, PRs — NO Notes)
            sb.AppendLine();
            sb.AppendLine("2. What Was Done Today");
            if (projects != null && projects.Count > 0)
            {
                for (int i = 0; i < Math.Min(5, projects.Count); i++)
                    sb.AppendLine("- Project [" + projects[i]["name"] + "]: " + FmtDur((int)projects[i]["seconds"]));
            }
            if (d.apps != null && d.apps.Count > 0)
            {
                var topApps = new List<AppStats>(d.apps.Values);
                topApps.Sort(delegate(AppStats a, AppStats b) { return b.activeSeconds.CompareTo(a.activeSeconds); });
                var appBits = new List<string>();
                for (int i = 0; i < Math.Min(4, topApps.Count); i++)
                {
                    if (topApps[i].activeSeconds >= 60)
                        appBits.Add(topApps[i].appName + " (" + FmtDur(topApps[i].activeSeconds) + ")");
                }
                if (appBits.Count > 0) sb.AppendLine("- Top Apps: " + string.Join(", ", appBits));
            }
            if (gitActivity != null && gitActivity.ContainsKey("totalCommitsToday"))
            {
                int tc = (int)gitActivity["totalCommitsToday"];
                int tp = (int)gitActivity["totalPushedToday"];
                if (tc > 0)
                {
                    sb.AppendLine("- Commits (" + tc + " total, " + tp + " pushed):");
                    var commits = gitActivity["commits"] as List<Dictionary<string, object>>;
                    if (commits != null)
                    {
                        for (int i = 0; i < Math.Min(8, commits.Count); i++)
                            sb.AppendLine("  • [" + commits[i]["time"] + " · " + commits[i]["repo"] + "] " + commits[i]["message"]);
                    }
                }
            }
            if (ghActivity != null && ghActivity.ContainsKey("pullRequests"))
            {
                var prs = ghActivity["pullRequests"] as List<Dictionary<string, object>>;
                if (prs != null)
                {
                    int prCount = 0;
                    foreach (var pr in prs)
                    {
                        string ts = pr.ContainsKey("timestampLocal") ? Convert.ToString(pr["timestampLocal"]) : "";
                        if (!string.IsNullOrEmpty(ts) && ts.StartsWith(d.date ?? "", StringComparison.Ordinal))
                        {
                            if (prCount == 0) sb.AppendLine("- Pull Requests:");
                            sb.AppendLine("  • [" + Convert.ToString(pr["state"]).ToUpperInvariant() + " · " + pr["repo"] + "] #" + pr["number"] + " " + pr["title"]);
                            if (++prCount >= 5) break;
                        }
                    }
                }
            }

            // 3. What Went Wrong / Bottlenecks
            sb.AppendLine();
            sb.AppendLine("3. What Went Wrong / Bottlenecks");
            bool anyIssue = false;
            if (totalOfficeWasted >= 60) { sb.AppendLine("- Unfocused / Wasted Time: " + FmtDur(totalOfficeWasted)); anyIssue = true; }
            if (!string.IsNullOrEmpty(topWaster) && topWasterSec >= 120) { sb.AppendLine("- Top Distraction: " + topWaster + " (" + FmtDur(topWasterSec) + ")"); anyIssue = true; }
            if (officeLongIdle > 1800) { sb.AppendLine("- Long Idle Gaps (9–8): " + FmtDur(officeLongIdle)); anyIssue = true; }
            if (officeSwitches >= 60) { sb.AppendLine("- High Context Switching: " + officeSwitches + " app switches during office hours"); anyIssue = true; }
            if (gitActivity != null && gitActivity.ContainsKey("totalDirtyFiles") && (int)gitActivity["totalDirtyFiles"] > 0)
            {
                sb.AppendLine("- Uncommitted Local Edits: " + gitActivity["totalDirtyFiles"] + " modified files pending commit/push");
                anyIssue = true;
            }
            if (!anyIssue) sb.AppendLine("- None — clean deep-work execution today.");

            // 4. Next-Day Improvement Plan
            if (improvements != null && improvements.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("4. Focus for Tomorrow");
                for (int i = 0; i < Math.Min(2, improvements.Count); i++)
                    sb.AppendLine("- " + improvements[i]["title"] + " (" + improvements[i]["impact"] + ")");
            }
            return sb.ToString().TrimEnd();
        }

        public static Dictionary<string, object> BuildWeeklyInsights(List<DailySummary> allDays, AppConfig cfg, string endDateStr)
        {
            DateTime endDt;
            if (!DateTime.TryParseExact(endDateStr ?? "", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out endDt))
                endDt = DateTime.Today;
            DateTime startDt = endDt.AddDays(-6);
            DateTime prevStart = endDt.AddDays(-13);

            int[] hourActive = new int[24];
            int weekAct = 0, weekProd = 0, weekWaste = 0, scoreSum = 0, scoreDays = 0;
            int prevScoreSum = 0, prevScoreDays = 0;
            var weekProj = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var weekApps = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

            foreach (DailySummary d in allDays)
            {
                DateTime dd;
                if (!DateTime.TryParseExact(d.date ?? "", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out dd)) continue;
                if (dd >= prevStart && dd < startDt)
                {
                    var pr = Analyze(d, cfg, null);
                    int ps = pr.ContainsKey("focusScore") ? (int)pr["focusScore"] : 0;
                    if (d.activeSeconds >= 60) { prevScoreSum += ps; prevScoreDays++; }
                    continue;
                }
                if (dd < startDt || dd > endDt) continue;

                var rep = Analyze(d, cfg, null);
                weekAct += d.activeSeconds;
                weekProd += rep.ContainsKey("officeProductiveSec") ? (int)rep["officeProductiveSec"] : 0;
                weekWaste += rep.ContainsKey("officeTotalWastedSec") ? (int)rep["officeTotalWastedSec"] : 0;
                if (d.apps != null)
                {
                    foreach (AppStats a in d.apps.Values)
                    {
                        if (cfg != null && cfg.ignoredApps != null && cfg.ignoredApps.Contains(a.processName)) continue;
                        string nm = string.IsNullOrEmpty(a.appName) ? a.processName : a.appName;
                        if (!string.IsNullOrEmpty(nm)) weekApps[nm] = (weekApps.ContainsKey(nm) ? weekApps[nm] : 0) + a.activeSeconds;
                    }
                }
                if (d.activeSeconds >= 60)
                {
                    scoreSum += rep.ContainsKey("focusScore") ? (int)rep["focusScore"] : 0;
                    scoreDays++;
                }
                if (d.hourly != null)
                {
                    for (int h = 0; h < Math.Min(24, d.hourly.Count); h++)
                        hourActive[h] += d.hourly[h].activeSeconds;
                }
                if (rep.ContainsKey("projects"))
                {
                    var projs = (List<Dictionary<string, object>>)rep["projects"];
                    foreach (var p in projs)
                    {
                        string nm = (string)p["name"];
                        weekProj[nm] = (weekProj.ContainsKey(nm) ? weekProj[nm] : 0) + (int)p["seconds"];
                    }
                }
            }

            int bestH = 10, bestSec = -1;
            for (int h = 0; h < 24; h++)
            {
                if (hourActive[h] > bestSec) { bestSec = hourActive[h]; bestH = h; }
            }

            var topProjList = new List<Dictionary<string, object>>();
            foreach (KeyValuePair<string, int> kv in weekProj)
                topProjList.Add(new Dictionary<string, object> { { "name", kv.Key }, { "seconds", kv.Value } });
            topProjList.Sort(delegate(Dictionary<string, object> a, Dictionary<string, object> b) { return ((int)b["seconds"]).CompareTo((int)a["seconds"]); });
            if (topProjList.Count > 6) topProjList = topProjList.GetRange(0, 6);

            var hourBars = new List<Dictionary<string, object>>();
            for (int h = 0; h < 24; h++)
                hourBars.Add(new Dictionary<string, object> { { "hour", h }, { "label", h.ToString("00") }, { "activeSeconds", hourActive[h] } });

            string topAppName = ""; int topAppSec = 0;
            foreach (KeyValuePair<string, int> kv in weekApps)
            {
                if (kv.Value > topAppSec) { topAppSec = kv.Value; topAppName = kv.Key; }
            }

            return new Dictionary<string, object>
            {
                { "rangeLabel", startDt.ToString("MMM dd", CultureInfo.InvariantCulture) + " – " + endDt.ToString("MMM dd", CultureInfo.InvariantCulture) },
                { "activeDays", scoreDays },
                { "avgFocusScore", scoreDays > 0 ? (int)Math.Round(scoreSum / (double)scoreDays) : 0 },
                { "prevFocusScore", prevScoreDays > 0 ? (int)Math.Round(prevScoreSum / (double)prevScoreDays) : 0 },
                { "totalActiveSec", weekAct },
                { "officeProductiveSec", weekProd },
                { "officeWasteSec", weekWaste },
                { "topApp", topAppSec > 0 ? (topAppName + " · " + FmtDur(topAppSec)) : "—" },
                { "topAppName", topAppName },
                { "topAppSec", topAppSec },
                { "peakHourLabel", bestSec > 0 ? bestH.ToString("00") + ":00 – " + ((bestH + 1) % 24).ToString("00") + ":00" : "--:--" },
                { "hourlyPattern", hourBars },
                { "topProjects", topProjList }
            };
        }

        private static List<Dictionary<string, object>> BuildImprovementSteps(
            DailySummary d, int officeActive, int officeProductive, int officeWaste, int officeLongIdle,
            int officeSwitches, int preOfficeActive, int postOfficeActive, string topWaster, int topWasterSec)
        {
            var steps = new List<Dictionary<string, object>>();

            if (!string.IsNullOrEmpty(topWaster) && topWasterSec >= 120)
            {
                steps.Add(new Dictionary<string, object>
                {
                    { "tag", "CUT DISTRACTION" },
                    { "title", "Trim " + topWaster + " during Office 10–7" },
                    { "impact", "Saves " + FmtDur(topWasterSec) },
                    { "detail", topWaster + " took " + FmtDur(topWasterSec) + " today. Mute or park leisure tabs until after 19:30." }
                });
            }
            else if (officeWaste >= 120)
            {
                steps.Add(new Dictionary<string, object>
                {
                    { "tag", "FOCUS HYGIENE" },
                    { "title", "Reclaim fragmented micro-breaks" },
                    { "impact", "Saves " + FmtDur(officeWaste) },
                    { "detail", FmtDur(officeWaste) + " went into short context switches & non-work tabs in 9–8. Batch quick checks at 13:00 and 17:00." }
                });
            }

            if (officeLongIdle > 1800)
            {
                int excess = officeLongIdle - 1800;
                steps.Add(new Dictionary<string, object>
                {
                    { "tag", "OFFICE IDLE GAP" },
                    { "title", "Tighten long breaks inside 09:00–20:00" },
                    { "impact", "Saves " + FmtDur(excess) },
                    { "detail", "Logged " + FmtDur(officeLongIdle) + " in idle gaps >= 5m during office hours. Batch breaks cleanly between focused blocks." }
                });
            }

            double officeHrs = Math.Max(0.5, officeActive / 3600.0);
            double swPerHr = officeSwitches / officeHrs;
            if (swPerHr >= 25.0 && officeSwitches >= 20)
            {
                steps.Add(new Dictionary<string, object>
                {
                    { "tag", "DEEP WORK" },
                    { "title", "Lower context-switching pace (" + Math.Round(swPerHr) + "/hr)" },
                    { "impact", "+15–20% Focus" },
                    { "detail", "Switched apps " + officeSwitches + " times in office hours. Keep only 1 IDE + 1 doc window open during deep work." }
                });
            }

            if (postOfficeActive > 3600)
            {
                steps.Add(new Dictionary<string, object>
                {
                    { "tag", "AFTER 8 PM BOUNDARY" },
                    { "title", "Shift late screen time into 09:00–19:00" },
                    { "impact", FmtDur(postOfficeActive) + " late" },
                    { "detail", "Spent " + FmtDur(postOfficeActive) + " on laptop after 20:00. Finish priority tasks inside your 10–7 window." }
                });
            }

            if (officeActive > 0 && officeActive < 21600)
            {
                steps.Add(new Dictionary<string, object>
                {
                    { "tag", "OFFICE UTILIZATION" },
                    { "title", "Build steady 6h+ deep time in 09:00–20:00" },
                    { "impact", FmtDur(Math.Max(0, 21600 - officeActive)) + " upside" },
                    { "detail", "Currently " + FmtDur(officeActive) + " active inside 09:00–20:00. Start an uninterrupted coding block right by 10:00." }
                });
            }

            if (steps.Count == 0)
            {
                steps.Add(new Dictionary<string, object>
                {
                    { "tag", "STRONG EXECUTION" },
                    { "title", "Maintain today's 9–8 focus rhythm" },
                    { "impact", "On Track" },
                    { "detail", "Clean ratio of productive time (" + FmtDur(officeProductive) + ") vs minimal waste inside office hours." }
                });
            }
            return steps;
        }

        private static int OverlapSeconds(DateTime st, DateTime en, DateTime winSt, DateTime winEn, int entryTotalSec, double spanSec)
        {
            DateTime a = st > winSt ? st : winSt;
            DateTime b = en < winEn ? en : winEn;
            if (b <= a) return 0;
            double overlap = (b - a).TotalSeconds;
            if (overlap >= spanSec - 0.5) return entryTotalSec;
            return Math.Max(0, (int)Math.Round(entryTotalSec * (overlap / spanSec)));
        }

        public static string BuildStandaloneHtml(DailySummary d, AppConfig cfg, List<NoteItem> notes)
        {
            if (d == null) return "<html><body style='background:#09090e;color:#f4f4f5;font-family:sans-serif;padding:32px;'><h2>No data found for selected date.</h2></body></html>";
            var rep = Analyze(d, cfg, notes);
            int focusScore = (int)rep["focusScore"];
            int offProd = (int)rep["officeProductiveSec"];
            int offWaste = (int)rep["officeTotalWastedSec"];
            int offIdle = (int)rep["officeIdleSec"];
            int outAct = (int)rep["outsideActiveSec"];
            int outWaste = (int)rep["outsideWasteSec"];
            var wasteItems = (List<Dictionary<string, object>>)rep["wasteItems"];
            var improvements = (List<Dictionary<string, object>>)rep["improvements"];
            var projects = (List<Dictionary<string, object>>)rep["projects"];
            var hours = (List<Dictionary<string, object>>)rep["hourlyBreakdown"];
            string eod = (string)rep["eodSummary"];

            StringBuilder sb = new StringBuilder();
            sb.Append("<!doctype html><html><head><meta charset='utf-8'/><title>Worklog Daily Report - ").Append(HtmlEsc(d.date)).Append("</title>");
            sb.Append("<style>body{margin:0;padding:28px;background:#09090e;color:#f5f3ff;font-family:'Segoe UI Variable Display','Segoe UI',sans-serif;}");
            sb.Append(".wrap{max-width:1040px;margin:0 auto;}.card{background:#111119;border:1px solid rgba(255,255,255,0.08);border-radius:16px;padding:18px 20px;margin-bottom:16px;}");
            sb.Append(".grid{display:grid;grid-template-columns:repeat(4,minmax(0,1fr));gap:12px;margin-bottom:16px;}");
            sb.Append(".val{font-size:24px;font-weight:700;margin-top:4px;color:#c084fc;}.muted{color:#9ca3af;font-size:12px;}");
            sb.Append("table{width:100%;border-collapse:collapse;font-size:13px;}th,td{padding:8px;border-bottom:1px solid rgba(255,255,255,0.08);text-align:left;}");
            sb.Append("pre{white-space:pre-wrap;font-family:'Cascadia Mono',Consolas,monospace;font-size:12px;background:#0b0b12;padding:12px;border-radius:10px;}");
            sb.Append(".pill{display:inline-block;padding:2px 8px;border-radius:999px;background:rgba(139,92,246,0.18);color:#d8b4fe;font-size:11px;font-weight:600;}</style></head><body><div class='wrap'>");
            sb.Append("<h1>Worklog Daily Studio Report · ").Append(HtmlEsc(d.date)).Append("</h1>");
            sb.Append("<p class='muted'>Office Window: 09:00–20:00 (Core 10:00–19:00) · Boot ").Append(HtmlEsc((string)rep["bootLabel"])).Append(" → End ").Append(HtmlEsc((string)rep["endLabel"])).Append("</p>");
            sb.Append("<div class='grid'>");
            sb.Append("<div class='card'><div class='muted'>OFFICE FOCUS SCORE</div><div class='val'>").Append(focusScore).Append("%</div></div>");
            sb.Append("<div class='card'><div class='muted'>OFFICE PRODUCTIVE (9–8)</div><div class='val'>").Append(FmtDur(offProd)).Append("</div></div>");
            sb.Append("<div class='card'><div class='muted'>OFFICE TIME WASTED</div><div class='val' style='color:#fb7185'>").Append(FmtDur(offWaste)).Append("</div><div class='muted'>Idle ").Append(FmtDur(offIdle)).Append("</div></div>");
            sb.Append("<div class='card'><div class='muted'>OUTSIDE 9–8 (BOOT/NIGHT)</div><div class='val' style='color:#fbbf24'>").Append(FmtDur(outAct)).Append("</div><div class='muted'>Waste ").Append(FmtDur(outWaste)).Append("</div></div>");
            sb.Append("</div>");

            if (projects.Count > 0)
            {
                sb.Append("<div class='card'><h2>Projects Worked</h2>");
                foreach (var pr in projects)
                    sb.Append("<span class='pill' style='margin:0 8px 6px 0;'>").Append(HtmlEsc((string)pr["name"])).Append(" · ").Append(FmtDur((int)pr["seconds"])).Append("</span>");
                sb.Append("</div>");
            }

            sb.Append("<div class='card'><h2>End-of-Day Standup Summary</h2><pre>").Append(HtmlEsc(eod)).Append("</pre></div>");

            sb.Append("<div class='card'><h2>How to Do Better Today</h2>");
            int idx = 1;
            foreach (var st in improvements)
                sb.Append("<p><b>").Append(idx++).Append(". ").Append(HtmlEsc((string)st["title"])).Append("</b> <span class='pill'>").Append(HtmlEsc((string)st["impact"])).Append("</span><br/><span class='muted'>").Append(HtmlEsc((string)st["detail"])).Append("</span></p>");
            sb.Append("</div>");

            sb.Append("<div class='card'><h2>Time Waste &amp; Long Idle Log</h2><table><thead><tr><th>Window</th><th>Time</th><th>App</th><th>Reason</th><th>Duration</th></tr></thead><tbody>");
            if (wasteItems.Count == 0) sb.Append("<tr><td colspan='5' class='muted'>Zero major time-waste blocks detected for this day.</td></tr>");
            foreach (var w in wasteItems)
                sb.Append("<tr><td>").Append(HtmlEsc((string)w["window"])).Append("</td><td>").Append(HtmlEsc((string)w["range"])).Append("</td><td>").Append(HtmlEsc((string)w["app"])).Append("</td><td>").Append(HtmlEsc((string)w["reason"])).Append("</td><td>").Append(FmtDur((int)w["seconds"])).Append("</td></tr>");
            sb.Append("</tbody></table></div>");

            sb.Append("<div class='card'><h2>Hour-by-Hour Timeline</h2><table><thead><tr><th>Hour</th><th>Slot</th><th>Active</th><th>Idle</th><th>Switches</th></tr></thead><tbody>");
            foreach (var h in hours)
                sb.Append("<tr><td>").Append(HtmlEsc((string)h["label"])).Append("</td><td>").Append(HtmlEsc((string)h["slot"])).Append("</td><td>").Append(FmtDur((int)h["activeSeconds"])).Append("</td><td>").Append(FmtDur((int)h["idleSeconds"])).Append("</td><td>").Append((int)h["switches"]).Append("</td></tr>");
            sb.Append("</tbody></table></div></div></body></html>");
            return sb.ToString();
        }

        public static Dictionary<string, object> BuildBragDocument(
            List<DailySummary> allDays,
            AppConfig cfg,
            List<NoteItem> notes,
            Dictionary<string, object> ghActivity,
            int rangeDays)
        {
            int daysWindow = Math.Max(7, Math.Min(365, rangeDays <= 0 ? 7 : rangeDays));
            DateTime endDt = DateTime.Today;
            DateTime startDt = endDt.AddDays(-(daysWindow - 1));
            string startStr = startDt.ToString("yyyy-MM-dd");
            string endStr = endDt.ToString("yyyy-MM-dd");

            int activeDays = 0, totalActSec = 0, totalProdSec = 0, totalWasteSec = 0, scoreSum = 0;
            var projTotals = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

            foreach (DailySummary d in allDays)
            {
                if (string.Compare(d.date ?? "", startStr, StringComparison.Ordinal) < 0 ||
                    string.Compare(d.date ?? "", endStr, StringComparison.Ordinal) > 0) continue;

                var rep = Analyze(d, cfg, null);
                if (d.activeSeconds >= 60)
                {
                    activeDays++;
                    scoreSum += rep.ContainsKey("focusScore") ? (int)rep["focusScore"] : 0;
                }
                totalActSec += d.activeSeconds;
                totalProdSec += rep.ContainsKey("officeProductiveSec") ? (int)rep["officeProductiveSec"] : 0;
                totalWasteSec += rep.ContainsKey("officeTotalWastedSec") ? (int)rep["officeTotalWastedSec"] : 0;

                if (rep.ContainsKey("projects"))
                {
                    var projs = rep["projects"] as List<Dictionary<string, object>>;
                    if (projs != null)
                    {
                        foreach (var p in projs)
                        {
                            string nm = Convert.ToString(p["name"]);
                            projTotals[nm] = (projTotals.ContainsKey(nm) ? projTotals[nm] : 0) + Convert.ToInt32(p["seconds"]);
                        }
                    }
                }
            }

            var commitsInWindow = new List<Dictionary<string, object>>();
            var mergedPrsInWindow = new List<Dictionary<string, object>>();
            if (ghActivity != null)
            {
                var commits = ghActivity.ContainsKey("myCommits") ? ghActivity["myCommits"] as List<Dictionary<string, object>> : null;
                if (commits != null)
                {
                    foreach (var c in commits)
                    {
                        string cd = c.ContainsKey("date") ? Convert.ToString(c["date"]) : "";
                        if (string.Compare(cd, startStr, StringComparison.Ordinal) >= 0) commitsInWindow.Add(c);
                    }
                }
                var prs = ghActivity.ContainsKey("pullRequests") ? ghActivity["pullRequests"] as List<Dictionary<string, object>> : null;
                if (prs != null)
                {
                    foreach (var pr in prs)
                    {
                        string state = pr.ContainsKey("state") ? Convert.ToString(pr["state"]) : "";
                        string ts = pr.ContainsKey("timestampLocal") ? Convert.ToString(pr["timestampLocal"]) : "";
                        string prDate = ts.Length >= 10 ? ts.Substring(0, 10) : "";
                        if (state == "merged" && string.Compare(prDate, startStr, StringComparison.Ordinal) >= 0)
                            mergedPrsInWindow.Add(pr);
                    }
                }
            }

            var learningNotes = new List<string>();
            if (notes != null)
            {
                foreach (NoteItem n in notes)
                {
                    if (n.archived) continue;
                    string txt = (n.content ?? "") + " " + (n.tag ?? "");
                    if (txt.IndexOf("#til", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        txt.IndexOf("#decision", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        txt.IndexOf("#postmortem", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        string firstLine = (n.content ?? "").Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)[0];
                        learningNotes.Add(firstLine.Length > 120 ? firstLine.Substring(0, 117) + "..." : firstLine);
                    }
                }
            }

            var projRows = new List<Dictionary<string, object>>();
            foreach (var kv in projTotals)
                projRows.Add(new Dictionary<string, object> { { "name", kv.Key }, { "seconds", kv.Value }, { "duration", FmtDur(kv.Value) } });
            projRows.Sort(delegate(Dictionary<string, object> a, Dictionary<string, object> b) { return ((int)b["seconds"]).CompareTo((int)a["seconds"]); });

            StringBuilder md = new StringBuilder();
            md.AppendLine("# Career Brag & Impact Summary (" + startStr + " to " + endStr + ")");
            md.AppendLine();
            md.AppendLine("## Execution Metrics (" + daysWindow + "-Day Window)");
            md.AppendLine("- **Active Workdays:** " + activeDays + " days · **Total Tracked:** " + FmtDur(totalActSec));
            md.AppendLine("- **Office Deep Focus:** " + FmtDur(totalProdSec) + " · **Avg Focus Score:** " + (activeDays > 0 ? (int)Math.Round(scoreSum / (double)activeDays) : 0) + "%");
            md.AppendLine("- **Shipped Code:** " + commitsInWindow.Count + " GitHub commits · " + mergedPrsInWindow.Count + " merged PRs");

            if (projRows.Count > 0)
            {
                md.AppendLine();
                md.AppendLine("## Project & Initiative Investment");
                for (int i = 0; i < Math.Min(6, projRows.Count); i++)
                    md.AppendLine("- **" + projRows[i]["name"] + "**: " + projRows[i]["duration"]);
            }

            if (mergedPrsInWindow.Count > 0)
            {
                md.AppendLine();
                md.AppendLine("## Pull Requests Merged");
                for (int i = 0; i < Math.Min(12, mergedPrsInWindow.Count); i++)
                {
                    var pr = mergedPrsInWindow[i];
                    md.AppendLine("- [" + pr["repo"] + "] #" + pr["number"] + " " + pr["title"] + " (" + pr["timestampLocal"] + ")");
                }
            }

            if (learningNotes.Count > 0)
            {
                md.AppendLine();
                md.AppendLine("## Engineering Learnings & Decisions (#til / #decision)");
                for (int i = 0; i < Math.Min(8, learningNotes.Count); i++)
                    md.AppendLine("- " + learningNotes[i]);
            }

            return new Dictionary<string, object>
            {
                { "rangeDays", daysWindow },
                { "startStr", startStr },
                { "endStr", endStr },
                { "activeDays", activeDays },
                { "totalActiveSec", totalActSec },
                { "officeProductiveSec", totalProdSec },
                { "officeWasteSec", totalWasteSec },
                { "avgFocusScore", activeDays > 0 ? (int)Math.Round(scoreSum / (double)activeDays) : 0 },
                { "commitsCount", commitsInWindow.Count },
                { "mergedPrsCount", mergedPrsInWindow.Count },
                { "projects", projRows },
                { "mergedPrs", mergedPrsInWindow },
                { "learningNotes", learningNotes },
                { "markdown", md.ToString().TrimEnd() }
            };
        }

        public static Dictionary<string, object> BuildRecoverySnapshot(
            List<DailySummary> days, DailySummary today, AppConfig cfg, int distractionStreakSec)
        {
            int distractionUsedSec = 0;
            if (today != null && today.apps != null)
            {
                foreach (AppStats a in today.apps.Values)
                {
                    string cat = ResolveEffectiveCategory(cfg, a.appName, "");
                    if (string.Equals(cat, "Entertainment", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(cat, "Entertainment / Social", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(cat, "Distraction", StringComparison.OrdinalIgnoreCase))
                        distractionUsedSec += a.activeSeconds;
                }
            }
            int budgetSec = Math.Max(5, cfg != null && cfg.dailyDistractionLimitMinutes > 0 ? cfg.dailyDistractionLimitMinutes : 35) * 60;
            int score = 100;
            var reasons = new List<string>();
            if (days != null && days.Count > 0)
            {
                int lateNights = 0, weekendHeavy = 0, missingLunch = 0;
                DateTime minDate = DateTime.Today.AddDays(-6);
                foreach (DailySummary d in days)
                {
                    DateTime dt;
                    if (!DateTime.TryParseExact(d.date ?? "", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out dt)) continue;
                    if (dt.Date < minDate) continue;
                    int lateSec = 0, midIdle = 0;
                    if (d.hourly != null)
                    {
                        foreach (HourBucket hb in d.hourly)
                        {
                            if (hb.hour >= 22) lateSec += hb.activeSeconds;
                            if (hb.hour >= 12 && hb.hour <= 14) midIdle += hb.idleSeconds;
                        }
                    }
                    if (lateSec >= 1800) lateNights++;
                    if ((dt.DayOfWeek == DayOfWeek.Saturday || dt.DayOfWeek == DayOfWeek.Sunday) && d.activeSeconds > 4 * 3600) weekendHeavy++;
                    if (d.activeSeconds > 6 * 3600 && midIdle < 900) missingLunch++;
                }
                if (lateNights >= 2) { score -= lateNights * 10; reasons.Add(lateNights + " late nights (>22:00)"); }
                if (weekendHeavy > 0) { score -= weekendHeavy * 12; reasons.Add(weekendHeavy + " heavy weekend day(s)"); }
                if (missingLunch >= 2) { score -= missingLunch * 6; reasons.Add(missingLunch + " days without midday break"); }
            }
            score = Math.Max(15, Math.Min(100, score));
            string status = score >= 80 ? "Balanced" : (score >= 55 ? "Watch Strain" : "Overworked");
            string reason = reasons.Count == 0 ? "Sustainable work & rest cadence across last 7 days" : string.Join(" · ", reasons);

            return new Dictionary<string, object>
            {
                { "recoveryScore", score },
                { "recoveryStatus", status },
                { "recoveryReason", reason },
                { "distractionUsedSecondsToday", distractionUsedSec },
                { "distractionBudgetSeconds", budgetSec },
                { "continuousDistractionSeconds", distractionStreakSec },
                { "distractionWarning80", distractionUsedSec >= (int)(budgetSec * 0.8) },
                { "distractionOverBudget", distractionUsedSec >= budgetSec }
            };
        }

        public static Dictionary<string, object> BuildActivityAnalytics(List<DailySummary> allDays, AppConfig cfg, string todayStr)
        {
            DateTime endDt;
            if (!DateTime.TryParseExact(todayStr ?? "", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out endDt))
                endDt = DateTime.Today;

            var byDate = new Dictionary<string, DailySummary>(StringComparer.Ordinal);
            if (allDays != null)
            {
                foreach (DailySummary d in allDays)
                    if (d != null && !string.IsNullOrEmpty(d.date)) byDate[d.date] = d;
            }

            // 1. 30-day trend series
            var trend30 = new List<Dictionary<string, object>>();
            int weekAct = 0, prevWeekAct = 0, weekSwitches = 0, prevWeekSwitches = 0;
            int weekScoreSum = 0, weekScoreDays = 0, prevScoreSum = 0, prevScoreDays = 0;
            int deepestBlockSec = 0;

            // 2. Category aggregation & per-category top apps (30d & 7d)
            var catSec30 = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var catApps30 = new Dictionary<string, Dictionary<string, int>>(StringComparer.OrdinalIgnoreCase);
            var appAgg30 = new Dictionary<string, Dictionary<string, int>>(StringComparer.OrdinalIgnoreCase);
            var appCatMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            // 3. 7x15 Golden-Hours Matrix (Mon=0..Sun=6 x Hours 8..22)
            int[,] heatSec = new int[7, 15];
            int[,] heatDeep = new int[7, 15];
            int[] hourTotal = new int[24];

            for (int offset = 29; offset >= 0; offset--)
            {
                DateTime dt = endDt.AddDays(-offset);
                string key = dt.ToString("yyyy-MM-dd");
                DailySummary d;
                byDate.TryGetValue(key, out d);

                int act = 0, deep = 0, waste = 0, score = 0, sw = 0;
                string topApp = "";
                if (d != null)
                {
                    var rep = Analyze(d, cfg, null);
                    act = d.activeSeconds;
                    deep = rep.ContainsKey("officeProductiveSec") ? Convert.ToInt32(rep["officeProductiveSec"]) : 0;
                    waste = rep.ContainsKey("officeTotalWastedSec") ? Convert.ToInt32(rep["officeTotalWastedSec"]) : 0;
                    score = rep.ContainsKey("focusScore") ? Convert.ToInt32(rep["focusScore"]) : 0;
                    sw = d.totalAppSwitches;
                    topApp = StorageService.GetTopAppName(d);
                    if (rep.ContainsKey("longestDeepBlockSec"))
                    {
                        int lb = Convert.ToInt32(rep["longestDeepBlockSec"]);
                        if (lb > deepestBlockSec) deepestBlockSec = lb;
                    }

                    // Aggregate categories & apps
                    if (d.apps != null)
                    {
                        foreach (AppStats a in d.apps.Values)
                        {
                            if (cfg != null && cfg.ignoredApps != null && cfg.ignoredApps.Contains(a.processName)) continue;
                            string nm = string.IsNullOrEmpty(a.appName) ? a.processName : a.appName;
                            if (string.IsNullOrEmpty(nm) || a.activeSeconds <= 0) continue;
                            string cat = ResolveEffectiveCategory(cfg, nm, "");
                            catSec30[cat] = (catSec30.ContainsKey(cat) ? catSec30[cat] : 0) + a.activeSeconds;
                            if (!catApps30.ContainsKey(cat)) catApps30[cat] = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                            catApps30[cat][nm] = (catApps30[cat].ContainsKey(nm) ? catApps30[cat][nm] : 0) + a.activeSeconds;

                            appCatMap[nm] = cat;
                            if (!appAgg30.ContainsKey(nm))
                                appAgg30[nm] = new Dictionary<string, int> { { "sec", 0 }, { "focus", 0 }, { "keys", 0 }, { "clicks", 0 } };
                            appAgg30[nm]["sec"] += a.activeSeconds;
                            appAgg30[nm]["focus"] += a.focusCount;
                            appAgg30[nm]["keys"] += a.keystrokes;
                            appAgg30[nm]["clicks"] += a.leftClicks + a.rightClicks + a.middleClicks;
                        }
                    }

                    // Populate Mon-Sun x 08..22 heatmap (hourly first, fallback to timeline if hourly empty)
                    int dowIdx = ((int)dt.DayOfWeek + 6) % 7; // Mon=0..Sun=6
                    bool hourlyHasData = false;
                    if (d.hourly != null)
                    {
                        foreach (HourBucket hb in d.hourly)
                        {
                            if (hb.hour >= 0 && hb.hour < 24 && hb.activeSeconds > 0)
                            {
                                hourlyHasData = true;
                                hourTotal[hb.hour] += hb.activeSeconds;
                                if (hb.hour >= 8 && hb.hour <= 22)
                                    heatSec[dowIdx, hb.hour - 8] += hb.activeSeconds;
                            }
                        }
                    }
                    if (!hourlyHasData && d.timeline != null)
                    {
                        foreach (TimelineEntry te in d.timeline)
                        {
                            if (te.type == "idle" || te.type == "event" || te.seconds <= 0) continue;
                            DateTime ts;
                            if (!DateTime.TryParse(te.start, out ts)) continue;
                            int hh = ts.Hour;
                            if (hh >= 0 && hh < 24) hourTotal[hh] += te.seconds;
                            if (hh >= 8 && hh <= 22)
                            {
                                heatSec[dowIdx, hh - 8] += te.seconds;
                                if (IsCoreProductiveCategory(ResolveEffectiveCategory(cfg, te.app, te.title)))
                                    heatDeep[dowIdx, hh - 8] += te.seconds;
                            }
                        }
                    }
                    else if (d.timeline != null)
                    {
                        foreach (TimelineEntry te in d.timeline)
                        {
                            if (te.type == "idle" || te.type == "event" || te.seconds <= 0) continue;
                            DateTime ts;
                            if (!DateTime.TryParse(te.start, out ts)) continue;
                            if (ts.Hour >= 8 && ts.Hour <= 22 && IsCoreProductiveCategory(ResolveEffectiveCategory(cfg, te.app, te.title)))
                                heatDeep[dowIdx, ts.Hour - 8] += te.seconds;
                        }
                    }
                }

                if (offset <= 6)
                {
                    weekAct += act; weekSwitches += sw;
                    if (act >= 60) { weekScoreSum += score; weekScoreDays++; }
                }
                else if (offset <= 13)
                {
                    prevWeekAct += act; prevWeekSwitches += sw;
                    if (act >= 60) { prevScoreSum += score; prevScoreDays++; }
                }

                trend30.Add(new Dictionary<string, object>
                {
                    { "date", key },
                    { "label", dt.ToString("MMM dd", CultureInfo.InvariantCulture) },
                    { "shortDay", dt.ToString("dd", CultureInfo.InvariantCulture) },
                    { "activeSec", act },
                    { "deepSec", deep },
                    { "wasteSec", waste },
                    { "focusScore", score },
                    { "switches", sw },
                    { "topApp", topApp }
                });
            }

            // Categories array with nested top 4 apps
            var catList = new List<Dictionary<string, object>>();
            int totalCatSec = 0;
            foreach (var kv in catSec30) totalCatSec += kv.Value;
            foreach (var kv in catSec30)
            {
                var topSub = new List<Dictionary<string, object>>();
                if (catApps30.ContainsKey(kv.Key))
                {
                    foreach (var ak in catApps30[kv.Key])
                        topSub.Add(new Dictionary<string, object> { { "name", ak.Key }, { "seconds", ak.Value } });
                    topSub.Sort(delegate(Dictionary<string, object> a, Dictionary<string, object> b) { return ((int)b["seconds"]).CompareTo((int)a["seconds"]); });
                    if (topSub.Count > 5) topSub = topSub.GetRange(0, 5);
                }
                catList.Add(new Dictionary<string, object>
                {
                    { "name", kv.Key },
                    { "seconds", kv.Value },
                    { "pct", totalCatSec > 0 ? Math.Round(100.0 * kv.Value / totalCatSec, 1) : 0 },
                    { "topApps", topSub }
                });
            }
            catList.Sort(delegate(Dictionary<string, object> a, Dictionary<string, object> b) { return ((int)b["seconds"]).CompareTo((int)a["seconds"]); });

            // App Flow vs Context-Switch list
            var appFlow = new List<Dictionary<string, object>>();
            foreach (var kv in appAgg30)
            {
                int sec = kv.Value["sec"];
                int foc = kv.Value["focus"];
                double hrs = Math.Max(0.1, sec / 3600.0);
                double swPerHr = Math.Round(foc / hrs, 1);
                string cat = appCatMap.ContainsKey(kv.Key) ? appCatMap[kv.Key] : "Other";
                appFlow.Add(new Dictionary<string, object>
                {
                    { "appName", kv.Key },
                    { "category", cat },
                    { "isDeep", IsCoreProductiveCategory(cat) },
                    { "seconds", sec },
                    { "focusCount", foc },
                    { "switchesPerHour", swPerHr },
                    { "keys", kv.Value["keys"] },
                    { "clicks", kv.Value["clicks"] }
                });
            }
            appFlow.Sort(delegate(Dictionary<string, object> a, Dictionary<string, object> b) { return ((int)b["seconds"]).CompareTo((int)a["seconds"]); });
            if (appFlow.Count > 12) appFlow = appFlow.GetRange(0, 12);

            // Flatten 7x15 heatmap rows
            string[] dowNames = new[] { "Mon", "Tue", "Wed", "Thu", "Fri", "Sat", "Sun" };
            var heatRows = new List<Dictionary<string, object>>();
            int maxHeat = 1;
            for (int r = 0; r < 7; r++)
                for (int c = 0; c < 15; c++)
                    if (heatSec[r, c] > maxHeat) maxHeat = heatSec[r, c];

            for (int r = 0; r < 7; r++)
            {
                var cells = new List<Dictionary<string, object>>();
                for (int c = 0; c < 15; c++)
                {
                    cells.Add(new Dictionary<string, object>
                    {
                        { "hour", c + 8 },
                        { "sec", heatSec[r, c] },
                        { "deepSec", heatDeep[r, c] },
                        { "ratio", Math.Round((double)heatSec[r, c] / maxHeat, 2) }
                    });
                }
                heatRows.Add(new Dictionary<string, object> { { "day", dowNames[r] }, { "cells", cells } });
            }

            int bestH = 10, bestSec = -1;
            for (int h = 0; h < 24; h++)
                if (hourTotal[h] > bestSec) { bestSec = hourTotal[h]; bestH = h; }

            var hourBars = new List<Dictionary<string, object>>();
            for (int h = 8; h <= 22; h++)
                hourBars.Add(new Dictionary<string, object> { { "hour", h }, { "label", h.ToString("00") }, { "activeSeconds", hourTotal[h] } });

            int wkAvgScore = weekScoreDays > 0 ? (int)Math.Round(weekScoreSum / (double)weekScoreDays) : 0;
            int prevAvgScore = prevScoreDays > 0 ? (int)Math.Round(prevScoreSum / (double)prevScoreDays) : 0;

            return new Dictionary<string, object>
            {
                { "trend30", trend30 },
                { "categories", catList },
                { "appFlow", appFlow },
                { "heatmap", heatRows },
                { "hourlyTotals", hourBars },
                { "weekActiveSec", weekAct },
                { "prevWeekActiveSec", prevWeekAct },
                { "weekFocusAvg", wkAvgScore },
                { "prevWeekFocusAvg", prevAvgScore },
                { "weekSwitches", weekSwitches },
                { "prevWeekSwitches", prevWeekSwitches },
                { "deepestBlockSec", deepestBlockSec },
                { "peakHourLabel", bestSec > 0 ? bestH.ToString("00") + ":00 – " + ((bestH + 1) % 24).ToString("00") + ":00" : "--:--" }
            };
        }
    }
}
