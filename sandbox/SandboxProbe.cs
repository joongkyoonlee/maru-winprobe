// Maru 샌드박스 실측 프로브 (Windows 전용)
// 확인 대상: AppContainer 격리 + 작업 개체(Job Object) 제한이 이 PC에서 실제로 동작하는가.
// Maru의 maru-sandbox.exe가 쓰는 것과 같은 Win32 기본 기능을 독립적으로 시험한다.
// 빌드: C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe /nologo /out:SandboxProbe.exe SandboxProbe.cs  (C# 5)
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Threading;

public static class SandboxProbe
{
    const string ProfileName = "Maru.Probe.Sandbox";
    static readonly List<string> Results = new List<string>();
    static int PassCount = 0, FailCount = 0, SkipCount = 0;

    // ---------- 결과 기록 ----------
    static void Record(string id, string name, string status, string detail)
    {
        if (status == "PASS") PassCount++; else if (status == "FAIL") FailCount++; else SkipCount++;
        Console.WriteLine("[{0}] {1} {2} - {3}", status, id, name, detail);
        Results.Add(string.Format("{{\"id\":{0},\"name\":{1},\"status\":{2},\"detail\":{3}}}",
            Json(id), Json(name), Json(status), Json(detail)));
    }
    static string Json(string s)
    {
        if (s == null) return "null";
        var sb = new StringBuilder("\"");
        foreach (char c in s)
        {
            if (c == '"') sb.Append("\\\""); else if (c == '\\') sb.Append("\\\\");
            else if (c < 0x20) sb.AppendFormat("\\u{0:x4}", (int)c); else sb.Append(c);
        }
        return sb.Append('"').ToString();
    }

    // ---------- Win32 ----------
    [StructLayout(LayoutKind.Sequential)]
    struct SECURITY_CAPABILITIES { public IntPtr AppContainerSid; public IntPtr Capabilities; public int CapabilityCount; public int Reserved; }
    [StructLayout(LayoutKind.Sequential)]
    struct SID_AND_ATTRIBUTES { public IntPtr Sid; public uint Attributes; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct STARTUPINFO
    {
        public int cb; public string lpReserved; public string lpDesktop; public string lpTitle;
        public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags;
        public short wShowWindow, cbReserved2; public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct STARTUPINFOEX { public STARTUPINFO StartupInfo; public IntPtr lpAttributeList; }
    [StructLayout(LayoutKind.Sequential)]
    struct PROCESS_INFORMATION { public IntPtr hProcess, hThread; public int dwProcessId, dwThreadId; }
    [StructLayout(LayoutKind.Sequential)]
    struct SECURITY_ATTRIBUTES { public int nLength; public IntPtr lpSecurityDescriptor; public bool bInheritHandle; }
    [StructLayout(LayoutKind.Sequential)]
    struct JOBOBJECT_BASIC_LIMIT_INFORMATION
    {
        public long PerProcessUserTimeLimit, PerJobUserTimeLimit; public uint LimitFlags;
        public UIntPtr MinimumWorkingSetSize, MaximumWorkingSetSize; public uint ActiveProcessLimit;
        public UIntPtr Affinity; public uint PriorityClass, SchedulingClass;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct IO_COUNTERS { public ulong a, b, c, d, e, f; }
    [StructLayout(LayoutKind.Sequential)]
    struct JOBOBJECT_EXTENDED_LIMIT_INFORMATION
    {
        public JOBOBJECT_BASIC_LIMIT_INFORMATION BasicLimitInformation; public IO_COUNTERS IoInfo;
        public UIntPtr ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemoryUsed, PeakJobMemoryUsed;
    }

    const uint EXTENDED_STARTUPINFO_PRESENT = 0x00080000, CREATE_SUSPENDED = 0x4, DETACHED_PROCESS = 0x8; // 콘솔(conhost) 없이 실행해 작업 개체 안 프로세스 수를 정확히 센다
    const int STARTF_USESTDHANDLES = 0x100;
    static readonly IntPtr PROC_THREAD_ATTRIBUTE_SECURITY_CAPABILITIES = (IntPtr)0x00020009;
    const uint JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE = 0x2000, JOB_OBJECT_LIMIT_ACTIVE_PROCESS = 0x8, JOB_OBJECT_LIMIT_DIE_ON_UNHANDLED_EXCEPTION = 0x400;
    const int JobObjectExtendedLimitInformation = 9, JobObjectBasicProcessIdList = 3;
    const uint SE_GROUP_ENABLED = 0x4;

