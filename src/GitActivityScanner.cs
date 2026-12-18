using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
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
            var commitsTodayOut = new List<Dictionary<string, object>>();
            var recentCommitsOut = new List<Dictionary<string, object>>();
            int totalCommitsToday = 0, totalPushedToday = 0, totalDirty = 0;

            try
            {
                List<string> gitDirs = DiscoverGitRepos(cfg);
                string todayPrefix = DateTime.Now.ToString("yyyy-MM-dd");
                string since30d = DateTime.Now.AddDays(-30).ToString("yyyy-MM-dd 00:00:00");
                string ghUser = (cfg != null && !string.IsNullOrWhiteSpace(cfg.githubUsername)) ? cfg.githubUsername.Trim() : "";

                foreach (string root in gitDirs)
                {
                    string branch = RunGit(root, "rev-parse --abbrev-ref HEAD");
                    if (string.IsNullOrEmpty(branch)) branch = "main";
                    string remoteUrl = RunGit(root, "remote get-url origin");
                    string repoLabel = FormatRepoName(root, remoteUrl);
                    string localAuthor = RunGit(root, "config user.name");

                    // Respect muted repos list
                    if (cfg != null && cfg.mutedRepos != null && cfg.mutedRepos.Exists(delegate(string m)
                    {
                        return string.Equals(m, repoLabel, StringComparison.OrdinalIgnoreCase)
                            || string.Equals(m, root, StringComparison.OrdinalIgnoreCase);
                    })) continue;

                    // Exclude unrelated legacy personal GitHub clones (e.g. old handle pratikjetani0/*) unless explicitly configured in gitRepoRoots
                    bool explicitlyPinned = cfg != null && cfg.gitRepoRoots != null && cfg.gitRepoRoots.Exists(delegate(string r)
                    {
                        return string.Equals((r ?? "").Trim().TrimEnd('\\'), root.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
                    });
                    if (!explicitlyPinned && !string.IsNullOrEmpty(ghUser) && repoLabel.Contains("/"))
                    {
                        string repoOwner = repoLabel.Split('/')[0];
                        if (!string.Equals(repoOwner, ghUser, StringComparison.OrdinalIgnoreCase) &&
                            repoOwner.StartsWith("pratik", StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }
                    }

                    // Identify unpushed commit hashes so each commit reflects true push status
                    var unpushedHashes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    string aheadHashes = RunGit(root, "log @{u}..HEAD --pretty=format:%h");
                    if (string.IsNullOrEmpty(aheadHashes)) aheadHashes = RunGit(root, "log origin/" + branch + "..HEAD --pretty=format:%h");
                    if (!string.IsNullOrWhiteSpace(aheadHashes))
                    {
                        foreach (string ah in aheadHashes.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                            unpushedHashes.Add(ah.Trim());
                    }

                    int repoCommitsToday = 0, repoPushedToday = 0, repoCommits14d = 0;
                    string lastCommitAt = "";
                    string lastCommitMsg = "";

                    string logRaw = RunGit(root, "log --since=\"" + since30d + "\" --pretty=format:\"%h|%s|%aI|%an\"");
                    if (!string.IsNullOrWhiteSpace(logRaw))
                    {
                        string[] lines = logRaw.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                        foreach (string line in lines)
                        {
                            string[] parts = line.Split(new[] { '|' }, 4);
                            if (parts.Length < 3) continue;
                            string hash = parts[0].Trim();
                            string msg = parts[1].Trim();
                            string iso = parts[2].Trim();
                            string author = parts.Length >= 4 ? parts[3].Trim() : localAuthor;

                            // Filter cleanly to the user's own commits when repo has collaborators
                            if (!IsMyAuthor(author, localAuthor, ghUser)) continue;

                            DateTime dtLocal;
                            if (!DateTime.TryParse(iso, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out dtLocal))
                                dtLocal = DateTime.Now;
                            else
                                dtLocal = dtLocal.ToLocalTime();

                            string dateStr = dtLocal.ToString("yyyy-MM-dd");
                            string hhmm = dtLocal.ToString("HH:mm");
                            string tsLocal = dtLocal.ToString("yyyy-MM-dd HH:mm");
                            bool isPushed = !unpushedHashes.Contains(hash);

                            repoCommits14d++;
                            if (string.IsNullOrEmpty(lastCommitAt)) { lastCommitAt = tsLocal; lastCommitMsg = msg; }

                            var item = new Dictionary<string, object>
                            {
                                { "repo", repoLabel },
                                { "branch", branch },
                                { "hash", hash },
                                { "message", msg },
                                { "date", dateStr },
                                { "time", hhmm },
                                { "timestamp", tsLocal },
                                { "iso", dtLocal.ToString("yyyy-MM-ddTHH:mm:ss") },
                                { "pushed", isPushed },
                                { "author", author },
                                { "source", "local" }
                            };
                            recentCommitsOut.Add(item);

                            if (string.Equals(dateStr, todayPrefix, StringComparison.Ordinal))
                            {
                                repoCommitsToday++;
                                totalCommitsToday++;
                                if (isPushed) { repoPushedToday++; totalPushedToday++; }
                                commitsTodayOut.Add(item);
                            }
                        }
                    }

                    int unpushedCount = unpushedHashes.Count;
                    if (unpushedCount == 0)
                    {
                        string ahead = RunGit(root, "rev-list --count @{u}..HEAD");
                        if (string.IsNullOrEmpty(ahead)) ahead = RunGit(root, "rev-list --count origin/" + branch + "..HEAD");
                        int.TryParse(ahead, out unpushedCount);
                    }

                    int dirty = 0;
                    string stRaw = RunGit(root, "status --porcelain");
                    if (!string.IsNullOrWhiteSpace(stRaw))
                        dirty = stRaw.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).Length;

                    // Only count dirty files & track repo if user committed here recently (last 14d) or repo matches ghUser
                    bool activeLast30d = repoCommits14d > 0 || unpushedCount > 0;
                    if (!activeLast30d && dirty > 0)
                    {
                        string recentAny = RunGit(root, "log -n 1 --since=\"14 days ago\" --pretty=format:%aI");
                        if (!string.IsNullOrWhiteSpace(recentAny)) activeLast30d = true;
                    }
                    if (!activeLast30d)
                    {
                        string recentAny = RunGit(root, "log -n 1 --since=\"30 days ago\" --pretty=format:%aI");
                        if (!string.IsNullOrWhiteSpace(recentAny)) activeLast30d = true;
                    }
                    if (activeLast30d) totalDirty += dirty;

                    if (activeLast30d)
                    {
                        if (string.IsNullOrEmpty(lastCommitAt))
                        {
                            string lRaw = RunGit(root, "log -n 1 --pretty=format:\"%s|%aI\"");
                            if (!string.IsNullOrWhiteSpace(lRaw))
                            {
                                string[] lp = lRaw.Split(new[] { '|' }, 2);
                                if (lp.Length == 2)
                                {
                                    DateTime ldt;
                                    lastCommitMsg = lp[0].Trim();
                                    if (DateTime.TryParse(lp[1].Trim(), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out ldt))
                                        lastCommitAt = ldt.ToLocalTime().ToString("yyyy-MM-dd HH:mm");
                                }
                            }
                        }
                        reposOut.Add(new Dictionary<string, object>
                        {
                            { "name", repoLabel },
                            { "path", root },
                            { "branch", branch },
                            { "remoteUrl", remoteUrl },
                            { "commitsToday", repoCommitsToday },
                            { "pushedToday", repoPushedToday },
                            { "commits14d", repoCommits14d },
                            { "unpushed", Math.Max(0, unpushedCount) },
                            { "dirtyFiles", dirty },
                            { "lastCommitAt", lastCommitAt },
                            { "lastCommitMsg", lastCommitMsg }
                        });
                    }
                }
            }
            catch { }

            reposOut.Sort(delegate(Dictionary<string, object> a, Dictionary<string, object> b)
            {
                int cmp = ((int)b["commitsToday"]).CompareTo((int)a["commitsToday"]);
                if (cmp != 0) return cmp;
                cmp = ((int)b["commits14d"]).CompareTo((int)a["commits14d"]);
                if (cmp != 0) return cmp;
                cmp = string.Compare((string)b["lastCommitAt"], (string)a["lastCommitAt"], StringComparison.Ordinal);
                if (cmp != 0) return cmp;
                return ((int)b["dirtyFiles"]).CompareTo((int)a["dirtyFiles"]);
            });
            commitsTodayOut.Sort(delegate(Dictionary<string, object> a, Dictionary<string, object> b)
            {
                return string.Compare((string)b["iso"], (string)a["iso"], StringComparison.Ordinal);
            });
            recentCommitsOut.Sort(delegate(Dictionary<string, object> a, Dictionary<string, object> b)
            {
                return string.Compare((string)b["iso"], (string)a["iso"], StringComparison.Ordinal);
            });
            if (commitsTodayOut.Count > 30) commitsTodayOut = commitsTodayOut.GetRange(0, 30);
            if (recentCommitsOut.Count > 120) recentCommitsOut = recentCommitsOut.GetRange(0, 120);

            result["repos"] = reposOut;
            result["commits"] = commitsTodayOut;
            result["recentCommits"] = recentCommitsOut;
            result["totalCommitsToday"] = totalCommitsToday;
            result["totalPushedToday"] = totalPushedToday;
            result["totalDirtyFiles"] = totalDirty;
            result["scannedAt"] = DateTime.Now.ToString("HH:mm");
            return result;
        }

        private static bool IsMyAuthor(string author, string localAuthor, string ghUser)
        {
            if (string.IsNullOrEmpty(author)) return true;
            if (!string.IsNullOrEmpty(ghUser) && string.Equals(author, ghUser, StringComparison.OrdinalIgnoreCase)) return true;
            if (!string.IsNullOrEmpty(localAuthor) && string.Equals(author, localAuthor, StringComparison.OrdinalIgnoreCase)) return true;
            if (!string.IsNullOrEmpty(ghUser) && author.IndexOf(ghUser, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return string.IsNullOrEmpty(localAuthor);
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
                @"d:\work",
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
                        if (candidates.Count >= 24) break;
                        string name = Path.GetFileName(sub);
                        if (string.IsNullOrEmpty(name) || name.StartsWith(".") || name == "node_modules" || name == "Windows" || name == "$RECYCLE.BIN") continue;
                        AddIfGit(sub, seen, candidates);
                        // Depth 2 scan so future sub-folder clones (e.g. d:\projects\client\app) auto-discover
                        if (b.Length > 3)
                        {
                            try
                            {
                                foreach (string sub2 in Directory.GetDirectories(sub))
                                {
                                    if (candidates.Count >= 24) break;
                                    string n2 = Path.GetFileName(sub2);
                                    if (!string.IsNullOrEmpty(n2) && !n2.StartsWith(".") && n2 != "node_modules")
                                        AddIfGit(sub2, seen, candidates);
                                }
                            }
                            catch { }
                        }
                    }
                }
                catch { }
                if (candidates.Count >= 24) break;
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
                    if (!p.WaitForExit(1500)) { try { p.Kill(); } catch { } return ""; }
                    return p.ExitCode == 0 ? (output ?? "").Trim() : "";
                }
            }
            catch { return ""; }
        }
    }
}
