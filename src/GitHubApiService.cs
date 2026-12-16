using System;
using System.Collections;
using System.Collections.Generic;
using System.Net;
using System.Text;
using System.Web.Script.Serialization;

namespace WorklogDesktop
{
    /// <summary>
    /// Syncs GitHub profile, owned/collaborator/assigned/org repositories (public + private),
    /// 365-day GraphQL contributions, pull requests, and workflow runs for the configured user.
    /// </summary>
    public static class GitHubApiService
    {
        public static Dictionary<string, object> FetchAll(string username, string token)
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

            if (!result.ContainsKey("repos")) result["repos"] = new List<Dictionary<string, object>>();
            if (!result.ContainsKey("pullRequests")) result["pullRequests"] = new List<Dictionary<string, object>>();
            if (!result.ContainsKey("actionsRuns")) result["actionsRuns"] = new List<Dictionary<string, object>>();
            if (!result.ContainsKey("calendar")) result["calendar"] = new List<Dictionary<string, object>>();
            if (!result.ContainsKey("orgs")) result["orgs"] = new List<string>();
            if (!result.ContainsKey("stats")) result["stats"] = new Dictionary<string, object>();
            return result;
        }

        private static void PopulateAuthenticated(string fallbackUser, string token, JavaScriptSerializer js, Dictionary<string, object> result)
        {
            Dictionary<string, object> userObj = HttpGetJson("https://api.github.com/user", token, js) as Dictionary<string, object>;
            string login = Str(userObj, "login", fallbackUser);
            result["username"] = login;
            result["profile"] = BuildProfile(userObj, login);

            // Paginate all accessible repos: owned, collaborator/assigned, and any organization member
            var repoMap = new Dictionary<string, Dictionary<string, object>>(StringComparer.OrdinalIgnoreCase);
            var orgSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int page = 1; page <= 3; page++)
            {
                string url = "https://api.github.com/user/repos?affiliation=owner,collaborator,organization_member&sort=updated&per_page=100&page=" + page;
                IEnumerable list = HttpGetJson(url, token, js) as IEnumerable;
                if (list == null) break;
                int count = 0;
                foreach (object item in list)
                {
                    Dictionary<string, object> r = item as Dictionary<string, object>;
                    if (r == null) continue;
                    count++;
                    var clean = NormalizeRepo(r, login, orgSet);
                    string full = Str(clean, "fullName", "");
                    if (!string.IsNullOrEmpty(full)) repoMap[full] = clean;
                }
                if (count < 100) break;
            }

            // GraphQL contribution calendar + any external/assigned repo contributions
            var calendarList = new List<Dictionary<string, object>>();
            int totalCommits = 0, totalPRs = 0, totalReviews = 0, totalIssues = 0, restrictedCount = 0;
            int todayContributions = 0;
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

