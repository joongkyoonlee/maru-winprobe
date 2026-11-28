// Maru 데스크톱 조작 실측 프로브 (Windows 전용)
// 확인 대상: maru-cu.exe가 쓰는 것과 같은 Win32 입력·창 전환·화면 캡처가 이 PC의 실제 데스크톱에서 동작하는가.
// 자기 자신을 "--target" 모드로 두 번 띄워 시험용 창 A(자홍색)·B(청록색)를 만들고, 그 창에 마우스·키보드를 넣어 결과를 대조한다.
// 다른 프로그램은 건드리지 않는다.
// 빌드: csc.exe /nologo /target:exe /out:DesktopProbe.exe /r:System.Windows.Forms.dll /r:System.Drawing.dll DesktopProbe.cs  (C# 5)
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

public static class DesktopProbe
{
    // ---------- Win32 ----------
    [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] struct MOUSEINPUT { public int dx, dy; public uint mouseData, dwFlags, time; public IntPtr dwExtraInfo; }
    [StructLayout(LayoutKind.Sequential)] struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr dwExtraInfo; }
    [StructLayout(LayoutKind.Explicit)] struct InputUnion { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; }
    [StructLayout(LayoutKind.Sequential)] struct INPUT { public uint type; public InputUnion u; }
    delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)] static extern uint SendInput(uint n, INPUT[] inputs, int size);
    [DllImport("user32.dll")] static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] static extern int GetSystemMetrics(int i);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")] static extern bool BringWindowToTop(IntPtr h);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] static extern bool AttachThreadInput(uint a, uint b, bool attach);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumWindowsProc cb, IntPtr l);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder sb, int n);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr SetProcessDpiAwarenessContext(IntPtr v);
    [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
    [DllImport("user32.dll")] static extern IntPtr GetThreadDesktop(uint tid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool GetUserObjectInformation(IntPtr h, int idx, StringBuilder buf, int len, out int needed);
    [DllImport("user32.dll")] static extern IntPtr OpenInputDesktop(uint flags, bool inherit, uint access);
    [DllImport("user32.dll")] static extern bool CloseDesktop(IntPtr h);

    const uint INPUT_MOUSE = 0, INPUT_KEYBOARD = 1;
    const uint MOUSEEVENTF_MOVE = 0x1, MOUSEEVENTF_LEFTDOWN = 0x2, MOUSEEVENTF_LEFTUP = 0x4, MOUSEEVENTF_ABSOLUTE = 0x8000, MOUSEEVENTF_VIRTUALDESK = 0x4000;
    const uint KEYEVENTF_KEYUP = 0x2, KEYEVENTF_UNICODE = 0x4;
    const ushort VK_RETURN = 0x0D, VK_MENU = 0x12;

    static readonly List<string> Results = new List<string>();
    static int PassCount = 0, FailCount = 0, SkipCount = 0;

    static void Record(string id, string name, string status, string detail)
    {
        if (status == "PASS") PassCount++; else if (status == "FAIL") FailCount++; else SkipCount++;
        Console.WriteLine("[{0}] {1} {2} - {3}", status, id, name, detail);
        Results.Add(string.Format("{{\"id\":{0},\"name\":{1},\"status\":{2},\"detail\":{3}}}", Json(id), Json(name), Json(status), Json(detail)));
    }
    static string Json(string s)
    {
        var sb = new StringBuilder("\"");
        foreach (char c in s ?? "") { if (c == '"') sb.Append("\\\""); else if (c == '\\') sb.Append("\\\\"); else if (c < 0x20) sb.AppendFormat("\\u{0:x4}", (int)c); else sb.Append(c); }
        return sb.Append('"').ToString();
    }

    static string DpiAware()
    {
        try { if (SetProcessDpiAwarenessContext((IntPtr)(-4)) != IntPtr.Zero) return "PerMonitorV2"; } catch (EntryPointNotFoundException) { }
        try { if (SetProcessDPIAware()) return "SystemAware"; } catch { }
        return "Unaware";
    }

    // ---------- 입력 ----------
    static void MoveMouse(int x, int y)
    {
        int vx = GetSystemMetrics(76), vy = GetSystemMetrics(77), vw = GetSystemMetrics(78), vh = GetSystemMetrics(79);
        var inp = new INPUT { type = INPUT_MOUSE };
        inp.u.mi.dx = (int)Math.Round((x - vx) * 65535.0 / (vw - 1));
        inp.u.mi.dy = (int)Math.Round((y - vy) * 65535.0 / (vh - 1));
        inp.u.mi.dwFlags = MOUSEEVENTF_MOVE | MOUSEEVENTF_ABSOLUTE | MOUSEEVENTF_VIRTUALDESK;
        SendInput(1, new[] { inp }, Marshal.SizeOf(typeof(INPUT)));
    }
    static void Click(int x, int y)
    {
        MoveMouse(x, y); Thread.Sleep(80);
        var d = new INPUT { type = INPUT_MOUSE }; d.u.mi.dwFlags = MOUSEEVENTF_LEFTDOWN;
        var u = new INPUT { type = INPUT_MOUSE }; u.u.mi.dwFlags = MOUSEEVENTF_LEFTUP;
        SendInput(2, new[] { d, u }, Marshal.SizeOf(typeof(INPUT))); Thread.Sleep(150);
    }
    static uint TypeUnicode(string text)
    {
        var list = new List<INPUT>();
        foreach (char c in text)
        {
            var dn = new INPUT { type = INPUT_KEYBOARD }; dn.u.ki.wScan = c; dn.u.ki.dwFlags = KEYEVENTF_UNICODE;
            var up = new INPUT { type = INPUT_KEYBOARD }; up.u.ki.wScan = c; up.u.ki.dwFlags = KEYEVENTF_UNICODE | KEYEVENTF_KEYUP;
            list.Add(dn); list.Add(up);
        }
        return SendInput((uint)list.Count, list.ToArray(), Marshal.SizeOf(typeof(INPUT)));
    }
    static void PressKey(ushort vk)
    {
        var dn = new INPUT { type = INPUT_KEYBOARD }; dn.u.ki.wVk = vk;
        var up = new INPUT { type = INPUT_KEYBOARD }; up.u.ki.wVk = vk; up.u.ki.dwFlags = KEYEVENTF_KEYUP;
        SendInput(2, new[] { dn, up }, Marshal.SizeOf(typeof(INPUT)));
    }

    // 창 전환: 일반 호출 → ALT 키 우회 → 입력 스레드 연결 순서로 시도
    static string Activate(IntPtr h)
    {
        ShowWindow(h, 9 /*SW_RESTORE*/);
        if (SetForegroundWindow(h) && WaitFg(h)) return "SetForegroundWindow";
        PressKey(VK_MENU);
        if (SetForegroundWindow(h) && WaitFg(h)) return "ALT 우회";
        uint pid; uint fgThread = GetWindowThreadProcessId(GetForegroundWindow(), out pid);
        uint me = GetCurrentThreadId();
        AttachThreadInput(me, fgThread, true);
        BringWindowToTop(h); SetForegroundWindow(h);
        AttachThreadInput(me, fgThread, false);
        return WaitFg(h) ? "AttachThreadInput 우회" : null;
    }
    static bool WaitFg(IntPtr h) { for (int i = 0; i < 20; i++) { if (GetForegroundWindow() == h) return true; Thread.Sleep(50); } return false; }

    static IntPtr FindWindowByTitle(string title)
    {
        IntPtr found = IntPtr.Zero;
        EnumWindows((h, l) => { var sb = new StringBuilder(256); GetWindowText(h, sb, 256); if (sb.ToString() == title && IsWindowVisible(h)) { found = h; return false; } return true; }, IntPtr.Zero);
        return found;
    }

    static Bitmap CaptureScreen(Rectangle r)
    {
        var bmp = new Bitmap(r.Width, r.Height, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp)) g.CopyFromScreen(r.Left, r.Top, 0, 0, r.Size, CopyPixelOperation.SourceCopy);
        return bmp;
    }
    static bool Near(Color a, Color b, int tol) { return Math.Abs(a.R - b.R) <= tol && Math.Abs(a.G - b.G) <= tol && Math.Abs(a.B - b.B) <= tol; }

    // ---------- 시험용 창 ----------
    static void RunTarget(string name, int x, int y, Color back, string infoFile, string resultFile)
    {
        DpiAware();
        Application.EnableVisualStyles();
        var f = new Form { Text = "MARU_CU_TARGET_" + name, StartPosition = FormStartPosition.Manual, Location = new Point(x, y), Size = new Size(460, 300), BackColor = back, AutoScaleMode = AutoScaleMode.None, FormBorderStyle = FormBorderStyle.FixedSingle };
        var tb = new TextBox { Location = new Point(20, 20), Width = 400, Font = new Font("Malgun Gothic", 11f) };
        var bt = new Button { Location = new Point(20, 70), Size = new Size(160, 40), Text = "CLICK", BackColor = SystemColors.Control };
        int clicks = 0;
        bt.Click += (s, e) => { clicks++; };
        tb.KeyDown += (s, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                File.WriteAllText(resultFile, "TEXT=" + tb.Text + "\nCLICKS=" + clicks + "\n", new UTF8Encoding(false));
                e.SuppressKeyPress = true;
            }
        };
        f.Controls.Add(tb); f.Controls.Add(bt);
        f.Shown += (s, e) =>
        {
            Point tbc = tb.PointToScreen(new Point(tb.Width / 2, tb.Height / 2));
            Point btc = bt.PointToScreen(new Point(bt.Width / 2, bt.Height / 2));
            Point bg = f.PointToScreen(new Point(f.ClientSize.Width - 30, f.ClientSize.Height - 30));
            File.WriteAllText(infoFile, string.Format("{0},{1},{2},{3},{4},{5}", tbc.X, tbc.Y, btc.X, btc.Y, bg.X, bg.Y));
        };
        var t = new System.Windows.Forms.Timer { Interval = 90000 }; t.Tick += (s, e) => f.Close(); t.Start();
        Application.Run(f);
    }

    [STAThread]
    static int Main(string[] args)
    {
        if (args.Length >= 1 && args[0] == "--target")
        {
            RunTarget(args[1], int.Parse(args[2]), int.Parse(args[3]), Color.FromArgb(int.Parse(args[4]), int.Parse(args[5]), int.Parse(args[6])), args[7], args[8]);
            return 0;
        }
        string outDir = args.Length > 0 ? args[0] : Path.Combine(Environment.CurrentDirectory, "results");
        Directory.CreateDirectory(outDir);
        string dpi = DpiAware();

        // D0 대화형 데스크톱 여부
        var sb = new StringBuilder(256); int need;
        GetUserObjectInformation(GetThreadDesktop(GetCurrentThreadId()), 2 /*UOI_NAME*/, sb, 512, out need);
        IntPtr inputDesk = OpenInputDesktop(0, false, 0x0100 /*DESKTOP_SWITCHDESKTOP*/);
        bool inputDeskOk = inputDesk != IntPtr.Zero; if (inputDeskOk) CloseDesktop(inputDesk);
        int session = Process.GetCurrentProcess().SessionId;
        Rectangle vs = SystemInformation.VirtualScreen;
        string env = string.Format("OS={0}, session={1}, desktop={2}, inputDesktop={3}, interactive={4}, DPI={5}, virtualScreen={6}x{7}@{8},{9}, monitors={10}",
            Environment.OSVersion.VersionString, session, sb, inputDeskOk, Environment.UserInteractive, dpi, vs.Width, vs.Height, vs.X, vs.Y, Screen.AllScreens.Length);
        Console.WriteLine("환경: " + env);
        bool interactive = session != 0 && inputDeskOk && Environment.UserInteractive;
        Record("D0", "대화형 데스크톱 세션", interactive ? "PASS" : "FAIL", env);
        if (!interactive) return Finish(outDir, env); // 세션 0(서비스)·잠금 화면에서는 이후 시험이 의미 없다

        // D1 전체 화면 캡처
        var sw = Stopwatch.StartNew();
        try
        {
            using (var shot = CaptureScreen(Screen.PrimaryScreen.Bounds))
            {
                long ms = sw.ElapsedMilliseconds;
                string png = Path.Combine(outDir, "desktop-capture.png"); shot.Save(png, ImageFormat.Png);
                var colors = new HashSet<int>();
                for (int yy = 0; yy < shot.Height; yy += 37) for (int xx = 0; xx < shot.Width; xx += 37) colors.Add(shot.GetPixel(xx, yy).ToArgb());
                Record("D1", "화면 캡처", colors.Count > 1 ? "PASS" : "FAIL", string.Format("{0}x{1}, {2}ms, 표본 색상 {3}종, 저장={4}", shot.Width, shot.Height, ms, colors.Count, png));
            }
        }
        catch (Exception ex) { Record("D1", "화면 캡처", "FAIL", ex.Message); }

        // D2 마우스 절대 이동
        var pb = Screen.PrimaryScreen.Bounds;
        var pts = new[] { new Point(pb.Left + 50, pb.Top + 50), new Point(pb.Left + pb.Width / 2, pb.Top + pb.Height / 2), new Point(pb.Right - 60, pb.Bottom - 60) };
        int ok = 0; var det = new List<string>();
        foreach (var p in pts) { MoveMouse(p.X, p.Y); Thread.Sleep(120); POINT c; GetCursorPos(out c); bool hit = Math.Abs(c.X - p.X) <= 1 && Math.Abs(c.Y - p.Y) <= 1; if (hit) ok++; det.Add(string.Format("({0},{1})→({2},{3})", p.X, p.Y, c.X, c.Y)); }
        Record("D2", "마우스 절대 좌표 이동", ok == pts.Length ? "PASS" : "FAIL", string.Join(" ", det.ToArray()));

        // 시험용 창 2개 띄우기
        string self = Process.GetCurrentProcess().MainModule.FileName;
        string tmp = Path.Combine(Path.GetTempPath(), "maru-cu-probe"); Directory.CreateDirectory(tmp);
        string infoA = Path.Combine(tmp, "a.info"), infoB = Path.Combine(tmp, "b.info"), resA = Path.Combine(tmp, "a.result"), resB = Path.Combine(tmp, "b.result");
        foreach (var f in new[] { infoA, infoB, resA, resB }) if (File.Exists(f)) File.Delete(f);
        int ax = pb.Left + 80, ay = pb.Top + 80, bx = pb.Left + 600, by = pb.Top + 120;
        var procA = Process.Start(self, string.Format("--target A {0} {1} 255 0 255 \"{2}\" \"{3}\"", ax, ay, infoA, resA));
        var procB = Process.Start(self, string.Format("--target B {0} {1} 0 255 255 \"{2}\" \"{3}\"", bx, by, infoB, resB));
        try
        {
            IntPtr hA = IntPtr.Zero, hB = IntPtr.Zero;
            for (int i = 0; i < 100 && (hA == IntPtr.Zero || hB == IntPtr.Zero || !File.Exists(infoA) || !File.Exists(infoB)); i++)
            { Thread.Sleep(100); if (hA == IntPtr.Zero) hA = FindWindowByTitle("MARU_CU_TARGET_A"); if (hB == IntPtr.Zero) hB = FindWindowByTitle("MARU_CU_TARGET_B"); }
            Record("D3", "창 목록에서 대상 창 찾기", hA != IntPtr.Zero && hB != IntPtr.Zero ? "PASS" : "FAIL", string.Format("A=0x{0:X}, B=0x{1:X}", hA.ToInt64(), hB.ToInt64()));
            if (hA == IntPtr.Zero || hB == IntPtr.Zero || !File.Exists(infoA)) return Finish(outDir, env);
            Thread.Sleep(500);
            var a = Array.ConvertAll(File.ReadAllText(infoA).Split(','), int.Parse);

            // D4 창 전환 A→B→A
            var how = new List<string>(); int switched = 0;
            foreach (var h in new[] { hA, hB, hA }) { string m = Activate(h); if (m != null) switched++; how.Add(m ?? "실패"); Thread.Sleep(300); }
            Record("D4", "창 전환(A→B→A)", switched == 3 ? "PASS" : "FAIL", string.Join(" / ", how.ToArray()));

            // D5 캡처가 실제 화면을 반영하는지: A 창 배경 픽셀 = 자홍색
            Thread.Sleep(300);
            using (var px = CaptureScreen(new Rectangle(a[4], a[5], 4, 4)))
            {
                Color c = px.GetPixel(1, 1);
                Record("D5", "캡처 픽셀이 대상 창 색과 일치", Near(c, Color.FromArgb(255, 0, 255), 12) ? "PASS" : "FAIL", string.Format("({0},{1}) = R{2} G{3} B{4}, 기대 R255 G0 B255", a[4], a[5], c.R, c.G, c.B));
            }

            // D6 마우스 클릭 2회 → D7 텍스트 상자 클릭 후 한글 포함 입력 + Enter
            Activate(hA);
            Click(a[2], a[3]); Click(a[2], a[3]);
            Click(a[0], a[1]);
            string text = "Maru 마루 테스트 123!";
            uint sent = TypeUnicode(text); Thread.Sleep(200); PressKey(VK_RETURN);
            string result = null;
            for (int i = 0; i < 30 && result == null; i++) { Thread.Sleep(100); if (File.Exists(resA)) try { result = File.ReadAllText(resA, Encoding.UTF8); } catch (IOException) { } }
            if (result == null)
            {
                Record("D6", "마우스 클릭 전달", "FAIL", "대상 창에서 결과를 받지 못함(Enter 미도달)");
                Record("D7", "키보드 입력(한글 포함)", "FAIL", "SendInput 전송 " + sent + "건, 결과 없음");
            }
            else
            {
                string got = "", clicks = "";
                foreach (var line in result.Split('\n')) { if (line.StartsWith("TEXT=")) got = line.Substring(5); if (line.StartsWith("CLICKS=")) clicks = line.Substring(7); }
                Record("D6", "마우스 클릭 전달", clicks == "2" ? "PASS" : "FAIL", "버튼 클릭 수=" + clicks + " (기대 2)");
                Record("D7", "키보드 입력(한글 포함)", got == text ? "PASS" : "FAIL", "받은 글자=\"" + got + "\" 기대=\"" + text + "\"");
            }
        }
        finally
        {
            foreach (var p in new[] { procA, procB }) try { if (!p.HasExited) p.Kill(); } catch { }
        }
        return Finish(outDir, env);
    }

    static int Finish(string outDir, string env)
    {
        string json = string.Format("{{\"probe\":\"desktop\",\"env\":{0},\"pass\":{1},\"fail\":{2},\"skip\":{3},\"results\":[{4}]}}", Json(env), PassCount, FailCount, SkipCount, string.Join(",", Results.ToArray()));
        File.WriteAllText(Path.Combine(outDir, "desktop.json"), json, new UTF8Encoding(false));
        Console.WriteLine("RESULT desktop PASS={0} FAIL={1} SKIP={2}", PassCount, FailCount, SkipCount);
        return FailCount == 0 ? 0 : 1;
    }
}
