using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace WorklogDesktop
{
    /// <summary>
    /// Zero-auth RFC-5545 .ics parser + local recurring routine scheduler.
    /// Runs strictly read-only on local files, user-published ICS URLs, or manual routines.
    /// </summary>
    public sealed class CalendarEngine
    {
        private readonly StorageService _storage;
        private readonly object _calLock = new object();
        private List<CalendarSourceConfig> _sources;
        private List<CalendarEventItem> _events;
        private DateTime _lastUrlSyncUtc = DateTime.MinValue;

        private static readonly Regex MeetUrlRx = new Regex(
            @"https://(?:teams\.microsoft\.com/l/meetup-join/[^\s<>""]+|meet\.google\.com/[a-z]{3}-[a-z]{4}-[a-z]{3}|[a-z0-9.-]*zoom\.us/j/[^\s<>""]+)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Dictionary<string, string> TzAlias = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "Asia/Kolkata", "India Standard Time" },
            { "Asia/Calcutta", "India Standard Time" },
            { "IST", "India Standard Time" },
            { "UTC", "UTC" },
            { "Etc/UTC", "UTC" },
            { "GMT", "GMT Standard Time" },
            { "America/New_York", "Eastern Standard Time" },
            { "America/Chicago", "Central Standard Time" },
            { "America/Los_Angeles", "Pacific Standard Time" },
            { "Europe/London", "GMT Standard Time" },
            { "Europe/Berlin", "W. Europe Standard Time" },
            { "Asia/Singapore", "Singapore Standard Time" },
            { "Asia/Tokyo", "Tokyo Standard Time" }
        };

        public CalendarEngine(StorageService storage)
        {
            _storage = storage;
            _sources = _storage.LoadCalendarSources();
            _events = _storage.LoadCalendarEvents();
            EnsureDefaultManualSource();
            RebuildExpandedEvents(false);
        }

        private void EnsureDefaultManualSource()
        {
            if (_sources.Count > 0) return;
            _sources.Add(new CalendarSourceConfig
            {
                id = "manual-routines",
                name = "My Daily Routines",
                type = "manual",
                location = "local",
                color = "#fbbf24",
                enabled = true,
                refreshMinutes = 0,
                lastSyncedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm"),
                lastError = ""
            });
            _storage.SaveCalendarSources(_sources);
        }

        public Dictionary<string, object> GetSnapshot()
        {
            lock (_calLock)
            {
                DateTime now = DateTime.Now;
                string todayStr = now.ToString("yyyy-MM-dd");
                var todayEvents = new List<Dictionary<string, object>>();
                var upcomingEvents = new List<Dictionary<string, object>>();
                Dictionary<string, object> nextMeeting = null;
                int nextMinutes = int.MaxValue;

                foreach (CalendarEventItem ev in _events)
                {
                    DateTime st, en;
                    if (!DateTime.TryParse(ev.startIso, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out st)) continue;
                    st = st.ToLocalTime();
                    if (!DateTime.TryParse(ev.endIso, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out en)) en = st.AddMinutes(30);
                    en = en.ToLocalTime();

                    int minsUntil = (int)Math.Ceiling((st - now).TotalMinutes);
                    int minsLeft = (int)Math.Ceiling((en - now).TotalMinutes);
                    bool ongoing = now >= st && now <= en;
                    string srcColor = GetSourceColor(ev.sourceId);

                    var row = new Dictionary<string, object>
                    {
                        { "uid", ev.uid },
                        { "sourceId", ev.sourceId ?? "" },
                        { "title", ev.title ?? "Meeting" },
                        { "startIso", st.ToString("yyyy-MM-ddTHH:mm:ss") },
                        { "endIso", en.ToString("yyyy-MM-ddTHH:mm:ss") },
                        { "date", st.ToString("yyyy-MM-dd") },
                        { "startHHMM", st.ToString("HH:mm") },
                        { "endHHMM", en.ToString("HH:mm") },
                        { "isAllDay", ev.isAllDay },
                        { "joinUrl", ev.joinUrl ?? "" },
                        { "rrule", ev.rrule ?? "" },
                        { "muted", ev.muted },
                        { "ongoing", ongoing },
                        { "minsUntil", minsUntil },
                        { "minsLeft", minsLeft },
                        { "color", srcColor }
                    };

                    if (string.Equals(st.ToString("yyyy-MM-dd"), todayStr, StringComparison.Ordinal))
                        todayEvents.Add(row);

                    if (en >= now.AddMinutes(-5) && st <= now.AddDays(7))
                        upcomingEvents.Add(row);

                    if (!ev.isAllDay && !ev.muted && (ongoing || (minsUntil >= 0 && minsUntil <= 180)))
                    {
                        int score = ongoing ? -10 : minsUntil;
                        if (score < nextMinutes)
                        {
                            nextMinutes = score;
                            nextMeeting = row;
                        }
                    }
                }

                todayEvents.Sort(delegate(Dictionary<string, object> a, Dictionary<string, object> b)
                {
                    return string.Compare((string)a["startIso"], (string)b["startIso"], StringComparison.Ordinal);
                });
                upcomingEvents.Sort(delegate(Dictionary<string, object> a, Dictionary<string, object> b)
                {
                    return string.Compare((string)a["startIso"], (string)b["startIso"], StringComparison.Ordinal);
                });
                if (upcomingEvents.Count > 25) upcomingEvents = upcomingEvents.GetRange(0, 25);

                return new Dictionary<string, object>
                {
                    { "sources", new List<CalendarSourceConfig>(_sources) },
                    { "today", todayEvents },
                    { "upcoming", upcomingEvents },
                    { "nextMeeting", nextMeeting }
                };
            }
        }

        private string GetSourceColor(string sourceId)
        {
            foreach (CalendarSourceConfig s in _sources)
            {
                if (string.Equals(s.id, sourceId, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(s.color))
                    return s.color;
            }
            return "#fbbf24";
        }

        public void SyncDueSourcesAsyncIfNeeded()
        {
            if ((DateTime.UtcNow - _lastUrlSyncUtc).TotalMinutes < 29) return;
            _lastUrlSyncUtc = DateTime.UtcNow;
            RebuildExpandedEvents(true);
        }

        public Dictionary<string, object> SyncAllNow()
        {
            RebuildExpandedEvents(true);
            return GetSnapshot();
        }

        public Dictionary<string, object> AddOrUpdateSource(string id, string name, string type, string location, string color, bool enabled)
        {
            lock (_calLock)
            {
                CalendarSourceConfig src = null;
                if (!string.IsNullOrEmpty(id))
                {
                    foreach (CalendarSourceConfig s in _sources)
                        if (string.Equals(s.id, id, StringComparison.OrdinalIgnoreCase)) { src = s; break; }
                }
                if (src == null)
                {
                    src = new CalendarSourceConfig { id = "cal-" + Guid.NewGuid().ToString("N").Substring(0, 8) };
                    _sources.Add(src);
                }
                src.name = string.IsNullOrWhiteSpace(name) ? "My Calendar" : name.Trim();
                src.type = string.IsNullOrWhiteSpace(type) ? "ics-url" : type.Trim().ToLowerInvariant();
                src.location = (location ?? "").Trim();
                if (src.location.StartsWith("webcal://", StringComparison.OrdinalIgnoreCase))
                    src.location = "https://" + src.location.Substring(9);
                src.color = string.IsNullOrWhiteSpace(color) ? "#38bdf8" : color.Trim();
                src.enabled = enabled;
                src.refreshMinutes = 30;
                _storage.SaveCalendarSources(_sources);
            }
            RebuildExpandedEvents(true);
            return GetSnapshot();
        }

        public Dictionary<string, object> DeleteSource(string id)
        {
            if (string.IsNullOrEmpty(id) || string.Equals(id, "manual-routines", StringComparison.OrdinalIgnoreCase))
                return GetSnapshot();
            lock (_calLock)
            {
                _sources.RemoveAll(delegate(CalendarSourceConfig s) { return string.Equals(s.id, id, StringComparison.OrdinalIgnoreCase); });
                _events.RemoveAll(delegate(CalendarEventItem e) { return string.Equals(e.sourceId, id, StringComparison.OrdinalIgnoreCase); });
                _storage.SaveCalendarSources(_sources);
                _storage.SaveCalendarEvents(_events);
            }
            return GetSnapshot();
        }

        public Dictionary<string, object> AddManualEvent(string title, string dateStr, string startHHMM, int durationMinutes, string rrule, string joinUrl)
        {
            lock (_calLock)
            {
                EnsureDefaultManualSource();
                DateTime baseDate;
                if (!DateTime.TryParseExact(dateStr ?? "", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out baseDate))
                    baseDate = DateTime.Today;
                int dur = Math.Max(5, Math.Min(720, durationMinutes <= 0 ? 30 : durationMinutes));
                string hhmm = string.IsNullOrWhiteSpace(startHHMM) ? "10:15" : startHHMM.Trim();
                DateTime startDt;
                if (!DateTime.TryParseExact(baseDate.ToString("yyyy-MM-dd") + " " + hhmm, "yyyy-MM-dd HH:mm",
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out startDt))
                    startDt = baseDate.AddHours(10).AddMinutes(15);

                string groupUid = "man-" + Guid.NewGuid().ToString("N").Substring(0, 8);
                if (string.IsNullOrWhiteSpace(rrule))
                {
                    _events.Add(new CalendarEventItem
                    {
                        uid = groupUid,
                        sourceId = "manual-routines",
                        title = string.IsNullOrWhiteSpace(title) ? "Team Sync" : title.Trim(),
                        startIso = startDt.ToString("yyyy-MM-ddTHH:mm:ss"),
                        endIso = startDt.AddMinutes(dur).ToString("yyyy-MM-ddTHH:mm:ss"),
                        joinUrl = (joinUrl ?? "").Trim(),
                        rrule = "",
                        startHHMM = hhmm,
                        durationMinutes = dur
                    });
                }
                else
                {
                    List<DateTime> occs = ExpandRRule(startDt, rrule.Trim(), DateTime.Today.AddDays(-1), DateTime.Today.AddDays(14));
                    int idx = 0;
                    foreach (DateTime occ in occs)
                    {
                        _events.Add(new CalendarEventItem
                        {
                            uid = groupUid + "#" + (idx++),
                            sourceId = "manual-routines",
                            title = string.IsNullOrWhiteSpace(title) ? "Team Sync" : title.Trim(),
                            startIso = occ.ToString("yyyy-MM-ddTHH:mm:ss"),
                            endIso = occ.AddMinutes(dur).ToString("yyyy-MM-ddTHH:mm:ss"),
                            joinUrl = (joinUrl ?? "").Trim(),
                            rrule = rrule.Trim(),
                            startHHMM = hhmm,
                            durationMinutes = dur
                        });
                    }
                }
                _storage.SaveCalendarEvents(_events);
            }
            return GetSnapshot();
        }

        public Dictionary<string, object> ToggleMuteEvent(string uid, bool muted)
        {
            lock (_calLock)
            {
                foreach (CalendarEventItem ev in _events)
                    if (string.Equals(ev.uid, uid, StringComparison.OrdinalIgnoreCase)) ev.muted = muted;
                _storage.SaveCalendarEvents(_events);
            }
            return GetSnapshot();
        }

        public Dictionary<string, object> DeleteEvent(string uid)
        {
            if (string.IsNullOrEmpty(uid)) return GetSnapshot();
            string prefix = uid.Contains("#") ? uid.Split('#')[0] : uid;
            lock (_calLock)
            {
                _events.RemoveAll(delegate(CalendarEventItem e)
                {
                    return string.Equals(e.uid, uid, StringComparison.OrdinalIgnoreCase)
                        || e.uid.StartsWith(prefix + "#", StringComparison.OrdinalIgnoreCase);
                });
                _storage.SaveCalendarEvents(_events);
            }
            return GetSnapshot();
        }

        private void RebuildExpandedEvents(bool fetchExternal)
        {
            List<CalendarSourceConfig> snapshotSources;
            lock (_calLock) { snapshotSources = new List<CalendarSourceConfig>(_sources); }

            var freshExternal = new List<CalendarEventItem>();
            var touchedExternalSources = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (CalendarSourceConfig src in snapshotSources)
            {
                if (!src.enabled || string.Equals(src.type, "manual", StringComparison.OrdinalIgnoreCase)) continue;
                if (!fetchExternal) continue;
                try
                {
                    string rawIcs = "";
                    if (string.Equals(src.type, "ics-file", StringComparison.OrdinalIgnoreCase))
                    {
                        if (File.Exists(src.location)) rawIcs = File.ReadAllText(src.location, Encoding.UTF8);
                        else throw new FileNotFoundException("ICS file not found", src.location);
                    }
                    else if (string.Equals(src.type, "ics-url", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(src.location))
                    {
                        ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072 | SecurityProtocolType.Tls;
                        HttpWebRequest req = (HttpWebRequest)WebRequest.Create(src.location);
                        req.Method = "GET";
                        req.Timeout = 8000;
                        req.ReadWriteTimeout = 8000;
                        req.UserAgent = "UpskillDesktop/4.0";
                        using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                        using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                            rawIcs = sr.ReadToEnd();
                    }

                    if (!string.IsNullOrEmpty(rawIcs))
                    {
                        List<CalendarEventItem> parsed = ParseIcsContent(rawIcs, src.id, DateTime.Today.AddDays(-1), DateTime.Today.AddDays(14));
                        freshExternal.AddRange(parsed);
                        touchedExternalSources.Add(src.id);
                        src.lastSyncedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm");
                        src.lastError = "";
                    }
                }
                catch (Exception ex)
                {
                    src.lastError = ex.Message;
                }
            }

            lock (_calLock)
            {
                if (fetchExternal)
                {
                    _events.RemoveAll(delegate(CalendarEventItem ev) { return touchedExternalSources.Contains(ev.sourceId ?? ""); });
                    _events.AddRange(freshExternal);
                    _storage.SaveCalendarSources(_sources);
                }
                // Clean events older than 2 days (unless recurring manual)
                DateTime cutoff = DateTime.Today.AddDays(-2);
                _events.RemoveAll(delegate(CalendarEventItem ev)
                {
                    DateTime dt;
                    if (DateTime.TryParse(ev.startIso, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out dt))
                        return dt.ToLocalTime() < cutoff;
                    return false;
                });
                _storage.SaveCalendarEvents(_events);
            }
        }

        public static List<CalendarEventItem> ParseIcsContent(string rawIcs, string sourceId, DateTime windowStart, DateTime windowEnd)
        {
            var results = new List<CalendarEventItem>();
            if (string.IsNullOrEmpty(rawIcs)) return results;

            // Unfold RFC-5545 folded lines (CRLF + space or tab)
            string unfolded = Regex.Replace(rawIcs.Replace("\r\n", "\n"), @"\n[ \t]", "");
            string[] lines = unfolded.Split('\n');

            bool inEvent = false;
            string uid = "", summary = "", dtStartRaw = "", dtStartTz = "", dtEndRaw = "", dtEndTz = "", rrule = "", location = "", desc = "", status = "";
            var exdates = new HashSet<string>(StringComparer.Ordinal);

            foreach (string rawLine in lines)
            {
                string line = rawLine.TrimEnd('\r');
                if (line.Equals("BEGIN:VEVENT", StringComparison.OrdinalIgnoreCase))
                {
                    inEvent = true;
                    uid = ""; summary = ""; dtStartRaw = ""; dtStartTz = ""; dtEndRaw = ""; dtEndTz = "";
                    rrule = ""; location = ""; desc = ""; status = ""; exdates.Clear();
                    continue;
                }
                if (line.Equals("END:VEVENT", StringComparison.OrdinalIgnoreCase))
                {
                    inEvent = false;
                    if (string.Equals(status, "CANCELLED", StringComparison.OrdinalIgnoreCase)) continue;
                    bool isAllDay;
                    DateTime stLocal;
                    if (!TryParseIcsDateTime(dtStartRaw, dtStartTz, out stLocal, out isAllDay)) continue;
                    DateTime enLocal;
                    bool dummyAllDay;
                    if (!TryParseIcsDateTime(dtEndRaw, dtEndTz, out enLocal, out dummyAllDay) || enLocal <= stLocal)
                        enLocal = isAllDay ? stLocal.AddDays(1) : stLocal.AddMinutes(30);
                    TimeSpan dur = enLocal - stLocal;

                    string joinUrl = ExtractMeetUrl(location) ?? ExtractMeetUrl(desc) ?? "";
                    string cleanSummary = UnescapeIcsText(string.IsNullOrEmpty(summary) ? "Calendar Event" : summary);
                    string baseUid = string.IsNullOrEmpty(uid) ? Guid.NewGuid().ToString("N") : uid;

                    if (string.IsNullOrEmpty(rrule))
                    {
                        if (enLocal >= windowStart && stLocal <= windowEnd && !exdates.Contains(stLocal.ToString("yyyy-MM-dd")))
                        {
                            results.Add(new CalendarEventItem
                            {
                                uid = baseUid,
                                sourceId = sourceId,
                                title = cleanSummary,
                                startIso = stLocal.ToString("yyyy-MM-ddTHH:mm:ss"),
                                endIso = enLocal.ToString("yyyy-MM-ddTHH:mm:ss"),
                                isAllDay = isAllDay,
                                joinUrl = joinUrl
                            });
                        }
                    }
                    else
                    {
                        List<DateTime> occs = ExpandRRule(stLocal, rrule, windowStart, windowEnd);
                        int idx = 0;
                        foreach (DateTime occ in occs)
                        {
                            if (exdates.Contains(occ.ToString("yyyy-MM-dd"))) continue;
                            results.Add(new CalendarEventItem
                            {
                                uid = baseUid + "#" + (idx++),
                                sourceId = sourceId,
                                title = cleanSummary,
                                startIso = occ.ToString("yyyy-MM-ddTHH:mm:ss"),
                                endIso = occ.Add(dur).ToString("yyyy-MM-ddTHH:mm:ss"),
                                isAllDay = isAllDay,
                                joinUrl = joinUrl,
                                rrule = rrule
                            });
                        }
                    }
                    continue;
                }

                if (!inEvent) continue;
                int colonIdx = line.IndexOf(':');
                if (colonIdx <= 0) continue;
                string propPart = line.Substring(0, colonIdx);
                string valPart = line.Substring(colonIdx + 1);
                string[] propSegs = propPart.Split(';');
                string propName = propSegs[0].ToUpperInvariant();
                string tzid = "";
                for (int i = 1; i < propSegs.Length; i++)
                {
                    if (propSegs[i].StartsWith("TZID=", StringComparison.OrdinalIgnoreCase))
                        tzid = propSegs[i].Substring(5).Trim('"');
                }

                if (propName == "UID") uid = valPart.Trim();
                else if (propName == "SUMMARY") summary = valPart.Trim();
                else if (propName == "STATUS") status = valPart.Trim();
                else if (propName == "DTSTART") { dtStartRaw = valPart.Trim(); dtStartTz = tzid; }
                else if (propName == "DTEND") { dtEndRaw = valPart.Trim(); dtEndTz = tzid; }
                else if (propName == "RRULE") rrule = valPart.Trim();
                else if (propName == "LOCATION") location = valPart.Trim();
                else if (propName == "DESCRIPTION") desc = valPart.Trim();
                else if (propName == "EXDATE")
                {
                    foreach (string exVal in valPart.Split(','))
                    {
                        DateTime exDt;
                        bool exAll;
                        if (TryParseIcsDateTime(exVal.Trim(), tzid, out exDt, out exAll))
                            exdates.Add(exDt.ToString("yyyy-MM-dd"));
                    }
                }
            }
            return results;
        }

        private static bool TryParseIcsDateTime(string raw, string tzid, out DateTime localDt, out bool isAllDay)
        {
            localDt = DateTime.MinValue;
            isAllDay = false;
            if (string.IsNullOrWhiteSpace(raw)) return false;
            string s = raw.Trim();

            if (s.Length == 8)
            {
                if (DateTime.TryParseExact(s, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out localDt))
                {
                    isAllDay = true;
                    return true;
                }
                return false;
            }

            bool isUtc = s.EndsWith("Z", StringComparison.OrdinalIgnoreCase);
            string core = isUtc ? s.Substring(0, s.Length - 1) : s;
            DateTime parsed;
            if (!DateTime.TryParseExact(core, "yyyyMMdd'T'HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out parsed))
                return false;

            if (isUtc)
            {
                localDt = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(parsed, DateTimeKind.Utc), TimeZoneInfo.Local);
                return true;
            }
            if (!string.IsNullOrEmpty(tzid))
            {
                try
                {
                    string winTz = TzAlias.ContainsKey(tzid) ? TzAlias[tzid] : tzid;
                    TimeZoneInfo tzi = TimeZoneInfo.FindSystemTimeZoneById(winTz);
                    localDt = TimeZoneInfo.ConvertTime(DateTime.SpecifyKind(parsed, DateTimeKind.Unspecified), tzi, TimeZoneInfo.Local);
                    return true;
                }
                catch { }
            }
            localDt = DateTime.SpecifyKind(parsed, DateTimeKind.Local);
            return true;
        }

        public static List<DateTime> ExpandRRule(DateTime seedStart, string rrule, DateTime winStart, DateTime winEnd)
        {
            var list = new List<DateTime>();
            var kv = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string part in rrule.Split(';'))
            {
                int eq = part.IndexOf('=');
                if (eq > 0) kv[part.Substring(0, eq).Trim()] = part.Substring(eq + 1).Trim();
            }

            string freq = kv.ContainsKey("FREQ") ? kv["FREQ"].ToUpperInvariant() : "WEEKLY";
            int interval = 1;
            if (kv.ContainsKey("INTERVAL")) int.TryParse(kv["INTERVAL"], out interval);
            if (interval < 1) interval = 1;

            int countLimit = 500;
            if (kv.ContainsKey("COUNT"))
            {
                int c;
                if (int.TryParse(kv["COUNT"], out c) && c > 0) countLimit = Math.Min(c, 500);
            }

            DateTime untilDt = winEnd;
            if (kv.ContainsKey("UNTIL"))
            {
                DateTime u;
                bool ad;
                if (TryParseIcsDateTime(kv["UNTIL"], "", out u, out ad) && u < untilDt) untilDt = u;
            }

            var byDays = new HashSet<DayOfWeek>();
            if (kv.ContainsKey("BYDAY"))
            {
                foreach (string d in kv["BYDAY"].Split(','))
                {
                    string code = d.Trim().ToUpperInvariant();
                    if (code.EndsWith("MO")) byDays.Add(DayOfWeek.Monday);
                    else if (code.EndsWith("TU")) byDays.Add(DayOfWeek.Tuesday);
                    else if (code.EndsWith("WE")) byDays.Add(DayOfWeek.Wednesday);
                    else if (code.EndsWith("TH")) byDays.Add(DayOfWeek.Thursday);
                    else if (code.EndsWith("FR")) byDays.Add(DayOfWeek.Friday);
                    else if (code.EndsWith("SA")) byDays.Add(DayOfWeek.Saturday);
                    else if (code.EndsWith("SU")) byDays.Add(DayOfWeek.Sunday);
                }
            }

            TimeSpan tod = seedStart.TimeOfDay;
            DateTime cursorDate = seedStart.Date;
            int emitted = 0;
            int safetySteps = 0;

            while (cursorDate <= untilDt.Date && emitted < countLimit && safetySteps++ < 2500)
            {
                bool match = false;
                if (freq == "DAILY")
                {
                    int diffDays = (int)(cursorDate - seedStart.Date).TotalDays;
                    match = diffDays >= 0 && (diffDays % interval == 0);
                    cursorDate = cursorDate.AddDays(1);
                }
                else if (freq == "WEEKLY")
                {
                    int diffWeeks = (int)((cursorDate - seedStart.Date).TotalDays / 7);
                    bool rightWeek = diffWeeks >= 0 && (diffWeeks % interval == 0);
                    bool rightDay = byDays.Count > 0 ? byDays.Contains(cursorDate.DayOfWeek) : (cursorDate.DayOfWeek == seedStart.DayOfWeek);
                    match = rightWeek && rightDay;
                    cursorDate = cursorDate.AddDays(1);
                }
                else if (freq == "MONTHLY")
                {
                    DateTime candidate = new DateTime(cursorDate.Year, cursorDate.Month, Math.Min(seedStart.Day, DateTime.DaysInMonth(cursorDate.Year, cursorDate.Month)));
                    match = candidate >= seedStart.Date && candidate <= untilDt.Date;
                    cursorDate = cursorDate.AddMonths(interval);
                    if (match)
                    {
                        DateTime occM = candidate.Add(tod);
                        emitted++;
                        if (occM >= winStart && occM <= winEnd) list.Add(occM);
                    }
                    continue;
                }
                else break;

                if (match)
                {
                    DateTime occDate = cursorDate.AddDays(-1).Add(tod);
                    if (occDate >= seedStart && occDate <= untilDt)
                    {
                        emitted++;
                        if (occDate >= winStart && occDate <= winEnd) list.Add(occDate);
                    }
                }
            }
            return list;
        }

        private static string ExtractMeetUrl(string text)
        {
            if (string.IsNullOrEmpty(text)) return null;
            Match m = MeetUrlRx.Match(UnescapeIcsText(text));
            return m.Success ? m.Value.TrimEnd(')', ']', '.', ',') : null;
        }

        private static string UnescapeIcsText(string s)
        {
            return (s ?? "").Replace("\\n", "\n").Replace("\\,", ",").Replace("\\;", ";").Replace("\\\\", "\\");
        }
    }
}
