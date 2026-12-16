using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace WorklogDesktop
{
    public static class GitActivityScanner
    {
        public static Dictionary<string, object> ScanToday(AppConfig cfg)
        {
            var result = new Dictionary<string, object>();
            var reposOut = new List<Dictionary<string, object>>();
            var commitsOut = new List<Dictionary<string, object>>();
            int totalCommits = 0, totalPushed = 0, totalDirty = 0;

            try
            {
                List<string> gitDirs = DiscoverGitRepos(cfg);
                string todayPrefix = DateTime.Now.ToString("yyyy-MM-dd");

                foreach (string root in gitDirs)
                {
                    string branch = RunGit(root, "rev-parse --abbrev-ref HEAD");
                    if (string.IsNullOrEmpty(branch)) branch = "main";
                    string remoteUrl = RunGit(root, "remote get-url origin");
                    string repoLabel = FormatRepoName(root, remoteUrl);

                    string logRaw = RunGit(root, "log --since=\"" + todayPrefix + " 00:00:00\" --pretty=format:\"%h|%s|%aI\"");
                    int repoCommits = 0;
                    if (!string.IsNullOrWhiteSpace(logRaw))
                    {
                        string[] lines = logRaw.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                        foreach (string line in lines)
                        {
                            string[] parts = line.Split(new[] { '|' }, 3);
                            if (parts.Length < 3) continue;
                            repoCommits++;
                            totalCommits++;
                            string iso = parts[2].Trim();
                            string hhmm = iso.Length >= 16 && iso[10] == 'T' ? iso.Substring(11, 5) : "--:--";
                            commitsOut.Add(new Dictionary<string, object>
                            {
                                { "repo", repoLabel },
                                { "branch", branch },
                                { "hash", parts[0].Trim() },
                                { "message", parts[1].Trim() },
                                { "time", hhmm },
                                { "iso", iso }
                            });
                        }
                    }

                    int unpushed = 0;
                    string ahead = RunGit(root, "rev-list --count @{u}..HEAD");
                    if (string.IsNullOrEmpty(ahead)) ahead = RunGit(root, "rev-list --count origin/" + branch + "..HEAD");
                    int.TryParse(ahead, out unpushed);
                    int pushedToday = Math.Max(0, repoCommits - Math.Max(0, unpushed));
                    totalPushed += pushedToday;

                    int dirty = 0;
                    string stRaw = RunGit(root, "status --porcelain");
                    if (!string.IsNullOrWhiteSpace(stRaw))
                        dirty = stRaw.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).Length;
                    totalDirty += dirty;

                    if (repoCommits > 0 || dirty > 0 || reposOut.Count < 6)
                    {
                        reposOut.Add(new Dictionary<string, object>
                        {
                            { "name", repoLabel },
                            { "path", root },
                            { "branch", branch },
                            { "commitsToday", repoCommits },
                            { "pushedToday", pushedToday },
                            { "unpushed", Math.Max(0, unpushed) },
                            { "dirtyFiles", dirty }
                        });
                    }
                }
            }
            catch { }

            reposOut.Sort(delegate(Dictionary<string, object> a, Dictionary<string, object> b)
            {
                int cmp = ((int)b["commitsToday"]).CompareTo((int)a["commitsToday"]);
                return cmp != 0 ? cmp : ((int)b["dirtyFiles"]).CompareTo((int)a["dirtyFiles"]);
            });
            commitsOut.Sort(delegate(Dictionary<string, object> a, Dictionary<string, object> b)
            {
                return string.Compare((string)b["iso"], (string)a["iso"], StringComparison.Ordinal);
            });
            if (commitsOut.Count > 25) commitsOut = commitsOut.GetRange(0, 25);

            result["repos"] = reposOut;
            result["commits"] = commitsOut;
            result["totalCommitsToday"] = totalCommits;
            result["totalPushedToday"] = totalPushed;
            result["totalDirtyFiles"] = totalDirty;
            result["scannedAt"] = DateTime.Now.ToString("HH:mm");
            return result;
        }

        private static List<string> DiscoverGitRepos(AppConfig cfg)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var candidates = new List<string>();

            if (cfg != null && cfg.gitRepoRoots != null)
            {
                foreach (string r in cfg.gitRepoRoots)
                {
                    if (!string.IsNullOrWhiteSpace(r)) AddIfGit(r.Trim(), seen, candidates);
                }
            }

            string userHome = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string[] bases = new[]
            {
                @"d:\worklog",
                @"d:\projects",
                @"d:\",
                @"c:\work",
                Path.Combine(userHome, "source\\repos"),
                Path.Combine(userHome, "Documents\\GitHub"),
                Path.Combine(userHome, "Projects"),
                Path.Combine(userHome, "Desktop")
            };

            foreach (string b in bases)
            {
                if (!Directory.Exists(b)) continue;
                AddIfGit(b, seen, candidates);
                try
                {
                    foreach (string sub in Directory.GetDirectories(b))
                    {
                        if (candidates.Count >= 12) break;
                        string name = Path.GetFileName(sub);
                        if (name.StartsWith(".") || name == "node_modules" || name == "Windows" || name == "$RECYCLE.BIN") continue;
                        AddIfGit(sub, seen, candidates);
                    }
                }
                catch { }
                if (candidates.Count >= 12) break;
            }
            return candidates;
        }

        private static void AddIfGit(string dir, HashSet<string> seen, List<string> list)
        {
            try
            {
                if (Directory.Exists(Path.Combine(dir, ".git")) && seen.Add(dir)) list.Add(dir);
            }
            catch { }
        }

        private static string FormatRepoName(string root, string remoteUrl)
        {
            if (!string.IsNullOrWhiteSpace(remoteUrl))
            {
                Match m = Regex.Match(remoteUrl.Trim(), @"[:/]([^/]+/[^/]+?)(?:\.git)?$", RegexOptions.IgnoreCase);
                if (m.Success) return m.Groups[1].Value;
            }
            return Path.GetFileName(root.TrimEnd('\\', '/')) ?? root;
        }

        private static string RunGit(string workDir, string args)
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo("git", args)
                {
                    WorkingDirectory = workDir,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    StandardOutputEncoding = Encoding.UTF8
                };
                using (Process p = Process.Start(psi))
                {
                    if (p == null) return "";
                    string output = p.StandardOutput.ReadToEnd();
                    if (!p.WaitForExit(1400)) { try { p.Kill(); } catch { } return ""; }
                    return p.ExitCode == 0 ? (output ?? "").Trim() : "";
                }
            }
            catch { return ""; }
        }
    }
}