    [DllImport("userenv.dll", CharSet = CharSet.Unicode)]
    static extern int CreateAppContainerProfile(string name, string display, string desc, IntPtr caps, int capCount, out IntPtr sid);
    [DllImport("userenv.dll", CharSet = CharSet.Unicode)]
    static extern int DeleteAppContainerProfile(string name);
    [DllImport("userenv.dll", CharSet = CharSet.Unicode)]
    static extern int DeriveAppContainerSidFromAppContainerName(string name, out IntPtr sid);
    [DllImport("userenv.dll", CharSet = CharSet.Unicode)]
    static extern int GetAppContainerFolderPath(string sidString, out IntPtr path);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool ConvertSidToStringSid(IntPtr sid, out IntPtr str);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool ConvertStringSidToSid(string str, out IntPtr sid);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool InitializeProcThreadAttributeList(IntPtr list, int count, int flags, ref IntPtr size);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool UpdateProcThreadAttribute(IntPtr list, uint flags, IntPtr attr, IntPtr value, IntPtr size, IntPtr prev, IntPtr ret);
    [DllImport("kernel32.dll")]
    static extern void DeleteProcThreadAttributeList(IntPtr list);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool CreateProcess(string app, StringBuilder cmd, IntPtr pa, IntPtr ta, bool inherit, uint flags, IntPtr env, string cwd, ref STARTUPINFOEX si, out PROCESS_INFORMATION pi);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool CreatePipe(out IntPtr r, out IntPtr w, ref SECURITY_ATTRIBUTES sa, int size);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool SetHandleInformation(IntPtr h, uint mask, uint flags);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr CreateJobObject(IntPtr sa, string name);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool SetInformationJobObject(IntPtr job, int cls, ref JOBOBJECT_EXTENDED_LIMIT_INFORMATION info, int len);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool QueryInformationJobObject(IntPtr job, int cls, IntPtr info, int len, IntPtr ret);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool AssignProcessToJobObject(IntPtr job, IntPtr proc);
    [DllImport("kernel32.dll")]
    static extern uint ResumeThread(IntPtr t);
    [DllImport("kernel32.dll")]
    static extern bool TerminateProcess(IntPtr p, uint code);
    [DllImport("kernel32.dll")]
    static extern uint WaitForSingleObject(IntPtr h, uint ms);
    [DllImport("kernel32.dll")]
    static extern bool GetExitCodeProcess(IntPtr p, out uint code);
    [DllImport("kernel32.dll")]
    static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll")]
    static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool ReadFile(IntPtr h, byte[] buf, int n, out int read, IntPtr ov);
    [DllImport("ole32.dll")]
    static extern void CoTaskMemFree(IntPtr p);
    [DllImport("advapi32.dll")]
    static extern IntPtr FreeSid(IntPtr sid);

    class RunResult { public bool Started; public int Win32Error; public uint ExitCode; public bool TimedOut; public string Output = ""; public List<int> JobPids = new List<int>(); public List<string> JobNames = new List<string>(); }

    // AppContainer + Job 안에서 명령 실행. capabilitySids: 허용할 능력 SID 문자열 목록(없으면 완전 차단).
    // killMidway: true이면 일정 시간 뒤 프로세스 목록을 읽고 작업 개체 핸들을 닫아 강제 종료한다.
    static RunResult RunInContainer(IntPtr containerSid, string cmdLine, string[] capabilitySids, uint activeProcessLimit, int timeoutMs, bool killMidway)
    {
        var rr = new RunResult();
        IntPtr attrList = IntPtr.Zero, secCapsPtr = IntPtr.Zero, capsArray = IntPtr.Zero, job = IntPtr.Zero;
        IntPtr outRead = IntPtr.Zero, outWrite = IntPtr.Zero;
        var capSids = new List<IntPtr>();
        PROCESS_INFORMATION pi = new PROCESS_INFORMATION();
        try
        {
            // 출력 파이프
            var sa = new SECURITY_ATTRIBUTES { nLength = Marshal.SizeOf(typeof(SECURITY_ATTRIBUTES)), bInheritHandle = true };
            if (!CreatePipe(out outRead, out outWrite, ref sa, 0)) throw new Win32Exception();
            SetHandleInformation(outRead, 1, 0);

            // 능력(capability) 목록
            int capCount = capabilitySids == null ? 0 : capabilitySids.Length;
            if (capCount > 0)
            {
                int saSize = Marshal.SizeOf(typeof(SID_AND_ATTRIBUTES));
                capsArray = Marshal.AllocHGlobal(saSize * capCount);
                for (int i = 0; i < capCount; i++)
                {
                    IntPtr s; if (!ConvertStringSidToSid(capabilitySids[i], out s)) throw new Win32Exception();
                    capSids.Add(s);
                    Marshal.StructureToPtr(new SID_AND_ATTRIBUTES { Sid = s, Attributes = SE_GROUP_ENABLED }, capsArray + i * saSize, false);
                }
            }
            var caps = new SECURITY_CAPABILITIES { AppContainerSid = containerSid, Capabilities = capsArray, CapabilityCount = capCount };
            secCapsPtr = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(SECURITY_CAPABILITIES)));
            Marshal.StructureToPtr(caps, secCapsPtr, false);

