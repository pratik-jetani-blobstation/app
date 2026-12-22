using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace WorklogDesktop
{
    /// <summary>
    /// 100% Free, Zero-Input Live Dev Environment Radar:
    /// - Active localhost TCP listening dev servers (with owner process & 1-click open)
    /// - System CPU / RAM / Battery health + top memory process
    /// - Safe 1-click local repo launchers (Cursor / VS Code / Terminal / Explorer)
    /// </summary>
    public sealed class DevRadarService
    {
        private readonly object _lock = new object();
        private ulong _prevIdle;
        private ulong _prevKernel;
        private ulong _prevUser;
        private int _lastCpuPct;
        private DateTime _lastScanUtc = DateTime.MinValue;
        private Dictionary<string, object> _cached = new Dictionary<string, object>();

        private const int AF_INET = 2;
        private const int TCP_TABLE_OWNER_PID_LISTENER = 3;

        [StructLayout(LayoutKind.Sequential)]
        private struct MIB_TCPROW_OWNER_PID
        {
            public uint state;
            public uint localAddr;
            public uint localPort;
            public uint remoteAddr;
            public uint remotePort;
            public uint owningPid;
        }

        private static readonly HashSet<int> CommonDevPorts = new HashSet<int>
        {
            80, 443, 1433, 3000, 3001, 3306, 4000, 4200, 4321, 5000, 5001, 5173, 5174, 5432,
            5500, 6379, 7000, 7100, 8000, 8008, 8080, 8081, 8443, 8888, 9000, 9222, 11434, 27017, 48210
        };

        private static readonly HashSet<string> DevProcHints = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "node", "bun", "deno", "python", "python3", "uvicorn", "dotnet", "java", "go",
            "ruby", "php", "nginx", "httpd", "caddy", "vite", "next", "postgres", "mysqld",
            "redis-server", "mongod", "docker", "com.docker.backend", "WorklogDesktop", "ollama", "iisexpress"
        };

        private static readonly HashSet<int> NonHttpPorts = new HashSet<int>
        {
            1433, 3306, 5432, 6379, 27017
        };

        public Dictionary<string, object> GetSnapshot(bool forceRefresh)
        {
            lock (_lock)
            {
                if (!forceRefresh && _cached.Count > 0 && (DateTime.UtcNow - _lastScanUtc).TotalSeconds < 6)
                    return _cached;
            }

            int cpuPct = ReadCpuPercent();
            int ramPct = 0;
            double ramUsedGb = 0, ramTotalGb = 0;
            try
            {
                var mem = new NativeWin32.MEMORYSTATUSEX();
                mem.dwLength = (uint)Marshal.SizeOf(typeof(NativeWin32.MEMORYSTATUSEX));
                if (NativeWin32.GlobalMemoryStatusEx(ref mem))
                {
                    ramPct = (int)mem.dwMemoryLoad;
                    ramTotalGb = Math.Round(mem.ullTotalPhys / 1073741824.0, 1);
                    ramUsedGb = Math.Round((mem.ullTotalPhys - mem.ullAvailPhys) / 1073741824.0, 1);
                }
            }
            catch { }

            int batteryPct = -1;
            bool onAc = true;
            try
            {
                PowerStatus ps = SystemInformation.PowerStatus;
                if (ps != null && ps.BatteryLifePercent >= 0f && ps.BatteryLifePercent <= 1f && ps.BatteryChargeStatus != BatteryChargeStatus.NoSystemBattery)
                {
                    batteryPct = (int)Math.Round(ps.BatteryLifePercent * 100f);
                    onAc = ps.PowerLineStatus == PowerLineStatus.Online;
                }
            }
            catch { }

            string topMemApp = "";
            int topMemMb = 0;
            try
            {
                var grouped = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
                foreach (Process p in Process.GetProcesses())
                {
                    try
                    {
                        string nm = p.ProcessName;
                        if (string.IsNullOrEmpty(nm) || nm == "Idle" || nm == "Memory Compression") continue;
                        long ws = p.WorkingSet64;
                        grouped[nm] = (grouped.ContainsKey(nm) ? grouped[nm] : 0) + ws;
                    }
                    catch { }
                    finally { try { p.Dispose(); } catch { } }
                }
                foreach (var kv in grouped)
                {
                    int mb = (int)(kv.Value / (1024 * 1024));
                    if (mb > topMemMb) { topMemMb = mb; topMemApp = kv.Key; }
                }
            }
            catch { }

            List<Dictionary<string, object>> ports = ScanLocalListeningPorts();

            var snap = new Dictionary<string, object>
            {
                { "cpuPct", cpuPct },
                { "ramPct", ramPct },
                { "ramUsedGb", ramUsedGb },
                { "ramTotalGb", ramTotalGb },
                { "batteryPct", batteryPct },
                { "onAc", onAc },
                { "topMemApp", topMemApp },
                { "topMemMb", topMemMb },
                { "ports", ports },
                { "scannedAt", DateTime.Now.ToString("HH:mm:ss") }
            };

            lock (_lock)
            {
                _cached = snap;
                _lastScanUtc = DateTime.UtcNow;
            }
            return snap;
        }

        private int ReadCpuPercent()
        {
            try
            {
                NativeWin32.FILETIME idleFt, kernelFt, userFt;
                if (!NativeWin32.GetSystemTimes(out idleFt, out kernelFt, out userFt)) return _lastCpuPct;
                ulong idle = idleFt.ToUInt64();
                ulong kernel = kernelFt.ToUInt64();
                ulong user = userFt.ToUInt64();
                lock (_lock)
                {
                    if (_prevKernel == 0 && _prevUser == 0)
                    {
                        _prevIdle = idle; _prevKernel = kernel; _prevUser = user;
                        return _lastCpuPct;
                    }
                    ulong dIdle = idle >= _prevIdle ? idle - _prevIdle : 0;
                    ulong dKernel = kernel >= _prevKernel ? kernel - _prevKernel : 0;
                    ulong dUser = user >= _prevUser ? user - _prevUser : 0;
                    ulong total = dKernel + dUser;
                    _prevIdle = idle; _prevKernel = kernel; _prevUser = user;
                    if (total > 0)
                    {
                        double busy = (double)(total > dIdle ? total - dIdle : 0) / total;
                        _lastCpuPct = Math.Max(0, Math.Min(100, (int)Math.Round(busy * 100.0)));
                    }
                    return _lastCpuPct;
                }
            }
            catch { return _lastCpuPct; }
        }

        private static List<Dictionary<string, object>> ScanLocalListeningPorts()
        {
            var results = new List<Dictionary<string, object>>();
            var seenPorts = new HashSet<int>();
            IntPtr buffer = IntPtr.Zero;
            try
            {
                int size = 0;
                NativeWin32.GetExtendedTcpTable(IntPtr.Zero, ref size, true, AF_INET, TCP_TABLE_OWNER_PID_LISTENER, 0);
                if (size <= 0) return results;
                buffer = Marshal.AllocHGlobal(size);
                uint ret = NativeWin32.GetExtendedTcpTable(buffer, ref size, true, AF_INET, TCP_TABLE_OWNER_PID_LISTENER, 0);
                if (ret != 0) return results;

                int rowCount = Marshal.ReadInt32(buffer);
                IntPtr rowPtr = IntPtr.Add(buffer, 4);
                int rowSize = Marshal.SizeOf(typeof(MIB_TCPROW_OWNER_PID));

                for (int i = 0; i < rowCount; i++)
                {
                    MIB_TCPROW_OWNER_PID row = (MIB_TCPROW_OWNER_PID)Marshal.PtrToStructure(rowPtr, typeof(MIB_TCPROW_OWNER_PID));
                    rowPtr = IntPtr.Add(rowPtr, rowSize);

                    int port = ((int)(row.localPort & 0xFF) << 8) | (int)((row.localPort >> 8) & 0xFF);
                    if (port <= 0 || port >= 65535 || seenPorts.Contains(port)) continue;

                    // Ignore Windows high ephemeral noise ports unless explicitly owned by a dev runtime
                    bool isLoopback = row.localAddr == 0x0100007F; // 127.0.0.1 in network byte order
                    bool isAny = row.localAddr == 0;
                    if (!isLoopback && !isAny) continue;

                    string procName = "";
                    try
                    {
                        using (Process p = Process.GetProcessById((int)row.owningPid))
                            procName = p.ProcessName;
                    }
                    catch { continue; }

                    if (string.IsNullOrEmpty(procName) ||
                        string.Equals(procName, "System", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(procName, "svchost", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(procName, "lsass", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(procName, "services", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(procName, "wininit", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(procName, "spoolsv", StringComparison.OrdinalIgnoreCase))
                        continue;

                    bool keep = CommonDevPorts.Contains(port) || DevProcHints.Contains(procName);
                    if (!keep) continue;

                    seenPorts.Add(port);
                    bool isHttp = !NonHttpPorts.Contains(port) && port != 443;
                    string label = port == 48210 ? "Upskill Local"
                        : (port == 11434 ? "Ollama API"
                        : (port == 5173 || port == 5174 ? "Vite Dev"
                        : (port == 3000 || port == 3001 ? "Web Dev"
                        : (port == 5432 ? "PostgreSQL"
                        : (port == 3306 ? "MySQL"
                        : (port == 6379 ? "Redis"
                        : (port == 27017 ? "MongoDB" : procName)))))));

                    results.Add(new Dictionary<string, object>
                    {
                        { "port", port },
                        { "pid", (int)row.owningPid },
                        { "process", procName },
                        { "label", label },
                        { "isHttp", isHttp },
                        { "url", (port == 443 ? "https" : "http") + "://localhost:" + port }
                    });
                }
            }
            catch { }
            finally
            {
                if (buffer != IntPtr.Zero) Marshal.FreeHGlobal(buffer);
            }

            results.Sort(delegate(Dictionary<string, object> a, Dictionary<string, object> b)
            {
                return ((int)a["port"]).CompareTo((int)b["port"]);
            });
            if (results.Count > 18) results = results.GetRange(0, 18);
            return results;
        }

        public static bool TryOpenRepoAction(string repoPath, string tool, out string error)
        {
            error = "";
            if (string.IsNullOrWhiteSpace(repoPath) || !Directory.Exists(repoPath))
            {
                error = "Local folder not found.";
                return false;
            }
            string full = Path.GetFullPath(repoPath);
            string t = (tool ?? "explorer").Trim().ToLowerInvariant();
            try
            {
                if (t == "cursor")
                {
                    if (!TryLaunchIde("cursor", full))
                    {
                        string localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                        string exe = Path.Combine(localApp, "Programs", "cursor", "Cursor.exe");
                        if (File.Exists(exe)) Process.Start(new ProcessStartInfo(exe, "\"" + full + "\"") { UseShellExecute = true });
                        else { error = "Cursor CLI not found."; return false; }
                    }
                    return true;
                }
                if (t == "code" || t == "vscode")
                {
                    if (!TryLaunchIde("code", full))
                    {
                        string localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                        string exe = Path.Combine(localApp, "Programs", "Microsoft VS Code", "Code.exe");
                        if (File.Exists(exe)) Process.Start(new ProcessStartInfo(exe, "\"" + full + "\"") { UseShellExecute = true });
                        else { error = "VS Code CLI not found."; return false; }
                    }
                    return true;
                }
                if (t == "terminal" || t == "wt")
                {
                    try
                    {
                        Process.Start(new ProcessStartInfo("wt.exe", "-d \"" + full + "\"") { UseShellExecute = true });
                    }
                    catch
                    {
                        Process.Start(new ProcessStartInfo("powershell.exe", "-NoExit -Command \"Set-Location -LiteralPath '" + full.Replace("'", "''") + "'\"") { UseShellExecute = true });
                    }
                    return true;
                }
                Process.Start(new ProcessStartInfo("explorer.exe", "\"" + full + "\"") { UseShellExecute = true });
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        private static bool TryLaunchIde(string cmdName, string folder)
        {
            try
            {
                Process.Start(new ProcessStartInfo("cmd.exe", "/c " + cmdName + " \"" + folder + "\"")
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WindowStyle = ProcessWindowStyle.Hidden
                });
                return true;
            }
            catch { return false; }
        }

        public static bool TryOpenLocalUrl(string url, out string error)
        {
            error = "";
            if (string.IsNullOrWhiteSpace(url)) { error = "Empty URL"; return false; }
            string u = url.Trim();
            if (!u.StartsWith("http://localhost:", StringComparison.OrdinalIgnoreCase) &&
                !u.StartsWith("https://localhost:", StringComparison.OrdinalIgnoreCase) &&
                !u.StartsWith("http://127.0.0.1:", StringComparison.OrdinalIgnoreCase))
            {
                error = "Only localhost URLs are allowed.";
                return false;
            }
            try
            {
                Process.Start(new ProcessStartInfo(u) { UseShellExecute = true });
                return true;
            }
            catch (Exception ex) { error = ex.Message; return false; }
        }
    }
}
