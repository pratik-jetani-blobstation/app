using System;
using System.Collections.Generic;
using System.Globalization;

namespace WorklogDesktop
{
    /// <summary>
    /// Ergonomic Wellness & Distraction Budget Engine:
    /// - Automatic 20-20-20 Eye Rule (resets cleanly on >=20s natural rest)
    /// - Hydration counter linked to Daily Water Habit
    /// - 80%/100% Distraction Budget tracking
    /// - Deterministic 0-100 Weekly Recovery & Burnout Score
    /// </summary>
    public sealed class WellnessEngine
    {
        private readonly object _lock = new object();
        private int _continuousScreenSec;
        private int _secondsSinceLastWater;
        private int _idleRestAccumulatorSec;
        private bool _eyeAlertActive;

        public void RecordActiveTick(int stepSec, bool isDistraction, AppConfig cfg, TaskHabitEngine tasksHabits)
        {
            if (cfg == null) return;
            lock (_lock)
            {
                _idleRestAccumulatorSec = 0;
                _continuousScreenSec += stepSec;
                _secondsSinceLastWater += stepSec;

                int eyeThresh = Math.Max(5, cfg.eyeBreakMinutes > 0 ? cfg.eyeBreakMinutes : 20) * 60;
                if (cfg.enableEyeCareCue && _continuousScreenSec >= eyeThresh)
                    _eyeAlertActive = true;
            }
        }

        public void RecordIdleTick(int stepSec, AppConfig cfg, TaskHabitEngine tasksHabits)
        {
            if (cfg == null) return;
            bool triggerBreakCredit = false;
            lock (_lock)
            {
                _idleRestAccumulatorSec += stepSec;
                // Natural >= 20s pause resets eye strain counter cleanly and credits Eye Care habit if cue was active
                if (_idleRestAccumulatorSec >= 20)
                {
                    if (_eyeAlertActive) triggerBreakCredit = true;
                    _continuousScreenSec = 0;
                    _eyeAlertActive = false;
                }
            }
            if (triggerBreakCredit && tasksHabits != null)
            {
                tasksHabits.SetHabitCount("hab-eyes", DateTime.Now.ToString("yyyy-MM-dd"), 1, true);
            }
        }

        public void LogWaterGlass(TaskHabitEngine tasksHabits)
        {
            lock (_lock) { _secondsSinceLastWater = 0; }
            if (tasksHabits != null)
                tasksHabits.SetHabitCount("hab-water", DateTime.Now.ToString("yyyy-MM-dd"), 1, true);
        }

        public void AcknowledgeEyeBreak(TaskHabitEngine tasksHabits)
        {
            bool wasDue;
            lock (_lock)
            {
                wasDue = _eyeAlertActive || _continuousScreenSec >= 600;
                _continuousScreenSec = 0;
                _eyeAlertActive = false;
            }
            if (wasDue && tasksHabits != null)
                tasksHabits.SetHabitCount("hab-eyes", DateTime.Now.ToString("yyyy-MM-dd"), 1, true);
        }