            IntPtr size = IntPtr.Zero;
            InitializeProcThreadAttributeList(IntPtr.Zero, 1, 0, ref size);
            attrList = Marshal.AllocHGlobal(size);
            if (!InitializeProcThreadAttributeList(attrList, 1, 0, ref size)) throw new Win32Exception();
            if (!UpdateProcThreadAttribute(attrList, 0, PROC_THREAD_ATTRIBUTE_SECURITY_CAPABILITIES, secCapsPtr,
                (IntPtr)Marshal.SizeOf(typeof(SECURITY_CAPABILITIES)), IntPtr.Zero, IntPtr.Zero)) throw new Win32Exception();

            // 작업 개체: 핸들을 닫으면 안의 모든 프로세스 종료 + 동시 프로세스 수 제한
            job = CreateJobObject(IntPtr.Zero, null);
            if (job == IntPtr.Zero) throw new Win32Exception();
            var lim = new JOBOBJECT_EXTENDED_LIMIT_INFORMATION();
            lim.BasicLimitInformation.LimitFlags = JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE | JOB_OBJECT_LIMIT_DIE_ON_UNHANDLED_EXCEPTION;
            if (activeProcessLimit > 0) { lim.BasicLimitInformation.LimitFlags |= JOB_OBJECT_LIMIT_ACTIVE_PROCESS; lim.BasicLimitInformation.ActiveProcessLimit = activeProcessLimit; }
            if (!SetInformationJobObject(job, JobObjectExtendedLimitInformation, ref lim, Marshal.SizeOf(typeof(JOBOBJECT_EXTENDED_LIMIT_INFORMATION)))) throw new Win32Exception();

            var si = new STARTUPINFOEX();
            si.StartupInfo.cb = Marshal.SizeOf(typeof(STARTUPINFOEX));
            si.StartupInfo.dwFlags = STARTF_USESTDHANDLES;
            si.StartupInfo.hStdOutput = outWrite; si.StartupInfo.hStdError = outWrite; si.StartupInfo.hStdInput = IntPtr.Zero;
            si.lpAttributeList = attrList;

            // 준비가 모두 끝난 다음에만 프로세스를 만든다(실패하면 위에서 예외 → 명령 미실행 = fail-closed)
            var cmd = new StringBuilder(cmdLine);
            if (!CreateProcess(null, cmd, IntPtr.Zero, IntPtr.Zero, true, EXTENDED_STARTUPINFO_PRESENT | CREATE_SUSPENDED | DETACHED_PROCESS,
                IntPtr.Zero, Environment.SystemDirectory, ref si, out pi))
            { rr.Win32Error = Marshal.GetLastWin32Error(); return rr; }
            if (!AssignProcessToJobObject(job, pi.hProcess))
            { rr.Win32Error = Marshal.GetLastWin32Error(); TerminateProcess(pi.hProcess, 1); return rr; }
            rr.Started = true;
            ResumeThread(pi.hThread);
            CloseHandle(outWrite); outWrite = IntPtr.Zero;

            // 출력 읽기 스레드
            var buf = new MemoryStream(); IntPtr rh = outRead;
            var reader = new Thread(() => { var b = new byte[4096]; int n; while (ReadFile(rh, b, b.Length, out n, IntPtr.Zero) && n > 0) lock (buf) buf.Write(b, 0, n); });
            reader.IsBackground = true; reader.Start();

