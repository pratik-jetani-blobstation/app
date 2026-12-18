using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Net;
using System.Text;
using System.Web.Script.Serialization;

namespace WorklogDesktop
{
    /// <summary>
    /// 100% Read-Only GitHub Studio sync focused on user commits with timestamps,
    /// authored/assigned PRs with timestamps, and active working repositories only.
    /// </summary>
    public static class GitHubApiService
    {
        public static Dictionary<string, object> FetchAll(string username, string token)
        {
            return FetchAll(username, token, null);
        }

        public static Dictionary<string, object> FetchAll(string username, string token, List<string> mutedRepos)
        {
            string targetUser = string.IsNullOrWhiteSpace(username) ? "pratik-jetani-blobstation" : username.Trim();
            bool hasToken = !string.IsNullOrWhiteSpace(token);
            var js = new JavaScriptSerializer { MaxJsonLength = 32 * 1024 * 1024 };

            var result = new Dictionary<string, object>
            {
                { "username", targetUser },
                { "authenticated", hasToken },
                { "mode", hasToken ? "full" : "public" },
                { "syncedAt", DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") },
                { "error", "" }
            };

            try
            {
                ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072 | SecurityProtocolType.Tls;

                if (hasToken)
                {
                    PopulateAuthenticated(targetUser, token.Trim(), js, result);
                }
                else
                {
                    PopulatePublicOnly(targetUser, js, result);
                }
            }
            catch (Exception ex)
            {
                result["error"] = ex.Message;
            }

            if (mutedRepos != null && mutedRepos.Count > 0)
            {
                var mutedSet = new HashSet<string>(mutedRepos, StringComparer.OrdinalIgnoreCase);
                var ar = result["repos"] as List<Dictionary<string, object>>;
                if (ar != null) ar.RemoveAll(delegate(Dictionary<string, object> r) { return mutedSet.Contains(Str(r, "fullName", "")); });
                var mc = result["myCommits"] as List<Dictionary<string, object>>;
                if (mc != null) mc.RemoveAll(delegate(Dictionary<string, object> c) { return mutedSet.Contains(Str(c, "repo", "")); });
                var prs = result["pullRequests"] as List<Dictionary<string, object>>;
                if (prs != null) prs.RemoveAll(delegate(Dictionary<string, object> p) { return mutedSet.Contains(Str(p, "repo", "")); });
            }

            if (!result.ContainsKey("repos")) result["repos"] = new List<Dictionary<string, object>>();
            if (!result.ContainsKey("myCommits")) result["myCommits"] = new List<Dictionary<string, object>>();
            if (!result.ContainsKey("pullRequests")) result["pullRequests"] = new List<Dictionary<string, object>>();
            if (!result.ContainsKey("calendar")) result["calendar"] = new List<Dictionary<string, object>>();
            if (!result.ContainsKey("stats")) result["stats"] = new Dictionary<string, object>();
            return result;
        }

        private static void PopulateAuthenticated(string fallbackUser, string token, JavaScriptSerializer js, Dictionary<string, object> result)
        {
            Dictionary<string, object> userObj = HttpGetJson("https://api.github.com/user", token, js) as Dictionary<string, object>;
            string login = Str(userObj, "login", fallbackUser);
            result["username"] = login;
            result["profile"] = BuildProfile(userObj, login);

            var allRepoMap = new Dictionary<string, Dictionary<string, object>>(StringComparer.OrdinalIgnoreCase);
            for (int page = 1; page <= 3; page++)
            {
                string url = "https://api.github.com/user/repos?affiliation=owner,collaborator,organization_member&sort=pushed&per_page=100&page=" + page;
                IEnumerable list = HttpGetJson(url, token, js) as IEnumerable;
                if (list == null) break;
                int count = 0;
                foreach (object item in list)
                {
                    Dictionary<string, object> r = item as Dictionary<string, object>;
                    if (r == null) continue;
                    count++;
                    var clean = NormalizeRepo(r, login);
                    string full = Str(clean, "fullName", "");
                    if (!string.IsNullOrEmpty(full)) allRepoMap[full] = clean;
                }
                if (count < 100) break;
            }

            // GraphQL 365-day contribution calendar + ONLY repos the user personally contributed to
            var calendarList = new List<Dictionary<string, object>>();
            int totalCommits = 0, totalPRs = 0, totalReviews = 0, totalIssues = 0, restrictedCount = 0;
            int todayContributions = 0;
            var contributedSlugs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            try
            {
                string fromIso = DateTime.UtcNow.AddDays(-364).ToString("yyyy-MM-ddTHH:mm:ssZ");
                string toIso = DateTime.UtcNow.AddDays(1).ToString("yyyy-MM-ddTHH:mm:ssZ");
                string query = @"query($login:String!,$from:DateTime!,$to:DateTime!){user(login:$login){contributionsCollection(from:$from,to:$to){totalCommitContributions totalPullRequestContributions totalPullRequestReviewContributions totalIssueContributions restrictedContributionsCount contributionCalendar{totalContributions weeks{contributionDays{date contributionCount}}} commitContributionsByRepository(maxRepositories:40){repository{nameWithOwner isPrivate url primaryLanguage{name} owner{login}} contributions{totalCount}} pullRequestContributionsByRepository(maxRepositories:30){repository{nameWithOwner isPrivate url primaryLanguage{name} owner{login}} contributions{totalCount}}}}}";
                var gqlBody = new Dictionary<string, object>
                {
                    { "query", query },
                    { "variables", new Dictionary<string, object> { { "login", login }, { "from", fromIso }, { "to", toIso } } }
                };
                Dictionary<string, object> gql = HttpPostGraphQl(gqlBody, token, js);
                Dictionary<string, object> data = gql != null && gql.ContainsKey("data") ? gql["data"] as Dictionary<string, object> : null;
                Dictionary<string, object> usr = data != null && data.ContainsKey("user") ? data["user"] as Dictionary<string, object> : null;
                Dictionary<string, object> col = usr != null && usr.ContainsKey("contributionsCollection") ? usr["contributionsCollection"] as Dictionary<string, object> : null;

                if (col != null)
                {
                    totalCommits = IntVal(col, "totalCommitContributions");
                    totalPRs = IntVal(col, "totalPullRequestContributions");
                    totalReviews = IntVal(col, "totalPullRequestReviewContributions");
                    totalIssues = IntVal(col, "totalIssueContributions");
                    restrictedCount = IntVal(col, "restrictedContributionsCount");

                    Dictionary<string, object> cal = col.ContainsKey("contributionCalendar") ? col["contributionCalendar"] as Dictionary<string, object> : null;
                    IEnumerable weeks = cal != null && cal.ContainsKey("weeks") ? cal["weeks"] as IEnumerable : null;
                    string todayStr = DateTime.Now.ToString("yyyy-MM-dd");
                    if (weeks != null)
                    {
                        foreach (object w in weeks)
                        {
                            Dictionary<string, object> wd = w as Dictionary<string, object>;
                            IEnumerable days = wd != null && wd.ContainsKey("contributionDays") ? wd["contributionDays"] as IEnumerable : null;
                            if (days == null) continue;
                            foreach (object dObj in days)
                            {
                                Dictionary<string, object> dd = dObj as Dictionary<string, object>;
                                if (dd == null) continue;
                                string dStr = Str(dd, "date", "");
                                int cnt = IntVal(dd, "contributionCount");
                                if (string.Equals(dStr, todayStr, StringComparison.Ordinal)) todayContributions = cnt;
                                calendarList.Add(new Dictionary<string, object> { { "date", dStr }, { "count", cnt } });
                            }
                        }
                    }

                    MergeContributedRepos(col, "commitContributionsByRepository", "commitsYear", login, allRepoMap, contributedSlugs);
                    MergeContributedRepos(col, "pullRequestContributionsByRepository", "prsYear", login, allRepoMap, contributedSlugs);
                }
            }
            catch { }

            // User PRs (authored or involving user) with exact local timestamps
            var prList = FetchPullRequests("is:pr+involves:" + Uri.EscapeDataString(login) + "+archived:false", login, token, js);
            foreach (var pr in prList)
            {
                string rn = Str(pr, "repo", "");
                if (string.IsNullOrEmpty(rn)) continue;
                contributedSlugs.Add(rn);
                if (allRepoMap.ContainsKey(rn) && Str(pr, "state", "") == "open")
                    allRepoMap[rn]["openPrs"] = IntVal(allRepoMap[rn], "openPrs") + 1;
            }

            // Pick active candidate repos (contributed or recently pushed) and fetch user's timestamped commits (last 14d)
            var candidatesForCommits = new List<Dictionary<string, object>>();
            DateTime cutoff60 = DateTime.UtcNow.AddDays(-60);
            foreach (var r in allRepoMap.Values)
            {
                string full = Str(r, "fullName", "");
                bool mineRecent = Str(r, "relation", "") == "owner" && ParseUtc(Str(r, "pushedAt", "")) >= cutoff60;
                if (contributedSlugs.Contains(full) || mineRecent) candidatesForCommits.Add(r);
            }
            candidatesForCommits.Sort(delegate(Dictionary<string, object> a, Dictionary<string, object> b)
            {
                return string.Compare(Str(b, "pushedAt", ""), Str(a, "pushedAt", ""), StringComparison.Ordinal);
            });

            var myCommits = new List<Dictionary<string, object>>();
            DateTime since30 = DateTime.UtcNow.AddDays(-30);
            string since30Iso = since30.ToString("yyyy-MM-ddTHH:mm:ssZ");
            int checkedRepos = 0;
            foreach (var r in candidatesForCommits)
            {
                if (checkedRepos >= 18) break;
                if (ParseUtc(Str(r, "pushedAt", "")) < since30 && IntVal(r, "commitsYear") <= 0) continue;
                string full = Str(r, "fullName", "");
                string defBranch = Str(r, "defaultBranch", "main");
                checkedRepos++;
                int found = FetchRepoAuthorCommits(full, defBranch, login, since30Iso, token, js, myCommits);
                r["commits14d"] = found;
                if (found > 0) contributedSlugs.Add(full);
            }

            // Strictly keep ONLY active working repos (never dump untouched org repos)
            var activeRepos = new List<Dictionary<string, object>>();
            foreach (var r in allRepoMap.Values)
            {
                string full = Str(r, "fullName", "");
                bool isWorking = IntVal(r, "commitsYear") > 0 ||
                                 IntVal(r, "commits14d") > 0 ||
                                 IntVal(r, "prsYear") > 0 ||
                                 contributedSlugs.Contains(full);
                if (isWorking) activeRepos.Add(r);
            }
            activeRepos.Sort(delegate(Dictionary<string, object> a, Dictionary<string, object> b)
            {
                int cmp = IntVal(b, "commits14d").CompareTo(IntVal(a, "commits14d"));
                if (cmp != 0) return cmp;
                return string.Compare(Str(b, "pushedAt", ""), Str(a, "pushedAt", ""), StringComparison.Ordinal);
            });
            myCommits.Sort(delegate(Dictionary<string, object> a, Dictionary<string, object> b)
            {
                return string.Compare(Str(b, "iso", ""), Str(a, "iso", ""), StringComparison.Ordinal);
            });
            if (myCommits.Count > 120) myCommits = myCommits.GetRange(0, 120);

            FinalizeCollections(activeRepos, myCommits, prList, calendarList,
                totalCommits, totalPRs, totalReviews, totalIssues, restrictedCount, todayContributions, result);
        }

        private static void PopulatePublicOnly(string username, JavaScriptSerializer js, Dictionary<string, object> result)
        {
            Dictionary<string, object> userObj = HttpGetJson("https://api.github.com/users/" + Uri.EscapeDataString(username), "", js) as Dictionary<string, object>;
            string login = Str(userObj, "login", username);
            result["username"] = login;
            result["profile"] = BuildProfile(userObj, login);

            var allRepoMap = new Dictionary<string, Dictionary<string, object>>(StringComparer.OrdinalIgnoreCase);
            var activeSlugs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            IEnumerable list = HttpGetJson("https://api.github.com/users/" + Uri.EscapeDataString(login) + "/repos?type=all&sort=pushed&per_page=100", "", js) as IEnumerable;
            if (list != null)
            {
                foreach (object item in list)
                {
                    Dictionary<string, object> r = item as Dictionary<string, object>;
                    if (r == null) continue;
                    var clean = NormalizeRepo(r, login);
                    string full = Str(clean, "fullName", "");
                    if (!string.IsNullOrEmpty(full)) allRepoMap[full] = clean;
                }
            }

            var myCommits = new List<Dictionary<string, object>>();
            var seenShas = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var dayCounts = new Dictionary<string, int>(StringComparer.Ordinal);
            int totalCommits = 0;

            IEnumerable events = HttpGetJson("https://api.github.com/users/" + Uri.EscapeDataString(login) + "/events/public?per_page=60", "", js) as IEnumerable;
            if (events != null)
            {
                foreach (object evObj in events)
                {
                    Dictionary<string, object> ev = evObj as Dictionary<string, object>;
                    if (ev == null) continue;
                    string created = Str(ev, "created_at", "");
                    DateTime dtLocal = ToLocalDt(created);
                    string datePart = dtLocal.ToString("yyyy-MM-dd");
                    string evType = Str(ev, "type", "");
                    Dictionary<string, object> repoRef = ev.ContainsKey("repo") ? ev["repo"] as Dictionary<string, object> : null;
                    string rFull = Str(repoRef, "name", "");
                    if (!string.IsNullOrEmpty(rFull)) activeSlugs.Add(rFull);

                    int delta = 1;
                    if (evType == "PushEvent")
                    {
                        Dictionary<string, object> pl = ev.ContainsKey("payload") ? ev["payload"] as Dictionary<string, object> : null;
                        string refStr = pl != null ? Str(pl, "ref", "main") : "main";
                        if (refStr.StartsWith("refs/heads/")) refStr = refStr.Substring(11);
                        IEnumerable evCommits = pl != null && pl.ContainsKey("commits") ? pl["commits"] as IEnumerable : null;
                        int addedHere = 0;
                        if (evCommits != null)
                        {
                            foreach (object cObj in evCommits)
                            {
                                Dictionary<string, object> c = cObj as Dictionary<string, object>;
                                if (c == null) continue;
                                string fullSha = Str(c, "sha", "");
                                string shortSha = fullSha.Length >= 7 ? fullSha.Substring(0, 7) : fullSha;
                                string msg = FirstLine(Str(c, "message", ""));
                                if (!string.IsNullOrEmpty(shortSha) && seenShas.Add(rFull + ":" + shortSha))
                                {
                                    myCommits.Add(new Dictionary<string, object>
                                    {
                                        { "repo", rFull },
                                        { "branch", refStr },
                                        { "hash", shortSha },
                                        { "message", msg },
                                        { "date", datePart },
                                        { "time", dtLocal.ToString("HH:mm") },
                                        { "timestamp", dtLocal.ToString("yyyy-MM-dd HH:mm") },
                                        { "iso", dtLocal.ToString("yyyy-MM-ddTHH:mm:ss") },
                                        { "pushed", true },
                                        { "htmlUrl", "https://github.com/" + rFull + "/commit/" + fullSha },
                                        { "source", "github" }
                                    });
                                    addedHere++;
                                }
                            }
                        }
                        int sz = pl != null ? IntVal(pl, "size") : 1;
                        delta = Math.Max(addedHere, Math.Max(1, sz));
                        totalCommits += delta;
                    }
                    dayCounts[datePart] = (dayCounts.ContainsKey(datePart) ? dayCounts[datePart] : 0) + delta;
                }
            }

            // Also fetch commits directly on top 8 active public repos (30d rolling)
            string since30Iso = DateTime.UtcNow.AddDays(-30).ToString("yyyy-MM-ddTHH:mm:ssZ");
            int checkedPub = 0;
            foreach (var r in allRepoMap.Values)
            {
                if (checkedPub >= 8) break;
                string full = Str(r, "fullName", "");
                if (!activeSlugs.Contains(full) && ParseUtc(Str(r, "pushedAt", "")) < DateTime.UtcNow.AddDays(-30)) continue;
                checkedPub++;
                var tmp = new List<Dictionary<string, object>>();
                int f = FetchRepoAuthorCommits(full, Str(r, "defaultBranch", "main"), login, since30Iso, "", js, tmp);
                r["commits14d"] = f;
                if (f > 0) activeSlugs.Add(full);
                foreach (var c in tmp)
                {
                    if (seenShas.Add(Str(c, "repo", "") + ":" + Str(c, "hash", ""))) myCommits.Add(c);
                }
            }

            var calList = new List<Dictionary<string, object>>();
            DateTime start = DateTime.Now.Date.AddDays(-89);
            int todayCnt = 0;
            string todayKey = DateTime.Now.ToString("yyyy-MM-dd");
            for (DateTime d = start; d <= DateTime.Now.Date; d = d.AddDays(1))
            {
                string ds = d.ToString("yyyy-MM-dd");
                int c = dayCounts.ContainsKey(ds) ? dayCounts[ds] : 0;
                if (ds == todayKey) todayCnt = c;
                calList.Add(new Dictionary<string, object> { { "date", ds }, { "count", c } });
            }

            var prList = FetchPullRequests("is:pr+involves:" + Uri.EscapeDataString(login) + "+is:public", login, "", js);
            foreach (var pr in prList)
            {
                string rn = Str(pr, "repo", "");
                if (!string.IsNullOrEmpty(rn)) activeSlugs.Add(rn);
            }

            var activeRepos = new List<Dictionary<string, object>>();
            foreach (var r in allRepoMap.Values)
            {
                string full = Str(r, "fullName", "");
                if (activeSlugs.Contains(full) || ParseUtc(Str(r, "pushedAt", "")) >= DateTime.UtcNow.AddDays(-30))
                    activeRepos.Add(r);
            }
            activeRepos.Sort(delegate(Dictionary<string, object> a, Dictionary<string, object> b)
            {
                return string.Compare(Str(b, "pushedAt", ""), Str(a, "pushedAt", ""), StringComparison.Ordinal);
            });
            myCommits.Sort(delegate(Dictionary<string, object> a, Dictionary<string, object> b)
            {
                return string.Compare(Str(b, "iso", ""), Str(a, "iso", ""), StringComparison.Ordinal);
            });
            if (myCommits.Count > 120) myCommits = myCommits.GetRange(0, 120);

            FinalizeCollections(activeRepos, myCommits, prList, calList,
                Math.Max(totalCommits, myCommits.Count), prList.Count, 0, 0, 0, todayCnt, result);
        }

        private static int FetchRepoAuthorCommits(
            string fullName, string branch, string author, string sinceUtcIso, string token, JavaScriptSerializer js,
            List<Dictionary<string, object>> dest)
        {
            int added = 0;
            try
            {
                string url = string.Format("https://api.github.com/repos/{0}/commits?author={1}&since={2}&per_page=30",
                    fullName, Uri.EscapeDataString(author), Uri.EscapeDataString(sinceUtcIso));
                IEnumerable items = HttpGetJson(url, token, js) as IEnumerable;
                if (items == null) return 0;
                foreach (object obj in items)
                {
                    Dictionary<string, object> c = obj as Dictionary<string, object>;
                    if (c == null) continue;
                    string fullSha = Str(c, "sha", "");
                    string shortSha = fullSha.Length >= 7 ? fullSha.Substring(0, 7) : fullSha;
                    Dictionary<string, object> commitObj = c.ContainsKey("commit") ? c["commit"] as Dictionary<string, object> : null;
                    Dictionary<string, object> authorObj = commitObj != null && commitObj.ContainsKey("author") ? commitObj["author"] as Dictionary<string, object> : null;
                    string msg = FirstLine(Str(commitObj, "message", ""));
                    string rawDate = Str(authorObj, "date", "");
                    DateTime dtLocal = ToLocalDt(rawDate);
                    dest.Add(new Dictionary<string, object>
                    {
                        { "repo", fullName },
                        { "branch", branch },
                        { "hash", shortSha },
                        { "message", msg },
                        { "date", dtLocal.ToString("yyyy-MM-dd") },
                        { "time", dtLocal.ToString("HH:mm") },
                        { "timestamp", dtLocal.ToString("yyyy-MM-dd HH:mm") },
                        { "iso", dtLocal.ToString("yyyy-MM-ddTHH:mm:ss") },
                        { "pushed", true },
                        { "htmlUrl", Str(c, "html_url", "https://github.com/" + fullName + "/commit/" + fullSha) },
                        { "source", "github" }
                    });
                    added++;
                }
            }
            catch { }
            return added;
        }

        private static Dictionary<string, object> NormalizeRepo(Dictionary<string, object> r, string myLogin)
        {
            Dictionary<string, object> ownerObj = r.ContainsKey("owner") ? r["owner"] as Dictionary<string, object> : null;
            string owner = Str(ownerObj, "login", myLogin);
            string ownerType = Str(ownerObj, "type", "User");
            bool isOrg = string.Equals(ownerType, "Organization", StringComparison.OrdinalIgnoreCase);
            bool isMine = string.Equals(owner, myLogin, StringComparison.OrdinalIgnoreCase);
            string rel = isMine ? "owner" : (isOrg ? "org" : "assigned");
            string pushedIso = Str(r, "pushed_at", Str(r, "updated_at", ""));

            return new Dictionary<string, object>
            {
                { "name", Str(r, "name", "") },
                { "fullName", Str(r, "full_name", "") },
                { "owner", owner },
                { "isPrivate", BoolVal(r, "private") },
                { "relation", rel },
                { "language", Str(r, "language", "") },
                { "openPrs", 0 },
                { "defaultBranch", Str(r, "default_branch", "main") },
                { "pushedAt", pushedIso },
                { "pushedLocal", string.IsNullOrEmpty(pushedIso) ? "" : ToLocalDt(pushedIso).ToString("yyyy-MM-dd HH:mm") },
                { "htmlUrl", Str(r, "html_url", "") },
                { "commitsYear", 0 },
                { "commits14d", 0 },
                { "prsYear", 0 }
            };
        }

        private static void MergeContributedRepos(
            Dictionary<string, object> col, string field, string metricKey,
            string myLogin, Dictionary<string, Dictionary<string, object>> repoMap, HashSet<string> contributedSlugs)
        {
            IEnumerable items = col.ContainsKey(field) ? col[field] as IEnumerable : null;
            if (items == null) return;
            foreach (object obj in items)
            {
                Dictionary<string, object> entry = obj as Dictionary<string, object>;
                if (entry == null) continue;
                Dictionary<string, object> repo = entry.ContainsKey("repository") ? entry["repository"] as Dictionary<string, object> : null;
                Dictionary<string, object> contrib = entry.ContainsKey("contributions") ? entry["contributions"] as Dictionary<string, object> : null;
                if (repo == null || contrib == null) continue;
                string full = Str(repo, "nameWithOwner", "");
                int count = IntVal(contrib, "totalCount");
                if (string.IsNullOrEmpty(full) || count <= 0) continue;
                contributedSlugs.Add(full);

                Dictionary<string, object> existing;
                if (!repoMap.TryGetValue(full, out existing))
                {
                    Dictionary<string, object> own = repo.ContainsKey("owner") ? repo["owner"] as Dictionary<string, object> : null;
                    Dictionary<string, object> pl = repo.ContainsKey("primaryLanguage") ? repo["primaryLanguage"] as Dictionary<string, object> : null;
                    string owner = Str(own, "login", full.Split('/')[0]);
                    string[] parts = full.Split('/');
                    existing = new Dictionary<string, object>
                    {
                        { "name", parts.Length > 1 ? parts[1] : full },
                        { "fullName", full },
                        { "owner", owner },
                        { "isPrivate", BoolVal(repo, "isPrivate") },
                        { "relation", string.Equals(owner, myLogin, StringComparison.OrdinalIgnoreCase) ? "owner" : "assigned" },
                        { "language", Str(pl, "name", "") },
                        { "openPrs", 0 },
                        { "defaultBranch", "main" },
                        { "pushedAt", DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ") },
                        { "pushedLocal", DateTime.Now.ToString("yyyy-MM-dd HH:mm") },
                        { "htmlUrl", Str(repo, "url", "https://github.com/" + full) },
                        { "commitsYear", 0 },
                        { "commits14d", 0 },
                        { "prsYear", 0 }
                    };
                    repoMap[full] = existing;
                }
                existing[metricKey] = count;
            }
        }

        private static List<Dictionary<string, object>> FetchPullRequests(string searchQ, string login, string token, JavaScriptSerializer js)
        {
            var prList = new List<Dictionary<string, object>>();
            try
            {
                string url = "https://api.github.com/search/issues?q=" + searchQ + "&sort=updated&order=desc&per_page=40";
                Dictionary<string, object> root = HttpGetJson(url, token, js) as Dictionary<string, object>;
                IEnumerable items = root != null && root.ContainsKey("items") ? root["items"] as IEnumerable : null;
                if (items == null) return prList;
                foreach (object o in items)
                {
                    Dictionary<string, object> it = o as Dictionary<string, object>;
                    if (it == null) continue;
                    string repoUrl = Str(it, "repository_url", "");
                    string repoSlug = "";
                    int idx = repoUrl.IndexOf("/repos/", StringComparison.OrdinalIgnoreCase);
                    if (idx >= 0) repoSlug = repoUrl.Substring(idx + 7);
                    Dictionary<string, object> prMeta = it.ContainsKey("pull_request") ? it["pull_request"] as Dictionary<string, object> : null;
                    string mergedAt = prMeta != null && prMeta.ContainsKey("merged_at") && prMeta["merged_at"] != null ? Convert.ToString(prMeta["merged_at"]) : "";
                    bool merged = !string.IsNullOrEmpty(mergedAt);
                    string state = merged ? "merged" : Str(it, "state", "open");
                    Dictionary<string, object> usr = it.ContainsKey("user") ? it["user"] as Dictionary<string, object> : null;
                    string author = Str(usr, "login", "");
                    string createdAt = Str(it, "created_at", "");
                    string updatedAt = Str(it, "updated_at", "");
                    string primaryTs = merged ? mergedAt : updatedAt;
                    bool isMine = string.Equals(author, login, StringComparison.OrdinalIgnoreCase);
                    bool needsYourReview = !isMine && string.Equals(state, "open", StringComparison.OrdinalIgnoreCase);
                    DateTime updDt = ParseUtc(updatedAt);
                    double ageHours = updDt != DateTime.MinValue ? Math.Max(0, (DateTime.UtcNow - updDt).TotalHours) : 0;
                    string attentionTag = merged ? "Merged"
                        : (BoolVal(it, "draft") ? "Draft"
                        : (needsYourReview ? "Needs Your Review"
                        : (state == "open" && ageHours >= 24 ? "Waiting Review (>24h)"
                        : (state == "open" ? "Open PR" : "Closed"))));

                    prList.Add(new Dictionary<string, object>
                    {
                        { "number", IntVal(it, "number") },
                        { "title", Str(it, "title", "") },
                        { "repo", repoSlug },
                        { "state", state },
                        { "draft", BoolVal(it, "draft") },
                        { "author", author },
                        { "isMine", isMine },
                        { "needsYourReview", needsYourReview },
                        { "ageHours", (int)Math.Round(ageHours) },
                        { "attentionTag", attentionTag },
                        { "createdLocal", string.IsNullOrEmpty(createdAt) ? "" : ToLocalDt(createdAt).ToString("yyyy-MM-dd HH:mm") },
                        { "timestampLocal", string.IsNullOrEmpty(primaryTs) ? "" : ToLocalDt(primaryTs).ToString("yyyy-MM-dd HH:mm") },
                        { "timeLabel", merged ? "Merged" : (state == "open" ? "Updated" : "Closed") },
                        { "updatedAt", updatedAt },
                        { "htmlUrl", Str(it, "html_url", "") }
                    });
                }
            }
            catch { }
            return prList;
        }

        private static void FinalizeCollections(
            List<Dictionary<string, object>> activeRepos,
            List<Dictionary<string, object>> myCommits,
            List<Dictionary<string, object>> prs,
            List<Dictionary<string, object>> calendar,
            int totalCommits, int totalPRs, int totalReviews, int totalIssues, int restrictedCount, int todayContributions,
            Dictionary<string, object> result)
        {
            int ghStreak = 0;
            for (int i = calendar.Count - 1; i >= 0; i--)
            {
                int c = IntVal(calendar[i], "count");
                if (c > 0) ghStreak++;
                else if (i == calendar.Count - 1) continue;
                else break;
            }

            result["repos"] = activeRepos;
            result["myCommits"] = myCommits;
            result["pullRequests"] = prs;
            result["calendar"] = calendar;
            result["stats"] = new Dictionary<string, object>
            {
                { "totalRepos", activeRepos.Count },
                { "commits14d", myCommits.Count },
                { "commits30d", myCommits.Count },
                { "totalCommitsYear", totalCommits },
                { "restrictedCommitsYear", restrictedCount },
                { "totalPRsYear", totalPRs },
                { "totalReviewsYear", totalReviews },
                { "totalIssuesYear", totalIssues },
                { "todayContributions", todayContributions },
                { "githubStreak", ghStreak },
                { "openPrsCount", prs.FindAll(delegate(Dictionary<string, object> p) { return Str(p, "state", "") == "open"; }).Count },
                { "mergedPrsCount", prs.FindAll(delegate(Dictionary<string, object> p) { return Str(p, "state", "") == "merged"; }).Count },
                { "reviewQueueCount", prs.FindAll(delegate(Dictionary<string, object> p) { object v; return p.TryGetValue("needsYourReview", out v) && v is bool && (bool)v; }).Count }
            };
        }

        private static Dictionary<string, object> BuildProfile(Dictionary<string, object> u, string fallbackLogin)
        {
            return new Dictionary<string, object>
            {
                { "login", Str(u, "login", fallbackLogin) },
                { "name", Str(u, "name", fallbackLogin) },
                { "avatarUrl", Str(u, "avatar_url", "") },
                { "bio", Str(u, "bio", "") },
                { "htmlUrl", Str(u, "html_url", "https://github.com/" + fallbackLogin) }
            };
        }

        private static object HttpGetJson(string url, string token, JavaScriptSerializer js)
        {
            using (WebClient wc = new WebClient())
            {
                wc.Encoding = Encoding.UTF8;
                wc.Headers.Add("User-Agent", "Upskill-Desktop/" + AppInfo.Version);
                wc.Headers.Add("Accept", "application/vnd.github+json");
                wc.Headers.Add("X-GitHub-Api-Version", "2022-11-28");
                if (!string.IsNullOrEmpty(token)) wc.Headers.Add("Authorization", "Bearer " + token);
                string raw = wc.DownloadString(url);
                return js.DeserializeObject(raw);
            }
        }

        private static Dictionary<string, object> HttpPostGraphQl(Dictionary<string, object> body, string token, JavaScriptSerializer js)
        {
            using (WebClient wc = new WebClient())
            {
                wc.Encoding = Encoding.UTF8;
                wc.Headers.Add("User-Agent", "Upskill-Desktop/" + AppInfo.Version);
                wc.Headers.Add("Content-Type", "application/json; charset=utf-8");
                wc.Headers.Add("Authorization", "Bearer " + token);
                string raw = wc.UploadString("https://api.github.com/graphql", "POST", js.Serialize(body));
                return js.Deserialize<Dictionary<string, object>>(raw);
            }
        }

        private static DateTime ParseUtc(string iso)
        {
            DateTime dt;
            if (DateTime.TryParse(iso ?? "", CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out dt))
                return dt.ToUniversalTime();
            return DateTime.MinValue;
        }

        private static DateTime ToLocalDt(string iso)
        {
            DateTime dt;
            if (DateTime.TryParse(iso ?? "", CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out dt))
                return dt.ToLocalTime();
            return DateTime.Now;
        }

        private static string FirstLine(string msg)
        {
            if (string.IsNullOrEmpty(msg)) return "";
            int idx = msg.IndexOfAny(new[] { '\r', '\n' });
            return idx >= 0 ? msg.Substring(0, idx).Trim() : msg.Trim();
        }

        private static string Str(Dictionary<string, object> d, string key, string defVal)
        {
            if (d == null || !d.ContainsKey(key) || d[key] == null) return defVal;
            return Convert.ToString(d[key]) ?? defVal;
        }

        private static int IntVal(Dictionary<string, object> d, string key)
        {
            if (d == null || !d.ContainsKey(key) || d[key] == null) return 0;
            try { return Convert.ToInt32(d[key]); } catch { return 0; }
        }

        private static bool BoolVal(Dictionary<string, object> d, string key)
        {
            if (d == null || !d.ContainsKey(key) || d[key] == null) return false;
            try { return Convert.ToBoolean(d[key]); } catch { return false; }
        }
    }
}
