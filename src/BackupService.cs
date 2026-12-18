using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace WorklogDesktop
{
    /// <summary>
    /// Portable local ZIP Backup & Markdown Vault Exporter. Zero cloud dependencies.
    /// </summary>
    public static class BackupService
    {
        private static readonly string[] SafeVaultFiles = new[]
        {
            "settings.json", "notes.json", "tasks.json", "habits.json",
            "intentions.json", "calendar-sources.json", "calendar-events.json",
            "snippets.json", "learning-queue.json", "renewals.json"
        };

        public static Dictionary<string, object> ExportZipBackup(StorageService storage, string outputZipPath)
        {
            var res = new Dictionary<string, object> { { "ok", false }, { "path", "" }, { "files", 0 }, { "error", "" } };
            try
            {
                string backupsDir = Path.Combine(storage.DataDir, "backups");
                Directory.CreateDirectory(backupsDir);
                string target = string.IsNullOrWhiteSpace(outputZipPath)
                    ? Path.Combine(backupsDir, "upskill-backup-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".zip")
                    : outputZipPath;

                string stage = Path.Combine(backupsDir, "_stage_" + Guid.NewGuid().ToString("N").Substring(0, 6));
                Directory.CreateDirectory(stage);
                int copied = 0;
                try
                {
                    foreach (string fname in SafeVaultFiles)
                    {
                        string src = Path.Combine(storage.DataDir, fname);
                        if (File.Exists(src))
                        {
                            File.Copy(src, Path.Combine(stage, fname), true);
                            copied++;
                        }
                    }
                    string dailySrc = Path.Combine(storage.DataDir, "daily");
                    if (Directory.Exists(dailySrc))
                    {
                        string dailyDst = Path.Combine(stage, "daily");
                        Directory.CreateDirectory(dailyDst);
                        foreach (string f in Directory.GetFiles(dailySrc, "*.json"))
                        {
                            File.Copy(f, Path.Combine(dailyDst, Path.GetFileName(f)), true);
                            copied++;
                        }
                    }

                    if (File.Exists(target)) File.Delete(target);
                    ZipFile.CreateFromDirectory(stage, target);
                    res["ok"] = true;
                    res["path"] = target;
                    res["files"] = copied;
                }
                finally
                {
                    try { if (Directory.Exists(stage)) Directory.Delete(stage, true); } catch { }
                }
            }
            catch (Exception ex) { res["error"] = ex.Message; }
            return res;
        }

        public static Dictionary<string, object> ExportMarkdownVault(StorageService storage, string bragMarkdown, List<NoteItem> notes, List<TaskItem> tasks)
        {
            var res = new Dictionary<string, object> { { "ok", false }, { "dir", "" }, { "error", "" } };
            try
            {
                string outDir = Path.Combine(storage.DataDir, "backups", "markdown-vault-" + DateTime.Now.ToString("yyyyMMdd-HHmm"));
                Directory.CreateDirectory(outDir);

                File.WriteAllText(Path.Combine(outDir, "Career-Brag-Document.md"), bragMarkdown ?? "", StorageService.Utf8NoBom);

                StringBuilder nb = new StringBuilder();
                nb.AppendLine("# Upskill Notebook Export (" + DateTime.Now.ToString("yyyy-MM-dd") + ")");
                nb.AppendLine();
                if (notes != null)
                {
                    foreach (NoteItem n in notes)
                    {
                        if (n.archived) continue;
                        nb.AppendLine("- **[" + (string.IsNullOrEmpty(n.tag) ? "Note" : n.tag) + "]** (" + (n.updatedAt ?? n.createdAt) + ")");
                        nb.AppendLine("  " + (n.content ?? "").Replace("\n", "\n  "));
                        nb.AppendLine();
                    }
                }
                File.WriteAllText(Path.Combine(outDir, "Notebook.md"), nb.ToString(), StorageService.Utf8NoBom);

                StringBuilder tb = new StringBuilder();
                tb.AppendLine("# Tasks Export (" + DateTime.Now.ToString("yyyy-MM-dd") + ")");
                tb.AppendLine();
                if (tasks != null)
                {
                    foreach (TaskItem t in tasks)
                    {
                        string mark = t.status == "done" ? "x" : " ";
                        tb.AppendLine(string.Format("- [{0}] **{1}** ({2} · {3} · tracked {4}m)",
                            mark, t.title, t.priority, t.project, t.trackedSeconds / 60));
                    }
                }
                File.WriteAllText(Path.Combine(outDir, "Tasks.md"), tb.ToString(), StorageService.Utf8NoBom);

                res["ok"] = true;
                res["dir"] = outDir;
            }
            catch (Exception ex) { res["error"] = ex.Message; }
            return res;
        }

        public static Dictionary<string, object> RestoreFromZip(StorageService storage, string zipPath)
        {
            var res = new Dictionary<string, object> { { "ok", false }, { "restored", 0 }, { "error", "" } };
            try
            {
                if (string.IsNullOrWhiteSpace(zipPath) || !File.Exists(zipPath))
                {
                    res["error"] = "Backup zip file not found.";
                    return res;
                }
                string stage = Path.Combine(storage.DataDir, "backups", "_restore_" + Guid.NewGuid().ToString("N").Substring(0, 6));
                Directory.CreateDirectory(stage);
                int count = 0;
                try
                {
                    ZipFile.ExtractToDirectory(zipPath, stage);
                    foreach (string fname in SafeVaultFiles)
                    {
                        string s = Path.Combine(stage, fname);
                        if (File.Exists(s))
                        {
                            string dst = Path.Combine(storage.DataDir, fname);
                            storage.AtomicWriteBytes(dst, File.ReadAllBytes(s));
                            count++;
                        }
                    }
                    string dailySrc = Path.Combine(stage, "daily");
                    if (Directory.Exists(dailySrc))
                    {
                        string dailyDst = Path.Combine(storage.DataDir, "daily");
                        Directory.CreateDirectory(dailyDst);
                        foreach (string f in Directory.GetFiles(dailySrc, "????-??-??.json"))
                        {
                            storage.AtomicWriteBytes(Path.Combine(dailyDst, Path.GetFileName(f)), File.ReadAllBytes(f));
                            count++;
                        }
                    }
                    res["ok"] = true;
                    res["restored"] = count;
                }
                finally
                {
                    try { if (Directory.Exists(stage)) Directory.Delete(stage, true); } catch { }
                }
            }
            catch (Exception ex) { res["error"] = ex.Message; }
            return res;
        }
    }
}