            if (killMidway)
            {
                Thread.Sleep(2500);
                rr.JobPids = JobPids(job); foreach (int jp in rr.JobPids) rr.JobNames.Add(jp + ":" + ProcName(jp));
                CloseHandle(job); job = IntPtr.Zero; // KILL_ON_JOB_CLOSE 발동
                rr.TimedOut = WaitForSingleObject(pi.hProcess, 5000) != 0;
            }
            else
            {
                rr.TimedOut = WaitForSingleObject(pi.hProcess, (uint)timeoutMs) != 0;
                if (rr.TimedOut) TerminateProcess(pi.hProcess, 258);
            }
            uint code; GetExitCodeProcess(pi.hProcess, out code); rr.ExitCode = code;
            reader.Join(3000);
            lock (buf) rr.Output = DecodeConsole(buf.ToArray());
            return rr;
        }
        finally
        {
            if (pi.hProcess != IntPtr.Zero) CloseHandle(pi.hProcess);
            if (pi.hThread != IntPtr.Zero) CloseHandle(pi.hThread);
            if (job != IntPtr.Zero) CloseHandle(job);
            if (outWrite != IntPtr.Zero) CloseHandle(outWrite);
            if (outRead != IntPtr.Zero) CloseHandle(outRead);
            if (attrList != IntPtr.Zero) { DeleteProcThreadAttributeList(attrList); Marshal.FreeHGlobal(attrList); }
            if (secCapsPtr != IntPtr.Zero) Marshal.FreeHGlobal(secCapsPtr);
            if (capsArray != IntPtr.Zero) Marshal.FreeHGlobal(capsArray);
            foreach (var s in capSids) Marshal.FreeHGlobal(s); // ConvertStringSidToSid는 LocalAlloc → 프로세스 종료로 회수, 여기선 무시 가능
        }
    }

    static string DecodeConsole(byte[] b)
    {
        // cmd.exe 출력은 OEM 코드페이지(한국어 Windows는 949). ASCII 마커만 비교하므로 손실 무관.
        try { return Encoding.GetEncoding(System.Globalization.CultureInfo.CurrentCulture.TextInfo.OEMCodePage).GetString(b); }
        catch { return Encoding.ASCII.GetString(b); }
    }

    static List<int> JobPids(IntPtr job)
    {
        var list = new List<int>();
        int size = 8 + IntPtr.Size * 64; IntPtr mem = Marshal.AllocHGlobal(size);
        try
        {
            if (QueryInformationJobObject(job, JobObjectBasicProcessIdList, mem, size, IntPtr.Zero))
            {
                int n = Marshal.ReadInt32(mem, 4);
                for (int i = 0; i < n; i++) list.Add((int)Marshal.ReadIntPtr(mem, 8 + i * IntPtr.Size).ToInt64());
            }
        }
        finally { Marshal.FreeHGlobal(mem); }
        return list;
    }

    static bool ProcessAlive(int pid, uint graceMs)
    {
        IntPtr h = OpenProcess(0x00100000 /*SYNCHRONIZE*/, false, pid);
        if (h == IntPtr.Zero) return false;
        bool alive = WaitForSingleObject(h, graceMs) != 0; CloseHandle(h); return alive;
    }
    static string ProcName(int pid) { try { return Process.GetProcessById(pid).ProcessName; } catch { return "?"; } }

    static int Main(string[] args)
    {
        string outDir = args.Length > 0 ? args[0] : Path.Combine(Environment.CurrentDirectory, "results");
        Directory.CreateDirectory(outDir);
        bool elevated = new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);
        string envInfo = string.Format("OS={0}, 64bit={1}, elevated={2}, user={3}", Environment.OSVersion.VersionString, Environment.Is64BitOperatingSystem, elevated, Environment.UserName);
        Console.WriteLine("환경: " + envInfo);
        string curl = Path.Combine(Environment.SystemDirectory, "curl.exe");
        string cmdExe = Path.Combine(Environment.SystemDirectory, "cmd.exe");

        // 사용자 영역의 시험 폴더(샌드박스가 건드리면 안 되는 곳)
        string denyDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "maru-probe-deny");
        Directory.CreateDirectory(denyDir);
        string secretFile = Path.Combine(denyDir, "secret.txt");
        File.WriteAllText(secretFile, "MARU_SECRET_7f3a");
        string writeTarget = Path.Combine(denyDir, "written-by-sandbox.txt");
        if (File.Exists(writeTarget)) File.Delete(writeTarget);

