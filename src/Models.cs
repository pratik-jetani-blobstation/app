using System;
using System.Collections.Generic;

namespace WorklogDesktop
{
    public static class AppInfo
    {
        public const string Version = "4.0.0";
        public const string RepoSlug = "pratik-jetani-blobstation/app";
    }

    public class ProjectRule
    {
        public string name { get; set; }
        public string matchPattern { get; set; }
        public string category { get; set; }
        public string color { get; set; }
    }

    public class AppConfig
    {
        public string dataDir { get; set; }
        public int pollIntervalMs { get; set; }
        public int idleThresholdSeconds { get; set; }
        public int saveIntervalSeconds { get; set; }
        public double dailyGoalHours { get; set; }
        public bool workdaysOnlyStreak { get; set; }
        public bool trackClicks { get; set; }
        public bool trackKeyCount { get; set; }
        public bool startWithWindows { get; set; }
        public bool autoCheckUpdates { get; set; }
        public bool enableDistractionNudge { get; set; }
        public int distractionNudgeMinutes { get; set; }
        public bool enableAmbientFx { get; set; }
        public string heatmapTheme { get; set; }
        public string githubUsername { get; set; }
        public bool quietBackgroundMode { get; set; }
        public string uiThemeMode { get; set; }
        public bool hideAnimeAccents { get; set; }
        public bool sidebarCollapsed { get; set; }
        public int dailyDistractionLimitMinutes { get; set; }
        public int preferredPort { get; set; }
        public bool enableClipboardVault { get; set; }
        public int clipboardRetentionDays { get; set; }
        public int clipboardMaxItems { get; set; }
        public bool enableGlobalQuickCapture { get; set; }
        public bool enableEyeCareCue { get; set; }
        public int eyeBreakMinutes { get; set; }
        public int hydrationMinutes { get; set; }
        public int dailyWaterTarget { get; set; }
        public bool enableFocusShield { get; set; }
        public bool showSkillXp { get; set; }
        public bool ollamaEnabled { get; set; }
        public string ollamaModel { get; set; }
        public List<string> mutedRepos { get; set; }
        public List<string> ignoredApps { get; set; }
        public List<string> ignoredTitleKeywords { get; set; }
        public List<string> gitRepoRoots { get; set; }
        public List<ProjectRule> projectRules { get; set; }
        public Dictionary<string, string> appAliases { get; set; }
        public Dictionary<string, string> appCategories { get; set; }

