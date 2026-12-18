using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace WorklogDesktop
{
    /// <summary>
    /// Privacy-hardened local Clipboard Vault (DPAPI encrypted) + reusable Snippet Templates.
    /// Auto-skips password managers, private browsing titles, GitHub PATs, AWS keys, JWTs & PEM keys.
    /// </summary>
    public sealed class ClipboardVaultService
    {
        private readonly StorageService _storage;
        private readonly object _lock = new object();
        private List<ClipboardEntry> _entries;
        private List<SnippetTemplate> _snippets;
        private int _skippedSecretsCount;
        private bool _dirty;

        private static readonly Regex[] SecretPatterns = new[]
        {
            new Regex(@"gh[pousr]_[A-Za-z0-9_]{20,}", RegexOptions.Compiled),
            new Regex(@"github_pat_[A-Za-z0-9_]{20,}", RegexOptions.Compiled),
            new Regex(@"\bAKIA[0-9A-Z]{16}\b", RegexOptions.Compiled),
            new Regex(@"eyJ[A-Za-z0-9_-]{10,}\.eyJ[A-Za-z0-9_-]{10,}\.[A-Za-z0-9_-]{8,}", RegexOptions.Compiled),
            new Regex(@"-----BEGIN\s+[A-Z0-9 ]*PRIVATE KEY-----", RegexOptions.Compiled),
            new Regex(@"(?:Bearer|Basic)\s+[A-Za-z0-9\-._~+/=]{24,}", RegexOptions.IgnoreCase | RegexOptions.Compiled),
            new Regex(@"sk-[A-Za-z0-9]{24,}", RegexOptions.Compiled)
        };

        private static readonly HashSet<string> BlockedSources = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "1Password", "Bitwarden", "KeePass", "KeePassXC", "LastPass", "Dashlane", "CredentialUIBroker"
        };

        public ClipboardVaultService(StorageService storage)
        {
            _storage = storage;
            _entries = _storage.LoadClipboardEncrypted();
            _snippets = _storage.LoadSnippets();
            EnsureDefaultSnippets();
        }

        private void EnsureDefaultSnippets()
        {
            if (_snippets.Count > 0) return;
            string now = DateTime.Now.ToString("yyyy-MM-dd HH:mm");
            _snippets.Add(new SnippetTemplate
            {
                id = "snp-git-undo",
                title = "Git Soft Undo Last Commit",
                folder = "Git",
                body = "git reset --soft HEAD~1",
                updatedAt = now
            });
            _snippets.Add(new SnippetTemplate
            {
                id = "snp-standup",
                title = "Daily Standup Header",
                folder = "Standup",
                body = "**Daily Update ({{date}} · {{repo}} @ {{branch}})**\n{{standup}}",
                updatedAt = now
            });
            _snippets.Add(new SnippetTemplate
            {
                id = "snp-til",
                title = "TIL / Postmortem Quick Note",
                folder = "Docs",
                body = "#til {{date}}\nProblem: \nRoot cause: \nFix: ",
                updatedAt = now
            });
            _storage.SaveSnippets(_snippets);
        }

        public bool TryCaptureText(string text, string sourceApp, string windowTitle, AppConfig cfg)
        {
            if (cfg == null || !cfg.enableClipboardVault) return false;
            if (string.IsNullOrWhiteSpace(text)) return false;
            string trimmed = text.Trim();
            if (trimmed.Length < 2 || trimmed.Length > 65536) return false;

            // Stage 1: Blocked apps & private browsing windows
            if (!string.IsNullOrEmpty(sourceApp) && BlockedSources.Contains(sourceApp))
            {
                lock (_lock) { _skippedSecretsCount++; }
                return false;
            }
            string lowTitle = (windowTitle ?? "").ToLowerInvariant();
            if (lowTitle.Contains("inprivate") || lowTitle.Contains("incognito") ||
                lowTitle.Contains("1password") || lowTitle.Contains("bitwarden") ||
                lowTitle.Contains("keepass") || lowTitle.Contains("password"))
            {
                lock (_lock) { _skippedSecretsCount++; }
                return false;
            }

            // Stage 2: Secret & token patterns
            foreach (Regex rx in SecretPatterns)
            {
                if (rx.IsMatch(trimmed))
                {
                    lock (_lock) { _skippedSecretsCount++; }
                    return false;
                }
            }

            string hash = ComputeSha256(trimmed);
            string kind = ClassifyText(trimmed);
            string nowIso = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
            int maxItems = Math.Max(50, Math.Min(1000, cfg.clipboardMaxItems > 0 ? cfg.clipboardMaxItems : 500));

            lock (_lock)
            {
                for (int i = 0; i < _entries.Count; i++)
                {
                    if (string.Equals(_entries[i].hash, hash, StringComparison.Ordinal))
                    {
                        ClipboardEntry existing = _entries[i];
                        existing.lastCopiedAt = nowIso;
                        existing.copyCount = Math.Max(1, existing.copyCount) + 1;
                        if (!string.IsNullOrEmpty(sourceApp)) existing.sourceApp = sourceApp;
                        _entries.RemoveAt(i);
                        _entries.Insert(0, existing);
                        _dirty = true;
                        return true;
                    }
                }

                _entries.Insert(0, new ClipboardEntry
                {
                    id = "clp-" + Guid.NewGuid().ToString("N").Substring(0, 8),
                    hash = hash,
                    text = trimmed,
                    kind = kind,
                    sourceApp = sourceApp ?? "",
                    pinned = false,
                    copyCount = 1,
                    firstCopiedAt = nowIso,
                    lastCopiedAt = nowIso
                });

                TrimToLimitLocked(maxItems);
                _dirty = true;
            }
            return true;
        }

        public void PruneAndSaveIfDirty(int retentionDays)
        {
            lock (_lock)
            {
                int days = Math.Max(1, retentionDays > 0 ? retentionDays : 14);
                string cutoff = DateTime.Now.AddDays(-days).ToString("yyyy-MM-dd HH:mm:ss");
                int before = _entries.Count;
                _entries.RemoveAll(delegate(ClipboardEntry e)
                {
                    return !e.pinned && string.Compare(e.lastCopiedAt ?? "", cutoff, StringComparison.Ordinal) < 0;
                });
                if (_dirty || _entries.Count != before)
                {
                    _storage.SaveClipboardEncrypted(_entries);
                    _dirty = false;
                }
            }
        }

        public void FlushNow()
        {
            lock (_lock)
            {
                if (_dirty)
                {
                    _storage.SaveClipboardEncrypted(_entries);
                    _dirty = false;
                }
            }
        }

        public Dictionary<string, object> GetPayload()
        {
            lock (_lock)
            {
                return new Dictionary<string, object>
                {
                    { "entries", new List<ClipboardEntry>(_entries) },
                    { "snippets", new List<SnippetTemplate>(_snippets) },
                    { "skippedSecrets", _skippedSecretsCount }
                };
            }
        }

        public void TogglePin(string id, bool pinned)
        {
            lock (_lock)
            {
                foreach (ClipboardEntry e in _entries)
                    if (string.Equals(e.id, id, StringComparison.Ordinal)) { e.pinned = pinned; break; }
                _storage.SaveClipboardEncrypted(_entries);
                _dirty = false;
            }
        }

        public void DeleteEntry(string id)
        {
            lock (_lock)
            {
                _entries.RemoveAll(delegate(ClipboardEntry e) { return string.Equals(e.id, id, StringComparison.Ordinal); });
                _storage.SaveClipboardEncrypted(_entries);
                _dirty = false;
            }
        }

        public void ClearUnpinned()
        {
            lock (_lock)
            {
                _entries.RemoveAll(delegate(ClipboardEntry e) { return !e.pinned; });
                _storage.SaveClipboardEncrypted(_entries);
                _dirty = false;
            }
        }

        public SnippetTemplate SaveSnippet(string id, string title, string folder, string body)
        {
            lock (_lock)
            {
                SnippetTemplate sn = null;
                if (!string.IsNullOrEmpty(id))
                    foreach (SnippetTemplate s in _snippets) if (s.id == id) { sn = s; break; }

                string now = DateTime.Now.ToString("yyyy-MM-dd HH:mm");
                if (sn == null)
                {
                    sn = new SnippetTemplate
                    {
                        id = "snp-" + Guid.NewGuid().ToString("N").Substring(0, 8),
                        title = string.IsNullOrWhiteSpace(title) ? "Untitled Snippet" : title.Trim(),
                        folder = string.IsNullOrWhiteSpace(folder) ? "General" : folder.Trim(),
                        body = body ?? "",
                        updatedAt = now
                    };
                    _snippets.Insert(0, sn);
                }
                else
                {
                    if (title != null) sn.title = title.Trim();
                    if (folder != null) sn.folder = folder.Trim();
                    if (body != null) sn.body = body;
                    sn.updatedAt = now;
                }
                _storage.SaveSnippets(_snippets);
                return sn;
            }
        }

        public void DeleteSnippet(string id)
        {
            lock (_lock)
            {
                _snippets.RemoveAll(delegate(SnippetTemplate s) { return s.id == id; });
                _storage.SaveSnippets(_snippets);
            }
        }

        public static string ExpandTemplateVariables(string body, string repo, string branch, string standup)
        {
            string s = body ?? "";
            s = s.Replace("{{date}}", DateTime.Now.ToString("yyyy-MM-dd"));
            s = s.Replace("{{time}}", DateTime.Now.ToString("HH:mm"));
            s = s.Replace("{{repo}}", string.IsNullOrEmpty(repo) ? "workspace" : repo);
            s = s.Replace("{{branch}}", string.IsNullOrEmpty(branch) ? "main" : branch);
            s = s.Replace("{{standup}}", standup ?? "");
            return s;
        }

        private void TrimToLimitLocked(int maxItems)
        {
            while (_entries.Count > maxItems)
            {
                int removeIdx = -1;
                for (int i = _entries.Count - 1; i >= 0; i--)
                {
                    if (!_entries[i].pinned) { removeIdx = i; break; }
                }
                if (removeIdx < 0) break;
                _entries.RemoveAt(removeIdx);
            }
        }

        public static string ClassifyText(string s)
        {
            string t = (s ?? "").Trim();
            if (t.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || t.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                return "URL";
            if ((t.StartsWith("{") && t.EndsWith("}")) || (t.StartsWith("[") && t.EndsWith("]")))
                return "JSON";
            if (Regex.IsMatch(t, @"^(?:git\s+|gh\s+)", RegexOptions.IgnoreCase))
                return "Git";
            if (Regex.IsMatch(t, @"^(?:SELECT|INSERT\s+INTO|UPDATE\s+|DELETE\s+FROM|ALTER\s+TABLE|CREATE\s+TABLE)\b", RegexOptions.IgnoreCase))
                return "SQL";
            if (Regex.IsMatch(t, @"^(?:docker|kubectl|pnpm|npm|yarn|cd\s|Set-Location|Select-String|Get-|curl\s|powershell|pwsh)\b", RegexOptions.IgnoreCase))
                return "Shell";
            if (t.Contains("Exception") || t.Contains("public class") || t.Contains("function ") || t.Contains("const ") || t.Contains("import "))
                return "Code";
            return "Text";
        }

        private static string ComputeSha256(string s)
        {
            using (SHA256 sha = SHA256.Create())
            {
                byte[] bytes = sha.ComputeHash(Encoding.UTF8.GetBytes(s));
                StringBuilder sb = new StringBuilder(bytes.Length * 2);
                foreach (byte b in bytes) sb.Append(b.ToString("x2"));
                return sb.ToString();
            }
        }
    }
}