                    MergeContributedRepos(col, "commitContributionsByRepository", "commitsYear", login, orgSet, repoMap);
                    MergeContributedRepos(col, "pullRequestContributionsByRepository", "prsYear", login, orgSet, repoMap);
                }
            }
            catch { }

            // Fetch PRs involving user (authored, assigned, review-requested, public + private)
            var prList = FetchPullRequests("is:pr+involves:" + Uri.EscapeDataString(login) + "+archived:false", token, js);

            // Mark open PR count on repos
            foreach (var pr in prList)
            {
                if (Str(pr, "state", "") == "open")
                {
                    string rn = Str(pr, "repo", "");
                    if (repoMap.ContainsKey(rn)) repoMap[rn]["openPrs"] = IntVal(repoMap[rn], "openPrs") + 1;
                }
            }

            // Sort repos by pushedAt desc
            var reposSorted = new List<Dictionary<string, object>>(repoMap.Values);
            reposSorted.Sort(delegate(Dictionary<string, object> a, Dictionary<string, object> b)
            {
                return string.Compare(Str(b, "pushedAt", ""), Str(a, "pushedAt", ""), StringComparison.Ordinal);
            });

            // Fetch latest workflow runs across top 6 recently pushed repos
            var actionsRuns = FetchActionsRuns(reposSorted, token, js);

            FinalizeCollections(reposSorted, prList, actionsRuns, calendarList, orgSet, login,
                totalCommits, totalPRs, totalReviews, totalIssues, restrictedCount, todayContributions, result);
        }

        private static void PopulatePublicOnly(string username, JavaScriptSerializer js, Dictionary<string, object> result)
        {
            Dictionary<string, object> userObj = HttpGetJson("https://api.github.com/users/" + Uri.EscapeDataString(username), "", js) as Dictionary<string, object>;
            string login = Str(userObj, "login", username);
            result["username"] = login;
            result["profile"] = BuildProfile(userObj, login);

            var repoMap = new Dictionary<string, Dictionary<string, object>>(StringComparer.OrdinalIgnoreCase);
            var orgSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            IEnumerable list = HttpGetJson("https://api.github.com/users/" + Uri.EscapeDataString(login) + "/repos?type=all&sort=updated&per_page=100", "", js) as IEnumerable;
            if (list != null)
            {
                foreach (object item in list)
                {
                    Dictionary<string, object> r = item as Dictionary<string, object>;
                    if (r == null) continue;
                    var clean = NormalizeRepo(r, login, orgSet);
                    string full = Str(clean, "fullName", "");
                    if (!string.IsNullOrEmpty(full)) repoMap[full] = clean;
                }
            }

            // Recent public events -> synthesize recent day activity + surface external repos contributed to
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
                    string datePart = created.Length >= 10 ? created.Substring(0, 10) : "";
                    string evType = Str(ev, "type", "");
                    Dictionary<string, object> repoRef = ev.ContainsKey("repo") ? ev["repo"] as Dictionary<string, object> : null;
                    string rFull = Str(repoRef, "name", "");

                    int delta = 1;
                    if (evType == "PushEvent")
                    {
                        Dictionary<string, object> pl = ev.ContainsKey("payload") ? ev["payload"] as Dictionary<string, object> : null;
                        int sz = pl != null ? IntVal(pl, "size") : 1;
                        delta = Math.Max(1, sz);
                        totalCommits += delta;
                    }
                    if (!string.IsNullOrEmpty(datePart))
                    {
                        dayCounts[datePart] = (dayCounts.ContainsKey(datePart) ? dayCounts[datePart] : 0) + delta;
                    }
                    if (!string.IsNullOrEmpty(rFull) && !repoMap.ContainsKey(rFull))
                    {
                        string[] parts = rFull.Split('/');
                        string owner = parts.Length > 0 ? parts[0] : login;
                        if (!string.Equals(owner, login, StringComparison.OrdinalIgnoreCase)) orgSet.Add(owner);
                        repoMap[rFull] = new Dictionary<string, object>
                        {
                            { "name", parts.Length > 1 ? parts[1] : rFull },
                            { "fullName", rFull },
                            { "owner", owner },
                            { "isPrivate", false },
                            { "relation", "external" },
                            { "language", "" },
                            { "stars", 0 },
                            { "openIssues", 0 },
                            { "openPrs", 0 },
                            { "defaultBranch", "main" },
                            { "pushedAt", created },
                            { "htmlUrl", "https://github.com/" + rFull },
                            { "commitsYear", delta },
                            { "prsYear", 0 },
                            { "ciStatus", "" }
                        };
                    }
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

            var prList = FetchPullRequests("is:pr+involves:" + Uri.EscapeDataString(login) + "+is:public", "", js);
            var reposSorted = new List<Dictionary<string, object>>(repoMap.Values);
            reposSorted.Sort(delegate(Dictionary<string, object> a, Dictionary<string, object> b)
            {
                return string.Compare(Str(b, "pushedAt", ""), Str(a, "pushedAt", ""), StringComparison.Ordinal);
            });

            FinalizeCollections(reposSorted, prList, new List<Dictionary<string, object>>(), calList, orgSet, login,
                totalCommits, prList.Count, 0, 0, 0, todayCnt, result);
        }

        private static Dictionary<string, object> NormalizeRepo(Dictionary<string, object> r, string myLogin, HashSet<string> orgSet)
        {
            Dictionary<string, object> ownerObj = r.ContainsKey("owner") ? r["owner"] as Dictionary<string, object> : null;
            string owner = Str(ownerObj, "login", myLogin);
            string ownerType = Str(ownerObj, "type", "User");
            bool isOrg = string.Equals(ownerType, "Organization", StringComparison.OrdinalIgnoreCase);
            if (!string.Equals(owner, myLogin, StringComparison.OrdinalIgnoreCase)) orgSet.Add(owner);

            bool isMine = string.Equals(owner, myLogin, StringComparison.OrdinalIgnoreCase);
            string rel = isMine ? "owner" : (isOrg ? "org" : "assigned");

            return new Dictionary<string, object>
            {
                { "name", Str(r, "name", "") },
                { "fullName", Str(r, "full_name", "") },
                { "owner", owner },
                { "isPrivate", BoolVal(r, "private") },
                { "isFork", BoolVal(r, "fork") },
                { "relation", rel },
                { "description", Str(r, "description", "") },
                { "language", Str(r, "language", "") },
                { "stars", IntVal(r, "stargazers_count") },
                { "openIssues", IntVal(r, "open_issues_count") },
                { "openPrs", 0 },
                { "defaultBranch", Str(r, "default_branch", "main") },
                { "pushedAt", Str(r, "pushed_at", Str(r, "updated_at", "")) },
                { "htmlUrl", Str(r, "html_url", "") },
                { "commitsYear", 0 },
                { "prsYear", 0 },
                { "ciStatus", "" }
            };
        }

        private static void MergeContributedRepos(
            Dictionary<string, object> col, string field, string metricKey,
            string myLogin, HashSet<string> orgSet, Dictionary<string, Dictionary<string, object>> repoMap)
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

                Dictionary<string, object> existing;
                if (!repoMap.TryGetValue(full, out existing))
                {
                    Dictionary<string, object> own = repo.ContainsKey("owner") ? repo["owner"] as Dictionary<string, object> : null;
                    Dictionary<string, object> pl = repo.ContainsKey("primaryLanguage") ? repo["primaryLanguage"] as Dictionary<string, object> : null;
                    string owner = Str(own, "login", full.Split('/')[0]);
                    if (!string.Equals(owner, myLogin, StringComparison.OrdinalIgnoreCase)) orgSet.Add(owner);
                    string[] parts = full.Split('/');
                    existing = new Dictionary<string, object>
                    {
                        { "name", parts.Length > 1 ? parts[1] : full },
                        { "fullName", full },
                        { "owner", owner },
                        { "isPrivate", BoolVal(repo, "isPrivate") },
                        { "isFork", false },
                        { "relation", string.Equals(owner, myLogin, StringComparison.OrdinalIgnoreCase) ? "owner" : "assigned" },
                        { "description", "" },
                        { "language", Str(pl, "name", "") },
                        { "stars", 0 },
                        { "openIssues", 0 },
                        { "openPrs", 0 },
                        { "defaultBranch", "main" },
                        { "pushedAt", DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ") },
                        { "htmlUrl", Str(repo, "url", "https://github.com/" + full) },
                        { "commitsYear", 0 },
                        { "prsYear", 0 },
                        { "ciStatus", "" }
                    };
                    repoMap[full] = existing;
                }
                existing[metricKey] = count;
            }
        }

        private static List<Dictionary<string, object>> FetchPullRequests(string searchQ, string token, JavaScriptSerializer js)
        {
            var prList = new List<Dictionary<string, object>>();
            try
            {
                string url = "https://api.github.com/search/issues?q=" + searchQ + "&sort=updated&order=desc&per_page=25";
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
                    bool merged = prMeta != null && prMeta.ContainsKey("merged_at") && prMeta["merged_at"] != null;
                    string state = merged ? "merged" : Str(it, "state", "open");
                    Dictionary<string, object> usr = it.ContainsKey("user") ? it["user"] as Dictionary<string, object> : null;
                    prList.Add(new Dictionary<string, object>
                    {
                        { "number", IntVal(it, "number") },
                        { "title", Str(it, "title", "") },
                        { "repo", repoSlug },
                        { "state", state },
                        { "draft", BoolVal(it, "draft") },
                        { "author", Str(usr, "login", "") },
                        { "updatedAt", Str(it, "updated_at", "") },
                        { "htmlUrl", Str(it, "html_url", "") }
                    });
                }
            }
            catch { }
            return prList;
        }

        private static List<Dictionary<string, object>> FetchActionsRuns(List<Dictionary<string, object>> reposSorted, string token, JavaScriptSerializer js)
        {
            var runs = new List<Dictionary<string, object>>();
            int checkedCount = 0;
            foreach (var repo in reposSorted)
            {
                if (checkedCount >= 6) break;
                string full = Str(repo, "fullName", "");
                if (string.IsNullOrEmpty(full)) continue;
                checkedCount++;
                try
                {
                    Dictionary<string, object> root = HttpGetJson("https://api.github.com/repos/" + full + "/actions/runs?per_page=2", token, js) as Dictionary<string, object>;
                    IEnumerable wfRuns = root != null && root.ContainsKey("workflow_runs") ? root["workflow_runs"] as IEnumerable : null;
                    if (wfRuns == null) continue;
                    string firstConclusion = "";
                    foreach (object rObj in wfRuns)
                    {
                        Dictionary<string, object> r = rObj as Dictionary<string, object>;
                        if (r == null) continue;
                        string status = Str(r, "status", "");
                        string conc = Str(r, "conclusion", "");
                        string eff = string.IsNullOrEmpty(conc) ? status : conc;
                        if (string.IsNullOrEmpty(firstConclusion)) firstConclusion = eff;
                        runs.Add(new Dictionary<string, object>
                        {
                            { "repo", full },
                            { "name", Str(r, "name", "Workflow") },
                            { "branch", Str(r, "head_branch", "") },
                            { "status", status },
                            { "conclusion", eff },
                            { "updatedAt", Str(r, "updated_at", "") },
                            { "htmlUrl", Str(r, "html_url", "") }
                        });
                    }
                    if (!string.IsNullOrEmpty(firstConclusion)) repo["ciStatus"] = firstConclusion;
                }
                catch { }
            }
            return runs;
        }

        private static void FinalizeCollections(
            List<Dictionary<string, object>> repos,
            List<Dictionary<string, object>> prs,
            List<Dictionary<string, object>> runs,
            List<Dictionary<string, object>> calendar,
            HashSet<string> orgSet,
            string login,
            int totalCommits, int totalPRs, int totalReviews, int totalIssues, int restrictedCount, int todayContributions,
            Dictionary<string, object> result)
        {
            int privateCount = 0, publicCount = 0, assignedCount = 0;
            foreach (var r in repos)
            {
                if (BoolVal(r, "isPrivate")) privateCount++; else publicCount++;
                if (Str(r, "relation", "owner") != "owner") assignedCount++;
            }

            // Compute GitHub streak from calendar (trailing consecutive days > 0, allowing today 0 if yesterday > 0)
            int ghStreak = 0;
            for (int i = calendar.Count - 1; i >= 0; i--)
            {
                int c = IntVal(calendar[i], "count");
                if (c > 0) ghStreak++;
                else if (i == calendar.Count - 1) continue;
                else break;
            }

            var orgs = new List<string>(orgSet);
            orgs.Sort(StringComparer.OrdinalIgnoreCase);

            result["repos"] = repos;
            result["pullRequests"] = prs;
            result["actionsRuns"] = runs;
            result["calendar"] = calendar;
            result["orgs"] = orgs;
            result["stats"] = new Dictionary<string, object>
            {
                { "totalRepos", repos.Count },
                { "publicRepos", publicCount },
                { "privateRepos", privateCount },
                { "assignedOrOrgRepos", assignedCount },
                { "totalCommitsYear", totalCommits },
                { "restrictedCommitsYear", restrictedCount },
                { "totalPRsYear", totalPRs },
                { "totalReviewsYear", totalReviews },
                { "totalIssuesYear", totalIssues },
                { "todayContributions", todayContributions },
                { "githubStreak", ghStreak },
                { "openPrsCount", prs.FindAll(delegate(Dictionary<string, object> p) { return Str(p, "state", "") == "open"; }).Count }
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
                { "htmlUrl", Str(u, "html_url", "https://github.com/" + fallbackLogin) },
                { "followers", IntVal(u, "followers") }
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