        public AppConfig()
        {
            dataDir = "";
            pollIntervalMs = 1000;
            idleThresholdSeconds = 180;
            saveIntervalSeconds = 10;
            dailyGoalHours = 8.0;
            workdaysOnlyStreak = true;
            trackClicks = true;
            trackKeyCount = true;
            startWithWindows = false;
            autoCheckUpdates = true;
            enableDistractionNudge = false;
            distractionNudgeMinutes = 10;
            enableAmbientFx = false;
            heatmapTheme = "anime-gear5";
            githubUsername = "pratik-jetani-blobstation";
            quietBackgroundMode = true;
            uiThemeMode = "anime-studio";
            hideAnimeAccents = false;
            sidebarCollapsed = false;
            dailyDistractionLimitMinutes = 35;
            preferredPort = 48210;
            enableClipboardVault = true;
            clipboardRetentionDays = 14;
            clipboardMaxItems = 500;
            enableGlobalQuickCapture = false;
            enableEyeCareCue = true;
            eyeBreakMinutes = 20;
            hydrationMinutes = 45;
            dailyWaterTarget = 8;
            enableFocusShield = false;
            showSkillXp = true;
            ollamaEnabled = false;
            ollamaModel = "llama3.2";
            mutedRepos = new List<string>();
            ignoredApps = new List<string>
            {
                "LockApp", "ScreenClippingHost", "SearchHost", "ShellExperienceHost",
                "ShellHost", "PickerHost", "msedgewebview2", "OpenWith",
                "copilotapphost", "ApplicationFrameHost", "StartMenuExperienceHost", "TextInputHost"
            };
            ignoredTitleKeywords = new List<string> { "InPrivate", "Incognito", "1Password", "Bitwarden", "KeePass" };
            gitRepoRoots = new List<string>();
            projectRules = new List<ProjectRule>
            {
                new ProjectRule { name = "Upskill Studio", matchPattern = "worklog|upskill|pratik-jetani-blobstation/app", category = "Coding & DevTools", color = "#8b5cf6" },
                new ProjectRule { name = "HRMS Platform", matchPattern = "hrms|blob_assets", category = "Coding & DevTools", color = "#38bdf8" },
                new ProjectRule { name = "Intern Training", matchPattern = "interntraining", category = "Coding & DevTools", color = "#34d399" }
            };
            appAliases = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                { "Code", "VS Code" },
                { "Cursor", "Cursor" },
                { "Antigravity IDE", "Antigravity IDE" },
                { "chrome", "Google Chrome" },
                { "msedge", "Microsoft Edge" },
                { "brave", "Brave Browser" },
                { "firefox", "Firefox" },
                { "WindowsTerminal", "Windows Terminal" },
                { "powershell", "PowerShell" },
                { "pwsh", "PowerShell 7" },
                { "explorer", "File Explorer" },
                { "GitHubDesktop", "GitHub Desktop" },
                { "dbeaver", "DBeaver" },
                { "Docker Desktop", "Docker Desktop" },
                { "ms-teams", "Microsoft Teams" },
                { "Teams", "Microsoft Teams" },
                { "slack", "Slack" },
                { "Discord", "Discord" },
                { "OUTLOOK", "Outlook" },
                { "olk", "Outlook" },
                { "WhatsApp", "WhatsApp" },
                { "Spotify", "Spotify" },
                { "Notion", "Notion" },
                { "Figma", "Figma" },
                { "Postman", "Postman" },
                { "CalculatorApp", "Calculator" },
                { "SnippingTool", "Snipping Tool" }
            };
            appCategories = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                { "VS Code", "Coding & DevTools" },
                { "Cursor", "Coding & DevTools" },
                { "Antigravity IDE", "Coding & DevTools" },
                { "Windows Terminal", "Coding & DevTools" },
                { "PowerShell", "Coding & DevTools" },
                { "PowerShell 7", "Coding & DevTools" },
                { "Postman", "Coding & DevTools" },
                { "DBeaver", "Coding & DevTools" },
                { "GitHub Desktop", "Coding & DevTools" },
                { "GitHubDesktop", "Coding & DevTools" },
                { "Docker Desktop", "Coding & DevTools" },
                { "Google Chrome", "Browser" },
                { "Microsoft Edge", "Browser" },
                { "Brave Browser", "Browser" },
                { "Firefox", "Browser" },
                { "Microsoft Teams", "Meetings & Calls" },
                { "Slack", "Meetings & Calls" },
                { "Discord", "Meetings & Calls" },
                { "Outlook", "Meetings & Calls" },
                { "WhatsApp", "Meetings & Calls" },
                { "Spotify", "Entertainment" },
                { "Notion", "Notes & Docs" },
                { "Figma", "Design" },
                { "File Explorer", "System" },
                { "Calculator", "System" },
                { "Snipping Tool", "System" }
            };
        }
    }

    public class AppStats
    {
        public string appName { get; set; }
        public string processName { get; set; }
        public string category { get; set; }
        public int launchCount { get; set; }
        public int focusCount { get; set; }
        public int activeSeconds { get; set; }
        public int leftClicks { get; set; }
        public int rightClicks { get; set; }
        public int middleClicks { get; set; }
        public int scrolls { get; set; }
        public int keystrokes { get; set; }
        public int notificationCount { get; set; }
    }

    public class WindowStats
    {
        public string appName { get; set; }
        public string title { get; set; }
        public int focusCount { get; set; }
        public int activeSeconds { get; set; }
        public int clicks { get; set; }
        public int keystrokes { get; set; }
        public string firstSeen { get; set; }
        public string lastSeen { get; set; }
    }

    public class HourBucket
    {
        public int hour { get; set; }
        public int activeSeconds { get; set; }
        public int idleSeconds { get; set; }
        public int clicks { get; set; }
        public int keystrokes { get; set; }
        public int switches { get; set; }
    }

    public class TimelineEntry
    {
        public string type { get; set; }
        public string label { get; set; }
        public string app { get; set; }
        public string title { get; set; }
        public string start { get; set; }
        public string end { get; set; }
        public int seconds { get; set; }
        public int clicks { get; set; }
        public int keystrokes { get; set; }
    }

    public class NoteItem
    {
        public string id { get; set; }
        public string title { get; set; }
        public string content { get; set; }
        public string tag { get; set; }
        public bool pinned { get; set; }
        public string color { get; set; }
        public bool archived { get; set; }
        public string createdAt { get; set; }
        public string updatedAt { get; set; }
    }

    public class DailySummary
    {
        public string date { get; set; }
        public string bootTime { get; set; }
        public string firstSeen { get; set; }
        public string lastSeen { get; set; }
        public string shutdownTime { get; set; }
        public int activeSeconds { get; set; }
        public int idleSeconds { get; set; }
        public int totalLeftClicks { get; set; }
        public int totalRightClicks { get; set; }
        public int totalMiddleClicks { get; set; }
        public int totalScrolls { get; set; }
        public int totalKeystrokes { get; set; }
        public int totalAppSwitches { get; set; }
        public Dictionary<string, AppStats> apps { get; set; }
        public Dictionary<string, WindowStats> windows { get; set; }
        public List<HourBucket> hourly { get; set; }
        public List<TimelineEntry> timeline { get; set; }

        public DailySummary()
        {
            apps = new Dictionary<string, AppStats>(StringComparer.OrdinalIgnoreCase);
            windows = new Dictionary<string, WindowStats>(StringComparer.OrdinalIgnoreCase);
            hourly = new List<HourBucket>();
            timeline = new List<TimelineEntry>();
        }
    }

    public class StreakPair
    {
        public int current { get; set; }
        public int longest { get; set; }
    }

    public class StreakSummary
    {
        public StreakPair activity { get; set; }
        public StreakPair goal { get; set; }
        public int activeDaysCount { get; set; }

        public StreakSummary()
        {
            activity = new StreakPair();
            goal = new StreakPair();
        }
    }

    public class CalendarSourceConfig
    {
        public string id { get; set; }
        public string name { get; set; }
        public string type { get; set; }         // "ics-url" | "ics-file" | "manual"
        public string location { get; set; }
        public string color { get; set; }
        public bool enabled { get; set; }
        public int refreshMinutes { get; set; }
        public string lastSyncedAt { get; set; }
        public string lastError { get; set; }
    }

    public class CalendarEventItem
    {
        public string uid { get; set; }
        public string sourceId { get; set; }
        public string title { get; set; }
        public string startIso { get; set; }
        public string endIso { get; set; }
        public bool isAllDay { get; set; }
        public string joinUrl { get; set; }
        public string rrule { get; set; }        // e.g. FREQ=WEEKLY;BYDAY=MO,TU,WE,TH,FR
        public string startHHMM { get; set; }    // for manual recurring rules
        public int durationMinutes { get; set; } // for manual recurring rules
        public bool muted { get; set; }
    }

    public class DailyIntentionItem
    {
        public string id { get; set; }
        public string date { get; set; }
        public string text { get; set; }
        public string linkedTaskId { get; set; }
        public string project { get; set; }
        public bool done { get; set; }
        public string completedAt { get; set; }
    }

    public class SubTaskItem
    {
        public string id { get; set; }
        public string text { get; set; }
        public bool done { get; set; }
    }

    public class TaskItem
    {
        public string id { get; set; }
        public string title { get; set; }
        public string description { get; set; }
        public string status { get; set; }       // "inbox" | "today" | "doing" | "done" | "archived"
        public string priority { get; set; }     // "P0" | "P1" | "P2" | "P3"
        public string project { get; set; }
        public string tag { get; set; }
        public string dueDate { get; set; }
        public int estimatedMinutes { get; set; }
        public int trackedSeconds { get; set; }
        public List<SubTaskItem> subtasks { get; set; }
        public string linkedBranch { get; set; }
        public string createdAt { get; set; }
        public string completedAt { get; set; }
    }

    public class HabitDefinition
    {
        public string id { get; set; }
        public string name { get; set; }
        public string cadence { get; set; }      // "daily" | "workdays"
        public string type { get; set; }         // "boolean" | "counter" | "auto"
        public int targetCount { get; set; }
        public string autoRule { get; set; }     // "eye_breaks" | "clean_shutdown" | "zero_am_distraction" | ""
        public bool active { get; set; }
    }

    public class HabitDayLog
    {
        public string date { get; set; }
        public Dictionary<string, int> counts { get; set; }
    }

    public class HabitStoreData
    {
        public List<HabitDefinition> definitions { get; set; }
        public List<HabitDayLog> logs { get; set; }

        public HabitStoreData()
        {
            definitions = new List<HabitDefinition>();
            logs = new List<HabitDayLog>();
        }
    }

    public class SkillNode
    {
        public string name { get; set; }
        public int level { get; set; }
        public int xp { get; set; }
        public int nextLevelXp { get; set; }
        public int progressPct { get; set; }
        public string color { get; set; }
        public string summary { get; set; }
    }

    public class LearningQueueItem
    {
        public string id { get; set; }
        public string title { get; set; }
        public string url { get; set; }
        public string tag { get; set; }
        public int estMinutes { get; set; }
        public bool done { get; set; }
        public string addedAt { get; set; }
        public string completedAt { get; set; }
    }

    public class RenewalReminderItem
    {
        public string id { get; set; }
        public string title { get; set; }
        public string dueDate { get; set; }      // yyyy-MM-dd
        public string cadence { get; set; }      // "once" | "monthly" | "yearly"
        public int leadDays { get; set; }
        public string notes { get; set; }
        public bool paid { get; set; }
    }

    public class ClipboardEntry
    {
        public string id { get; set; }
        public string hash { get; set; }
        public string text { get; set; }
        public string kind { get; set; }         // "URL" | "Git" | "SQL" | "JSON" | "Shell" | "Code" | "Text"
        public string sourceApp { get; set; }
        public bool pinned { get; set; }
        public int copyCount { get; set; }
        public string firstCopiedAt { get; set; }
        public string lastCopiedAt { get; set; }
    }

    public class SnippetTemplate
    {
        public string id { get; set; }
        public string title { get; set; }
        public string folder { get; set; }
        public string body { get; set; }
        public string updatedAt { get; set; }
    }

    public class WellnessRuntimeSnapshot
    {
        public int continuousScreenSeconds { get; set; }
        public bool eyeBreakRecommended { get; set; }
        public int eyeBreakThresholdMinutes { get; set; }
        public int eyeBreaksCompletedToday { get; set; }
        public int waterGlassesToday { get; set; }
        public int waterTargetGlasses { get; set; }
        public int minutesSinceLastWater { get; set; }
        public bool hydrationDue { get; set; }
        public int distractionUsedSecondsToday { get; set; }
        public int distractionBudgetSeconds { get; set; }
        public int continuousDistractionSeconds { get; set; }
        public bool distractionWarning80 { get; set; }
        public bool distractionOverBudget { get; set; }
        public bool focusShieldActive { get; set; }
        public int recoveryScore { get; set; }
        public string recoveryStatus { get; set; }
        public string recoveryReason { get; set; }
    }
}