        public WellnessRuntimeSnapshot BuildSnapshot(
            DailySummary today,
            List<DailySummary> allDays,
            AppConfig cfg,
            TaskHabitEngine tasksHabits,
            int distractionStreakSec)
        {
            int waterToday = tasksHabits != null ? tasksHabits.GetHabitCountToday("hab-water") : 0;
            int eyeToday = tasksHabits != null ? tasksHabits.GetHabitCountToday("hab-eyes") : 0;
            int distractionUsedSec = 0;
            if (today != null && today.apps != null)
            {
                foreach (AppStats a in today.apps.Values)
                {
                    string cat = DailyReportAnalyzer.ResolveEffectiveCategory(cfg, a.appName, "");
                    if (string.Equals(cat, "Entertainment", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(cat, "Distraction", StringComparison.OrdinalIgnoreCase))
                        distractionUsedSec += a.activeSeconds;
                }
            }

            int budgetSec = Math.Max(5, cfg != null && cfg.dailyDistractionLimitMinutes > 0 ? cfg.dailyDistractionLimitMinutes : 35) * 60;
            int recoveryScore;
            string recoveryStatus, recoveryReason;
            ComputeRecoveryScore(allDays, out recoveryScore, out recoveryStatus, out recoveryReason);

            lock (_lock)
            {
                int hydrationThreshMin = Math.Max(15, cfg != null && cfg.hydrationMinutes > 0 ? cfg.hydrationMinutes : 45);
                return new WellnessRuntimeSnapshot
                {
                    continuousScreenSeconds = _continuousScreenSec,
                    eyeBreakRecommended = _eyeAlertActive,
                    eyeBreakThresholdMinutes = cfg != null && cfg.eyeBreakMinutes > 0 ? cfg.eyeBreakMinutes : 20,
                    eyeBreaksCompletedToday = eyeToday,
                    waterGlassesToday = waterToday,
                    waterTargetGlasses = cfg != null && cfg.dailyWaterTarget > 0 ? cfg.dailyWaterTarget : 8,
                    minutesSinceLastWater = _secondsSinceLastWater / 60,
                    hydrationDue = (_secondsSinceLastWater / 60) >= hydrationThreshMin,
                    distractionUsedSecondsToday = distractionUsedSec,
                    distractionBudgetSeconds = budgetSec,
                    continuousDistractionSeconds = distractionStreakSec,
                    distractionWarning80 = distractionUsedSec >= (int)(budgetSec * 0.8),
                    distractionOverBudget = distractionUsedSec >= budgetSec,
                    focusShieldActive = cfg != null && cfg.enableFocusShield,
                    recoveryScore = recoveryScore,
                    recoveryStatus = recoveryStatus,
                    recoveryReason = recoveryReason
                };
            }
        }

        private static void ComputeRecoveryScore(List<DailySummary> days, out int score, out string status, out string reason)
        {
            score = 100;
            var notes = new List<string>();
            if (days == null || days.Count == 0)
            {
                status = "Balanced";
                reason = "Healthy baseline pacing";
                return;
            }

            int lateNights = 0;
            int weekendHeavy = 0;
            int daysChecked = 0;
            int missingLunchBreaks = 0;
            DateTime minDate = DateTime.Today.AddDays(-6);

            foreach (DailySummary d in days)
            {
                DateTime dt;
                if (!DateTime.TryParseExact(d.date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out dt)) continue;
                if (dt.Date < minDate) continue;
                daysChecked++;

                // 1. Late-night work load (hours 22-23 > 30m)
                int lateSec = 0;
                if (d.hourly != null)
                {
                    foreach (HourBucket hb in d.hourly)
                        if (hb.hour >= 22) lateSec += hb.activeSeconds;
                }
                if (lateSec >= 1800) lateNights++;

                // 2. Weekend heavy coding (> 4h)
                if ((dt.DayOfWeek == DayOfWeek.Saturday || dt.DayOfWeek == DayOfWeek.Sunday) && d.activeSeconds > 4 * 3600)
                    weekendHeavy++;

                // 3. Midday lunch rest missing on heavy workdays (>6h active and <15m idle between 12-15)
                if (d.activeSeconds > 6 * 3600 && d.hourly != null)
                {
                    int midIdle = 0;
                    foreach (HourBucket hb in d.hourly)
                        if (hb.hour >= 12 && hb.hour <= 14) midIdle += hb.idleSeconds;
                    if (midIdle < 900) missingLunchBreaks++;
                }
            }

            if (lateNights >= 2) { score -= lateNights * 10; notes.Add(lateNights + " late nights (>22:00)"); }
            if (weekendHeavy > 0) { score -= weekendHeavy * 12; notes.Add(weekendHeavy + " heavy weekend day(s)"); }
            if (missingLunchBreaks >= 2) { score -= missingLunchBreaks * 6; notes.Add(missingLunchBreaks + " days without midday break"); }

            score = Math.Max(15, Math.Min(100, score));
            if (score >= 80) { status = "Balanced"; reason = notes.Count == 0 ? "Sustainable work & rest cadence across last 7 days" : string.Join(" · ", notes); }
            else if (score >= 55) { status = "Watch Strain"; reason = string.Join(" · ", notes); }
            else { status = "Overworked"; reason = string.Join(" · ", notes); }
        }
    }
}