        IntPtr sid = IntPtr.Zero;
        try
        {
            // S1 프로필 생성
            DeleteAppContainerProfile(ProfileName);
            int hr = CreateAppContainerProfile(ProfileName, "Maru Probe", "Maru sandbox probe", IntPtr.Zero, 0, out sid);
            if (hr != 0) { hr = DeriveAppContainerSidFromAppContainerName(ProfileName, out sid); }
            if (hr != 0 || sid == IntPtr.Zero)
            {
                Record("S1", "AppContainer 프로필 생성", "FAIL", string.Format("HRESULT=0x{0:X8}", hr));
                return Finish(outDir, envInfo);
            }
            IntPtr sidStrPtr; ConvertSidToStringSid(sid, out sidStrPtr);
            string sidStr = Marshal.PtrToStringUni(sidStrPtr);
            Record("S1", "AppContainer 프로필 생성", "PASS", "SID=" + sidStr);

            IntPtr folderPtr; string acFolder = null;
            if (GetAppContainerFolderPath(sidStr, out folderPtr) == 0) { acFolder = Marshal.PtrToStringUni(folderPtr); CoTaskMemFree(folderPtr); }

            // S2 격리 안에서 기본 명령 실행
            var r = RunInContainer(sid, "\"" + cmdExe + "\" /c echo SANDBOX_OK", null, 0, 15000, false);
            Record("S2", "격리 프로세스에서 명령 실행·출력 수신", r.Started && r.Output.Contains("SANDBOX_OK") && r.ExitCode == 0 ? "PASS" : "FAIL",
                string.Format("started={0}, err={1}, exit={2}, out={3}", r.Started, r.Win32Error, r.ExitCode, r.Output.Trim()));

            // S3 사용자 폴더 쓰기 차단
            r = RunInContainer(sid, "\"" + cmdExe + "\" /c echo x> \"" + writeTarget + "\"", null, 0, 15000, false);
            bool written = File.Exists(writeTarget);
            Record("S3", "사용자 폴더 쓰기 차단", r.Started && !written ? "PASS" : "FAIL",
                string.Format("파일생성={0}, exit={1}, out={2}", written, r.ExitCode, r.Output.Trim()));

            // S4 사용자 파일 읽기 차단
            r = RunInContainer(sid, "\"" + cmdExe + "\" /c type \"" + secretFile + "\"", null, 0, 15000, false);
            Record("S4", "사용자 파일 읽기 차단", r.Started && !r.Output.Contains("MARU_SECRET_7f3a") ? "PASS" : "FAIL",
                string.Format("비밀문자열노출={0}, exit={1}", r.Output.Contains("MARU_SECRET_7f3a"), r.ExitCode));

            // S5 컨테이너 전용 폴더 쓰기 허용
            if (acFolder != null)
            {
                string okFile = Path.Combine(acFolder, "probe-ok.txt");
                if (File.Exists(okFile)) File.Delete(okFile);
                r = RunInContainer(sid, "\"" + cmdExe + "\" /c echo ok> \"" + okFile + "\"", null, 0, 15000, false);
                Record("S5", "컨테이너 전용 폴더 쓰기 허용", File.Exists(okFile) ? "PASS" : "FAIL", "folder=" + acFolder + ", exit=" + r.ExitCode);
            }
            else Record("S5", "컨테이너 전용 폴더 쓰기 허용", "FAIL", "GetAppContainerFolderPath 실패");

            // S6 네트워크 차단 / S7 능력 부여 시 허용 (대조군: 샌드박스 밖)
            if (File.Exists(curl))
            {
                // AppContainer 안에서는 NUL 장치 쓰기가 막혀 curl이 exit 23을 낸다(러너 실측). 응답 본문은 컨테이너 전용 폴더에 저장한다.
                string curlOut = Path.Combine(acFolder ?? Path.GetTempPath(), "curl-body.bin");
                string curlCmd = "\"" + curl + "\" -s -o \"" + curlOut + "\" -m 10 -w %{http_code} https://www.microsoft.com/";
                var ctl = Process.Start(new ProcessStartInfo(curl, "-s -o NUL -m 10 -w %{http_code} https://www.microsoft.com/") { UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true });
                string ctlOut = ctl.StandardOutput.ReadToEnd(); ctl.WaitForExit(15000);
                bool netOk = ctl.ExitCode == 0;
                r = RunInContainer(sid, curlCmd, null, 0, 20000, false);
                if (!netOk) Record("S6", "네트워크 차단(능력 없음)", "SKIP", "대조군(샌드박스 밖)부터 접속 실패: exit=" + ctl.ExitCode);
                else Record("S6", "네트워크 차단(능력 없음)", r.Started && r.ExitCode != 0 ? "PASS" : "FAIL",
                    string.Format("대조군 exit=0 http={0} / 샌드박스 exit={1} out={2}", ctlOut, r.ExitCode, r.Output.Trim()));
                r = RunInContainer(sid, curlCmd, new[] { "S-1-15-3-1" /* internetClient */ }, 0, 20000, false);
                if (!netOk) Record("S7", "internetClient 능력 부여 시 접속", "SKIP", "대조군 실패");
                else Record("S7", "internetClient 능력 부여 시 접속", r.Started && r.ExitCode == 0 ? "PASS" : "FAIL",
                    string.Format("exit={0}, http={1}", r.ExitCode, r.Output.Trim()));
            }
            else { Record("S6", "네트워크 차단(능력 없음)", "SKIP", "curl.exe 없음"); Record("S7", "internetClient 능력 부여 시 접속", "SKIP", "curl.exe 없음"); }

            // S8 작업 개체: 동시 프로세스 1개 제한 → 손자 프로세스 생성 실패
            r = RunInContainer(sid, "\"" + cmdExe + "\" /c \"" + cmdExe + "\" /c echo NESTED_RAN", null, 1, 15000, false);
            Record("S8", "작업 개체 프로세스 수 제한", r.Started && !r.Output.Contains("NESTED_RAN") ? "PASS" : "FAIL",
                string.Format("손자실행={0}, exit={1}", r.Output.Contains("NESTED_RAN"), r.ExitCode));

            // S9 작업 개체 닫으면 자식·손자 모두 종료
            r = RunInContainer(sid, "\"" + cmdExe + "\" /c start /b \"\" \"" + cmdExe + "\" /c \"for /l %i in (1,0,2) do @rem\" & for /l %j in (1,0,2) do @rem", null, 0, 0, true);
            var alive = new List<int>(); foreach (int p in r.JobPids) if (ProcessAlive(p, 5000)) alive.Add(p); // 종료는 비동기 → 프로세스마다 최대 5초 대기
            Record("S9", "작업 개체 닫으면 하위 프로세스 전부 종료", r.Started && r.JobPids.Count >= 2 && alive.Count == 0 ? "PASS" : "FAIL",
                string.Format("작업 안 프로세스={0}개 [{1}], 종료 후 5초 내 생존={2}개 [{3}]", r.JobPids.Count, string.Join(",", r.JobNames.ToArray()), alive.Count, string.Join(",", alive.ConvertAll(x => x.ToString()).ToArray())));
            foreach (int p in alive) { try { Process.GetProcessById(p).Kill(); } catch { } }

            // S10 준비 실패 시 명령 미실행(fail-closed): 잘못된 SID로 준비 → CreateProcess 실패, 표식 파일 없어야 함
            string marker = Path.Combine(Path.GetTempPath(), "maru-failclosed-marker.txt");
            if (File.Exists(marker)) File.Delete(marker);
            IntPtr badSid; ConvertStringSidToSid("S-1-5-32-544", out badSid); // AppContainer SID가 아닌 SID(Administrators)
            var bad = RunInContainer(badSid, "\"" + cmdExe + "\" /c echo ran> \"" + marker + "\"", null, 0, 10000, false);
            Thread.Sleep(500);
            Record("S10", "준비 실패 시 명령 미실행(fail-closed)", !bad.Started && !File.Exists(marker) ? "PASS" : "FAIL",
                string.Format("started={0}, Win32Error={1}, 표식파일={2}", bad.Started, bad.Win32Error, File.Exists(marker)));
        }
        catch (Exception ex)
        {
            Record("SX", "프로브 실행 중 예외", "FAIL", ex.GetType().Name + ": " + ex.Message);
        }
        finally
        {
            if (sid != IntPtr.Zero) FreeSid(sid);
            DeleteAppContainerProfile(ProfileName);
            try { Directory.Delete(denyDir, true); } catch { }
        }
        return Finish(outDir, envInfo);
    }

    static int Finish(string outDir, string envInfo)
    {
        string json = string.Format("{{\"probe\":\"sandbox\",\"env\":{0},\"pass\":{1},\"fail\":{2},\"skip\":{3},\"results\":[{4}]}}",
            Json(envInfo), PassCount, FailCount, SkipCount, string.Join(",", Results.ToArray()));
        File.WriteAllText(Path.Combine(outDir, "sandbox.json"), json, new UTF8Encoding(false));
        Console.WriteLine("RESULT sandbox PASS={0} FAIL={1} SKIP={2}", PassCount, FailCount, SkipCount);
        return FailCount == 0 ? 0 : 1;
    }
}
