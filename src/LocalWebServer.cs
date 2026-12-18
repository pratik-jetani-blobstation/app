using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace WorklogDesktop
{
    public sealed class LocalWebServer : IDisposable
    {
        private readonly TrackerEngine _engine;
        private readonly JavaScriptSerializer _json;
        private TcpListener _listener;
        private Thread _thread;
        private volatile bool _running;
        private int _port;

        public int Port { get { return _port; } }
        public string BaseUrl { get { return string.Format("http://127.0.0.1:{0}/", _port); } }

        public LocalWebServer(TrackerEngine engine, int preferredPort)
        {
            _engine = engine;
            _port = preferredPort;
            _json = new JavaScriptSerializer { MaxJsonLength = 64 * 1024 * 1024 };
        }

        public void Start()
        {
            try
            {
                _listener = new TcpListener(IPAddress.Loopback, _port);
                _listener.Start();
            }
            catch
            {
                _listener = new TcpListener(IPAddress.Loopback, 0);
                _listener.Start();
            }
            _port = ((IPEndPoint)_listener.LocalEndpoint).Port;
            _running = true;
            _thread = new Thread(AcceptLoop);
            _thread.IsBackground = true;
            _thread.Start();
        }

        private void AcceptLoop()
        {
            while (_running)
            {
                try
                {
                    TcpClient client = _listener.AcceptTcpClient();
                    ThreadPool.QueueUserWorkItem(delegate(object state) { HandleClient((TcpClient)state); }, client);
                }
                catch { if (!_running) break; }
            }
        }

        private void HandleClient(TcpClient client)
        {
            using (client)
            {
                try
                {
                    client.ReceiveTimeout = 4000;
                    client.SendTimeout = 8000;
                    NetworkStream stream = client.GetStream();
                    byte[] buf = new byte[16384];
                    int read = stream.Read(buf, 0, buf.Length);
                    if (read <= 0) return;

                    string raw = Encoding.UTF8.GetString(buf, 0, read);
                    int headerEnd = raw.IndexOf("\r\n\r\n", StringComparison.Ordinal);
                    string headerBlock = headerEnd >= 0 ? raw.Substring(0, headerEnd) : raw;
                    string body = headerEnd >= 0 ? raw.Substring(headerEnd + 4) : "";

                    string[] lines = headerBlock.Split(new[] { "\r\n" }, StringSplitOptions.None);
                    if (lines.Length == 0) return;
                    string[] reqParts = lines[0].Split(' ');
                    if (reqParts.Length < 2) return;

                    string method = reqParts[0].ToUpperInvariant();
                    string rawUrl = reqParts[1];
                    int qIdx = rawUrl.IndexOf('?');
                    string path = qIdx >= 0 ? rawUrl.Substring(0, qIdx) : rawUrl;
                    string query = qIdx >= 0 ? rawUrl.Substring(qIdx + 1) : "";

                    int contentLength = 0;
                    foreach (string line in lines)
                    {
                        if (line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
                            int.TryParse(line.Substring(15).Trim(), out contentLength);
                    }
                    if (contentLength > 0 && Encoding.UTF8.GetByteCount(body) < contentLength)
                    {
                        MemoryStream ms = new MemoryStream();
                        byte[] initialBody = Encoding.UTF8.GetBytes(body);
                        ms.Write(initialBody, 0, initialBody.Length);
                        while (ms.Length < contentLength)
                        {
                            int more = stream.Read(buf, 0, buf.Length);
                            if (more <= 0) break;
                            ms.Write(buf, 0, more);
                        }
                        body = Encoding.UTF8.GetString(ms.ToArray());
                    }

                    RouteRequest(stream, method, path, query, body);
                }
                catch { }
            }
        }

        private Dictionary<string, object> ParseBody(string body)
        {
            if (string.IsNullOrWhiteSpace(body)) return new Dictionary<string, object>();
            return _json.Deserialize<Dictionary<string, object>>(body) ?? new Dictionary<string, object>();
        }

        private static string GetStr(Dictionary<string, object> d, string key, string def)
        {
            object v;
            return d.TryGetValue(key, out v) && v != null ? Convert.ToString(v) : def;
        }

        private static int GetInt(Dictionary<string, object> d, string key, int def)
        {
            object v;
            if (d.TryGetValue(key, out v) && v != null) { try { return Convert.ToInt32(v); } catch { } }
            return def;
        }

        private static bool GetBool(Dictionary<string, object> d, string key, bool def)
        {
            object v;
            if (d.TryGetValue(key, out v) && v != null) { try { return Convert.ToBoolean(v); } catch { } }
            return def;
        }

        private void RouteRequest(NetworkStream stream, string method, string path, string query, string body)
        {
            if (method == "GET" && (path == "/" || path == "/index.html"))
            {
                SendResponse(stream, "200 OK", "text/html; charset=utf-8", DashboardAsset.GetHtml());
                return;
            }
            if (method == "GET" && path == "/assets/char-luffy.jpg")
            {
                SendBytesResponse(stream, "200 OK", "image/jpeg", DashboardAsset.GetBinaryResource("WorklogDesktop.char-luffy.jpg"));
                return;
            }
            if (method == "GET" && path == "/assets/char-hinata.jpg")
            {
                SendBytesResponse(stream, "200 OK", "image/jpeg", DashboardAsset.GetBinaryResource("WorklogDesktop.char-hinata.jpg"));
                return;
            }
            if (method == "GET" && path == "/assets/char-gojo.jpg")
            {
                SendBytesResponse(stream, "200 OK", "image/jpeg", DashboardAsset.GetBinaryResource("WorklogDesktop.char-gojo.jpg"));
                return;
            }
            if (method == "GET" && path == "/assets/char-naruto.jpg")
            {
                SendBytesResponse(stream, "200 OK", "image/jpeg", DashboardAsset.GetBinaryResource("WorklogDesktop.char-naruto.jpg"));
                return;
            }
            if (method == "GET" && path == "/api/data")
            {
                SendResponse(stream, "200 OK", "application/json; charset=utf-8", _engine.GetDashboardPayloadJson());
                return;
            }
            if (method == "GET" && path == "/api/config")
            {
                SendResponse(stream, "200 OK", "application/json; charset=utf-8", _engine.GetConfigJson());
                return;
            }
            if (method == "POST" && path == "/api/config")
            {
                _engine.UpdateConfigFromJson(body);
                SendResponse(stream, "200 OK", "application/json; charset=utf-8", "{\"ok\":true}");
                return;
            }
            if (method == "POST" && path == "/api/pause")
            {
                bool paused = _engine.TogglePause();
                SendResponse(stream, "200 OK", "application/json; charset=utf-8", string.Format("{{\"paused\":{0}}}", paused ? "true" : "false"));
                return;
            }
            if (method == "POST" && path == "/api/notes/save")
            {
                var d = ParseBody(body);
                bool? arch = d.ContainsKey("archived") ? (bool?)GetBool(d, "archived", false) : null;
                bool? pin = d.ContainsKey("pinned") ? (bool?)GetBool(d, "pinned", false) : null;
                string content = d.ContainsKey("content") ? GetStr(d, "content", "") : null;
                string tag = d.ContainsKey("tag") ? GetStr(d, "tag", "") : null;
                NoteItem item = _engine.SaveNoteItem(GetStr(d, "id", ""), content, GetStr(d, "color", ""), arch, tag, pin);
                SendResponse(stream, "200 OK", "application/json; charset=utf-8", _json.Serialize(item));
                return;
            }
            if (method == "POST" && path == "/api/notes/archive")
            {
                var d = ParseBody(body);
                _engine.ToggleNoteArchive(GetStr(d, "id", ""), GetBool(d, "archived", true));
                SendResponse(stream, "200 OK", "application/json; charset=utf-8", "{\"ok\":true}");
                return;
            }
            if (method == "POST" && path == "/api/notes/delete")
            {
                var d = ParseBody(body);
                _engine.DeleteNoteItem(GetStr(d, "id", ""));
                SendResponse(stream, "200 OK", "application/json; charset=utf-8", "{\"ok\":true}");
                return;
            }
            if (method == "POST" && path == "/api/sprint/start")
            {
                var d = ParseBody(body);
                _engine.StartSprint(GetInt(d, "minutes", 50), GetStr(d, "label", ""));
                SendResponse(stream, "200 OK", "application/json; charset=utf-8", "{\"ok\":true}");
                return;
            }
            if (method == "POST" && path == "/api/sprint/stop")
            {
                _engine.StopSprint();
                SendResponse(stream, "200 OK", "application/json; charset=utf-8", "{\"ok\":true}");
                return;
            }
            if (method == "POST" && path == "/api/git/refresh")
            {
                SendResponse(stream, "200 OK", "application/json; charset=utf-8", _json.Serialize(_engine.RefreshGitSnapshot()));
                return;
            }
            if (method == "POST" && path == "/api/github/sync")
            {
                SendResponse(stream, "200 OK", "application/json; charset=utf-8", _json.Serialize(_engine.RefreshGitHubSnapshot()));
                return;
            }
            if (method == "POST" && path == "/api/github/token")
            {
                var d = ParseBody(body);
                string tok = d.ContainsKey("token") ? GetStr(d, "token", "") : "";
                SendResponse(stream, "200 OK", "application/json; charset=utf-8", _json.Serialize(_engine.SaveGitHubToken(tok)));
                return;
            }
            if (method == "POST" && path == "/api/offline/log")
            {
                var d = ParseBody(body);
                _engine.LogOfflineEntry(
                    GetStr(d, "activity", "Offline Work"),
                    GetStr(d, "category", "Offline Work"),
                    GetStr(d, "project", ""),
                    GetInt(d, "minutes", 30),
                    GetStr(d, "startHHMM", ""));
                SendResponse(stream, "200 OK", "application/json; charset=utf-8", "{\"ok\":true}");
                return;
            }
            if (method == "POST" && path == "/api/update/check")
            {
                SendResponse(stream, "200 OK", "application/json; charset=utf-8", _engine.CheckUpdatesJson());
                return;
            }
            if (method == "POST" && path == "/api/update/install")
            {
                string err;
                bool ok = _engine.StartUpdateInstall(out err);
                string resp = ok
                    ? "{\"ok\":true,\"status\":\"installing\"}"
                    : _json.Serialize(new Dictionary<string, object> { { "ok", false }, { "error", err } });
                SendResponse(stream, "200 OK", "application/json; charset=utf-8", resp);
                return;
            }
            if (method == "GET" && path == "/api/report.html")
            {
                string dateParam = DateTime.Now.ToString("yyyy-MM-dd");
                if (!string.IsNullOrEmpty(query))
                {
                    foreach (string part in query.Split('&'))
                    {
                        if (part.StartsWith("date=", StringComparison.OrdinalIgnoreCase))
                        {
                            dateParam = Uri.UnescapeDataString(part.Substring(5));
                            break;
                        }
                    }
                }
                string html = _engine.BuildDailyReportHtml(dateParam);
                SendResponse(stream, "200 OK", "text/html; charset=utf-8", html);
                return;
            }
            if (method == "GET" && path == "/api/export.csv")
            {
                string csv = _engine.BuildCsv();
                byte[] bytes = Encoding.UTF8.GetBytes(csv);
                string hdr = "HTTP/1.1 200 OK\r\nContent-Type: text/csv; charset=utf-8\r\nContent-Disposition: attachment; filename=\"worklog-export.csv\"\r\nCache-Control: no-store\r\nContent-Length: " + bytes.Length + "\r\nConnection: close\r\n\r\n";
                byte[] hdrBytes = Encoding.ASCII.GetBytes(hdr);
                stream.Write(hdrBytes, 0, hdrBytes.Length);
                SendResponse(stream, "200 OK", "text/csv; charset=utf-8", "");
                return;
            }
            // --- UPSKILL v4.0 ROUTES ---
            if (method == "POST" && path == "/api/intentions/save")
            {
                var d = ParseBody(body);
                bool? done = d.ContainsKey("done") ? (bool?)GetBool(d, "done", false) : null;
                var item = _engine.TasksHabits.SaveIntention(
                    GetStr(d, "id", ""),
                    GetStr(d, "date", DateTime.Now.ToString("yyyy-MM-dd")),
                    d.ContainsKey("text") ? GetStr(d, "text", "") : null,
                    d.ContainsKey("project") ? GetStr(d, "project", "") : null,
                    GetStr(d, "linkedTaskId", ""),
                    done);
                SendResponse(stream, "200 OK", "application/json; charset=utf-8", _json.Serialize(item));
                return;
            }
            if (method == "POST" && path == "/api/intentions/delete")
            {
                var d = ParseBody(body);
                _engine.TasksHabits.DeleteIntention(GetStr(d, "id", ""));
                SendResponse(stream, "200 OK", "application/json; charset=utf-8", "{\"ok\":true}");
                return;
            }
            if (method == "GET" && path == "/api/calendar")
            {
                SendResponse(stream, "200 OK", "application/json; charset=utf-8", _json.Serialize(_engine.Calendar.GetSnapshot()));
                return;
            }
            if (method == "POST" && path == "/api/calendar/sync")
            {
                SendResponse(stream, "200 OK", "application/json; charset=utf-8", _json.Serialize(_engine.Calendar.SyncAllNow()));
                return;
            }
            if (method == "POST" && path == "/api/calendar/source/save")
            {
                var d = ParseBody(body);
                var snap = _engine.Calendar.AddOrUpdateSource(
                    GetStr(d, "id", ""), GetStr(d, "name", "Calendar"),
                    GetStr(d, "type", "ics-url"), GetStr(d, "location", ""),
                    GetStr(d, "color", "#38bdf8"), GetBool(d, "enabled", true));
                SendResponse(stream, "200 OK", "application/json; charset=utf-8", _json.Serialize(snap));
                return;
            }
            if (method == "POST" && path == "/api/calendar/source/delete")
            {
                var d = ParseBody(body);
                SendResponse(stream, "200 OK", "application/json; charset=utf-8", _json.Serialize(_engine.Calendar.DeleteSource(GetStr(d, "id", ""))));
                return;
            }
            if (method == "POST" && path == "/api/calendar/event/add")
            {
                var d = ParseBody(body);
                var snap = _engine.Calendar.AddManualEvent(
                    GetStr(d, "title", "Team Sync"), GetStr(d, "date", DateTime.Now.ToString("yyyy-MM-dd")),
                    GetStr(d, "startHHMM", "10:15"), GetInt(d, "durationMinutes", 30),
                    GetStr(d, "rrule", ""), GetStr(d, "joinUrl", ""));
                SendResponse(stream, "200 OK", "application/json; charset=utf-8", _json.Serialize(snap));
                return;
            }
            if (method == "POST" && path == "/api/calendar/event/mute")
            {
                var d = ParseBody(body);
                SendResponse(stream, "200 OK", "application/json; charset=utf-8",
                    _json.Serialize(_engine.Calendar.ToggleMuteEvent(GetStr(d, "uid", ""), GetBool(d, "muted", true))));
                return;
            }
            if (method == "POST" && path == "/api/calendar/event/delete")
            {
                var d = ParseBody(body);
                SendResponse(stream, "200 OK", "application/json; charset=utf-8",
                    _json.Serialize(_engine.Calendar.DeleteEvent(GetStr(d, "uid", ""))));
                return;
            }
            if (method == "POST" && path == "/api/tasks/save")
            {
                var d = ParseBody(body);
                var item = _engine.TasksHabits.SaveTask(
                    GetStr(d, "id", ""),
                    d.ContainsKey("title") ? GetStr(d, "title", "") : null,
                    d.ContainsKey("description") ? GetStr(d, "description", "") : null,
                    GetStr(d, "status", ""),
                    GetStr(d, "priority", ""),
                    d.ContainsKey("project") ? GetStr(d, "project", "") : null,
                    d.ContainsKey("tag") ? GetStr(d, "tag", "") : null,
                    d.ContainsKey("estimatedMinutes") ? GetInt(d, "estimatedMinutes", 0) : -1,
                    d.ContainsKey("dueDate") ? GetStr(d, "dueDate", "") : null,
                    d.ContainsKey("linkedBranch") ? GetStr(d, "linkedBranch", "") : null);
                SendResponse(stream, "200 OK", "application/json; charset=utf-8", _json.Serialize(item));
                return;
            }
            if (method == "POST" && path == "/api/tasks/focus")
            {
                var d = ParseBody(body);
                _engine.TasksHabits.SetActiveFocusTask(GetStr(d, "id", ""));
                SendResponse(stream, "200 OK", "application/json; charset=utf-8", "{\"ok\":true}");
                return;
            }
            if (method == "POST" && path == "/api/tasks/delete")
            {
                var d = ParseBody(body);
                _engine.TasksHabits.DeleteTask(GetStr(d, "id", ""));
                SendResponse(stream, "200 OK", "application/json; charset=utf-8", "{\"ok\":true}");
                return;
            }
            if (method == "POST" && path == "/api/habits/tick")
            {
                var d = ParseBody(body);
                _engine.TasksHabits.SetHabitCount(
                    GetStr(d, "id", ""),
                    GetStr(d, "date", DateTime.Now.ToString("yyyy-MM-dd")),
                    GetInt(d, "value", 1),
                    GetBool(d, "isDelta", true));
                SendResponse(stream, "200 OK", "application/json; charset=utf-8",
                    _json.Serialize(_engine.TasksHabits.BuildHabitsPayload(DateTime.Now.ToString("yyyy-MM-dd"))));
                return;
            }
            if (method == "POST" && path == "/api/habits/add")
            {
                var d = ParseBody(body);
                var h = _engine.TasksHabits.AddHabitDefinition(
                    GetStr(d, "name", "New Habit"), GetStr(d, "cadence", "daily"),
                    GetStr(d, "type", "boolean"), GetInt(d, "targetCount", 1));
                SendResponse(stream, "200 OK", "application/json; charset=utf-8", _json.Serialize(h));
                return;
            }
            if (method == "POST" && path == "/api/habits/delete")
            {
                var d = ParseBody(body);
                _engine.TasksHabits.DeleteHabitDefinition(GetStr(d, "id", ""));
                SendResponse(stream, "200 OK", "application/json; charset=utf-8", "{\"ok\":true}");
                return;
            }
            if (method == "POST" && path == "/api/learning/save")
            {
                var d = ParseBody(body);
                bool? done = d.ContainsKey("done") ? (bool?)GetBool(d, "done", false) : null;
                var it = _engine.TasksHabits.SaveLearningItem(
                    GetStr(d, "id", ""),
                    d.ContainsKey("title") ? GetStr(d, "title", "") : null,
                    GetStr(d, "url", ""),
                    GetStr(d, "tag", "#upskill"),
                    GetInt(d, "estMinutes", 15),
                    done);
                SendResponse(stream, "200 OK", "application/json; charset=utf-8", _json.Serialize(it));
                return;
            }
            if (method == "POST" && path == "/api/learning/delete")
            {
                var d = ParseBody(body);
                _engine.TasksHabits.DeleteLearningItem(GetStr(d, "id", ""));
                SendResponse(stream, "200 OK", "application/json; charset=utf-8", "{\"ok\":true}");
                return;
            }
            if (method == "POST" && path == "/api/renewals/save")
            {
                var d = ParseBody(body);
                bool? paid = d.ContainsKey("paid") ? (bool?)GetBool(d, "paid", false) : null;
                var it = _engine.TasksHabits.SaveRenewal(
                    GetStr(d, "id", ""),
                    d.ContainsKey("title") ? GetStr(d, "title", "") : null,
                    GetStr(d, "dueDate", ""),
                    GetStr(d, "cadence", "monthly"),
                    GetInt(d, "leadDays", 5),
                    GetStr(d, "notes", ""),
                    paid);
                SendResponse(stream, "200 OK", "application/json; charset=utf-8", _json.Serialize(it));
                return;
            }
            if (method == "POST" && path == "/api/renewals/delete")
            {
                var d = ParseBody(body);
                _engine.TasksHabits.DeleteRenewal(GetStr(d, "id", ""));
                SendResponse(stream, "200 OK", "application/json; charset=utf-8", "{\"ok\":true}");
                return;
            }
            if (method == "GET" && path == "/api/clipboard")
            {
                SendResponse(stream, "200 OK", "application/json; charset=utf-8", _json.Serialize(_engine.Clipboard.GetPayload()));
                return;
            }
            if (method == "POST" && path == "/api/clipboard/pin")
            {
                var d = ParseBody(body);
                _engine.Clipboard.TogglePin(GetStr(d, "id", ""), GetBool(d, "pinned", true));
                SendResponse(stream, "200 OK", "application/json; charset=utf-8", "{\"ok\":true}");
                return;
            }
            if (method == "POST" && path == "/api/clipboard/delete")
            {
                var d = ParseBody(body);
                _engine.Clipboard.DeleteEntry(GetStr(d, "id", ""));
                SendResponse(stream, "200 OK", "application/json; charset=utf-8", "{\"ok\":true}");
                return;
            }
            if (method == "POST" && path == "/api/clipboard/clear")
            {
                _engine.Clipboard.ClearUnpinned();
                SendResponse(stream, "200 OK", "application/json; charset=utf-8", "{\"ok\":true}");
                return;
            }
            if (method == "POST" && path == "/api/snippets/save")
            {
                var d = ParseBody(body);
                var sn = _engine.Clipboard.SaveSnippet(
                    GetStr(d, "id", ""), GetStr(d, "title", ""), GetStr(d, "folder", "General"), GetStr(d, "body", ""));
                SendResponse(stream, "200 OK", "application/json; charset=utf-8", _json.Serialize(sn));
                return;
            }
            if (method == "POST" && path == "/api/snippets/delete")
            {
                var d = ParseBody(body);
                _engine.Clipboard.DeleteSnippet(GetStr(d, "id", ""));
                SendResponse(stream, "200 OK", "application/json; charset=utf-8", "{\"ok\":true}");
                return;
            }
            if (method == "POST" && path == "/api/snippets/expand")
            {
                var d = ParseBody(body);
                SendResponse(stream, "200 OK", "application/json; charset=utf-8",
                    _json.Serialize(_engine.ExpandSnippetText(GetStr(d, "body", ""))));
                return;
            }
            if (method == "POST" && path == "/api/wellness/water")
            {
                _engine.Wellness.LogWaterGlass(_engine.TasksHabits);
                SendResponse(stream, "200 OK", "application/json; charset=utf-8", "{\"ok\":true}");
                return;
            }
            if (method == "POST" && path == "/api/wellness/eyebreak")
            {
                _engine.Wellness.AcknowledgeEyeBreak(_engine.TasksHabits);
                SendResponse(stream, "200 OK", "application/json; charset=utf-8", "{\"ok\":true}");
                return;
            }
            if (method == "GET" && path == "/api/brag")
            {
                int rDays = 7;
                if (!string.IsNullOrEmpty(query) && query.Contains("days="))
                {
                    foreach (string part in query.Split('&'))
                        if (part.StartsWith("days=", StringComparison.OrdinalIgnoreCase)) int.TryParse(part.Substring(5), out rDays);
                }
                SendResponse(stream, "200 OK", "application/json; charset=utf-8", _json.Serialize(_engine.BuildBragDocument(rDays)));
                return;
            }
            if (method == "POST" && path == "/api/ollama/refine")
            {
                var d = ParseBody(body);
                AppConfig cfg = _engine.GetConfigCopy();
                if (!cfg.ollamaEnabled)
                {
                    SendResponse(stream, "200 OK", "application/json; charset=utf-8", "{\"ok\":false,\"error\":\"Local Ollama toggle is off in Settings.\"}");
                    return;
                }
                SendResponse(stream, "200 OK", "application/json; charset=utf-8",
                    _json.Serialize(LocalOllamaClient.ProbeAndRefine(cfg.ollamaModel, GetStr(d, "text", ""), GetStr(d, "mode", "standup"))));
                return;
            }
            if (method == "POST" && path == "/api/backup/export-zip")
            {
                var res = BackupService.ExportZipBackup(_engine.Storage, "");
                SendResponse(stream, "200 OK", "application/json; charset=utf-8", _json.Serialize(res));
                return;
            }
            if (method == "POST" && path == "/api/backup/export-md")
            {
                var brag = _engine.BuildBragDocument(30);
                string md = brag.ContainsKey("markdown") ? Convert.ToString(brag["markdown"]) : "";
                var res = BackupService.ExportMarkdownVault(_engine.Storage, md, _engine.Storage.LoadNotes(), _engine.TasksHabits.GetTasksSnapshot());
                SendResponse(stream, "200 OK", "application/json; charset=utf-8", _json.Serialize(res));
                return;
            }
            if (method == "POST" && path == "/api/backup/restore")
            {
                var d = ParseBody(body);
                var res = BackupService.RestoreFromZip(_engine.Storage, GetStr(d, "path", ""));
                SendResponse(stream, "200 OK", "application/json; charset=utf-8", _json.Serialize(res));
                return;
            }
            SendResponse(stream, "404 Not Found", "text/plain; charset=utf-8", "Not found");
        }

        private static void SendResponse(NetworkStream stream, string status, string contentType, string content)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(content ?? "");
            string hdr = "HTTP/1.1 " + status + "\r\nContent-Type: " + contentType + "\r\nCache-Control: no-store\r\nContent-Length: " + bytes.Length + "\r\nConnection: close\r\n\r\n";
            byte[] hdrBytes = Encoding.ASCII.GetBytes(hdr);
            stream.Write(hdrBytes, 0, hdrBytes.Length);
            stream.Write(bytes, 0, bytes.Length);
        }

        private static void SendBytesResponse(NetworkStream stream, string status, string contentType, byte[] bytes)
        {
            if (bytes == null)
            {
                SendResponse(stream, "404 Not Found", "text/plain; charset=utf-8", "Asset not found");
                return;
            }
            string hdr = "HTTP/1.1 " + status + "\r\nContent-Type: " + contentType + "\r\nCache-Control: no-store\r\nContent-Length: " + bytes.Length + "\r\nConnection: close\r\n\r\n";
            byte[] hdrBytes = Encoding.ASCII.GetBytes(hdr);
            stream.Write(hdrBytes, 0, hdrBytes.Length);
            stream.Write(bytes, 0, bytes.Length);
        }

        public void Dispose()
        {
            _running = false;
            try { if (_listener != null) _listener.Stop(); } catch { }
        }
    }
}
