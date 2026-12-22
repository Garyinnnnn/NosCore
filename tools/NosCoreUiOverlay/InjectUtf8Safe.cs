using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

// 安全 UTF-8 注入：唔改 noscore_gf；暫停啟動→注入→等 recv hook（名牌關鍵）
// 成功後唔再 MessageBox 擋住（會令 Gary 以為 bat 開唔動；再按一次仲會 Kill 緊運行中嘅客端）
class Program {
    const uint CREATE_SUSPENDED = 0x00000004;
    const uint PAGE_EXECUTE_READWRITE = 0x40;
    const int SW_RESTORE = 9;
    const int SW_SHOW = 5;
    // 單機最多同時開啟 3 個 Nostale 客端；第 4 個以結束碼 9 拒絕
    const int MaxClients = 3;
    const int ExitCodeLimitReached = 9;
    const string LaunchMutexName = @"Local\NostaleInjectLaunch";
    static readonly string[] ClientProcessNames = new[] { "NostaleClientX_patched", "NostaleClientX", "NostaleClient" };

    // NostaleClientX_patched.exe EntryPoint 對 EWSF.EWS 嘅獨佔開啟指令（VA 0x00780897）：
    // 原指令：push 0 (dwShareMode=0) ; push 0xC0000000 (GENERIC_READ|GENERIC_WRITE)
    // 改為：push 3 (FILE_SHARE_READ|FILE_SHARE_WRITE) ; push 0x80000000 (GENERIC_READ)
    // 僅喺記憶體暫停態修補，硬碟客端檔保持原樣，亦確保無法繞過啟動器三開上限。
    static readonly IntPtr EwsfCheckVa = new IntPtr(0x00780897);
    static readonly byte[] EwsfOrigBytes = new byte[] { 0x6A, 0x00, 0x68, 0x00, 0x00, 0x00, 0xC0 };
    static readonly byte[] EwsfPatchBytes = new byte[] { 0x6A, 0x03, 0x68, 0x00, 0x00, 0x00, 0x80 };

    [StructLayout(LayoutKind.Sequential)]
    struct STARTUPINFO {
        public int cb; public IntPtr lpReserved, lpDesktop, lpTitle;
        public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags;
        public short wShowWindow, cbReserved2; public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct PROCESS_INFORMATION {
        public IntPtr hProcess, hThread; public int dwProcessId, dwThreadId;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool CreateProcessW(string app, string cmd, IntPtr pa, IntPtr ta, bool inherit, uint flags,
        IntPtr env, string cwd, ref STARTUPINFO si, out PROCESS_INFORMATION pi);
    [DllImport("kernel32.dll", SetLastError = true)] static extern uint ResumeThread(IntPtr hThread);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool TerminateProcess(IntPtr h, uint c);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr OpenProcess(uint a, bool b, int c);
    [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr VirtualAllocEx(IntPtr h, IntPtr a, uint s, uint t, uint p);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool ReadProcessMemory(IntPtr h, IntPtr a, byte[] b, uint n, out UIntPtr r);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool WriteProcessMemory(IntPtr h, IntPtr a, byte[] b, uint n, out UIntPtr w);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool VirtualProtectEx(IntPtr h, IntPtr a, UIntPtr s, uint newProt, out uint oldProt);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool FlushInstructionCache(IntPtr h, IntPtr a, UIntPtr s);
    [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr GetProcAddress(IntPtr h, string n);
    [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr GetModuleHandle(string n);
    [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr CreateRemoteThread(IntPtr h, IntPtr a, uint s, IntPtr start, IntPtr p, uint f, IntPtr t);
    [DllImport("kernel32.dll", SetLastError = true)] static extern uint WaitForSingleObject(IntPtr h, uint ms);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool GetExitCodeThread(IntPtr h, out uint code);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int MessageBoxW(IntPtr h, string t, string c, uint t2);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hWnd);
    [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int dwProcessId);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
    [DllImport("user32.dll")] static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();

    static int CountRunningClients() {
        return NostaleClientCount.Roots();
    }

    static void Log(string dir, string msg) {
        try {
            File.AppendAllText(Path.Combine(dir, "inject-debug.log"),
                DateTime.Now.ToString("s") + " " + msg + Environment.NewLine, Encoding.UTF8);
        } catch { }
        try {
            File.WriteAllText(Path.Combine(dir, "launch-status.txt"),
                DateTime.Now.ToString("s") + " " + msg + Environment.NewLine, Encoding.UTF8);
        } catch { }
        Console.WriteLine(msg);
    }

    /// <summary>
    /// 在子進程暫停態修補 EWSF.EWS 開啟旗標，允許同一部機共存多個客端實例。
    /// </summary>
    static bool PatchEwsfShareMode(string dir, IntPtr hp) {
        var buf = new byte[EwsfOrigBytes.Length];
        UIntPtr read;
        if (!ReadProcessMemory(hp, EwsfCheckVa, buf, (uint)buf.Length, out read) || (int)read != buf.Length) {
            Log(dir, "PatchEwsfShare ReadProcessMemory err=" + Marshal.GetLastWin32Error());
            return false;
        }
        bool matchOrig = true;
        bool alreadyPatched = true;
        for (int i = 0; i < buf.Length; i++) {
            if (buf[i] != EwsfOrigBytes[i]) matchOrig = false;
            if (buf[i] != EwsfPatchBytes[i]) alreadyPatched = false;
        }
        if (alreadyPatched) {
            Log(dir, "PatchEwsfShare already patched");
            return true;
        }
        if (!matchOrig) {
            Log(dir, "PatchEwsfShare signature mismatch: " + BitConverter.ToString(buf));
            return false;
        }
        uint oldProt;
        if (!VirtualProtectEx(hp, EwsfCheckVa, (UIntPtr)EwsfPatchBytes.Length, PAGE_EXECUTE_READWRITE, out oldProt)) {
            Log(dir, "PatchEwsfShare VirtualProtectEx err=" + Marshal.GetLastWin32Error());
            return false;
        }
        UIntPtr written;
        bool ok = WriteProcessMemory(hp, EwsfCheckVa, EwsfPatchBytes, (uint)EwsfPatchBytes.Length, out written)
            && (int)written == EwsfPatchBytes.Length;
        uint dummy;
        VirtualProtectEx(hp, EwsfCheckVa, (UIntPtr)EwsfPatchBytes.Length, oldProt, out dummy);
        if (ok) FlushInstructionCache(hp, EwsfCheckVa, (UIntPtr)EwsfPatchBytes.Length);
        Log(dir, ok ? "PatchEwsfShare OK" : "PatchEwsfShare WriteProcessMemory err=" + Marshal.GetLastWin32Error());
        return ok;
    }

    /// <summary>
    /// 僅讀取 utf8text.log 自指定位移後新增的內容，避免多開時誤判先前客端的舊紀錄。
    /// </summary>
    static string ReadLogDelta(string path, long startOffset) {
        if (!File.Exists(path)) return "";
        using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) {
            if (fs.Length < startOffset) startOffset = 0;
            fs.Seek(startOffset, SeekOrigin.Begin);
            using (var sr = new StreamReader(fs, Encoding.Default, false)) {
                return sr.ReadToEnd();
            }
        }
    }

    static bool Inject(string dir, IntPtr hp, string dllName, out uint remoteModule) {
        remoteModule = 0;
        var dll = Path.Combine(dir, dllName);
        if (!File.Exists(dll)) { Log(dir, "missing " + dllName); return false; }
        var pathBytes = Encoding.ASCII.GetBytes(dll + "\0");
        var remote = VirtualAllocEx(hp, IntPtr.Zero, (uint)pathBytes.Length, 0x3000, 0x04);
        if (remote == IntPtr.Zero) { Log(dir, "VirtualAllocEx err=" + Marshal.GetLastWin32Error()); return false; }
        UIntPtr written;
        WriteProcessMemory(hp, remote, pathBytes, (uint)pathBytes.Length, out written);
        var load = GetProcAddress(GetModuleHandle("kernel32.dll"), "LoadLibraryA");
        var th = CreateRemoteThread(hp, IntPtr.Zero, 0, load, remote, 0, IntPtr.Zero);
        if (th == IntPtr.Zero) { Log(dir, "CreateRemoteThread err=" + Marshal.GetLastWin32Error()); return false; }
        WaitForSingleObject(th, 15000);
        GetExitCodeThread(th, out remoteModule);
        CloseHandle(th);
        Log(dir, "Inject " + dllName + " handle=" + remoteModule + (remoteModule == 0 ? " FAIL" : " OK"));
        return remoteModule != 0;
    }

    static bool ForegroundClient(string dir, int pid) {
        try {
            AllowSetForegroundWindow(pid);
            for (int i = 0; i < 40; i++) {
                Process p;
                try { p = Process.GetProcessById(pid); } catch { return false; }
                if (p.HasExited) return false;
                p.Refresh();
                var hwnd = p.MainWindowHandle;
                if (hwnd != IntPtr.Zero) {
                    if (IsIconic(hwnd)) ShowWindow(hwnd, SW_RESTORE);
                    else ShowWindow(hwnd, SW_SHOW);
                    // 提升前台權限：attach 到目前前台線程再 SetForeground
                    uint fgPid;
                    var fg = GetForegroundWindow();
                    var fgTid = GetWindowThreadProcessId(fg, out fgPid);
                    var curTid = GetCurrentThreadId();
                    if (fgTid != 0 && fgTid != curTid) AttachThreadInput(curTid, fgTid, true);
                    bool ok = SetForegroundWindow(hwnd);
                    if (fgTid != 0 && fgTid != curTid) AttachThreadInput(curTid, fgTid, false);
                    Log(dir, "foreground hwnd=" + hwnd.ToInt64() + " ok=" + ok);
                    return ok;
                }
                Thread.Sleep(250);
            }
            Log(dir, "foreground: no MainWindowHandle yet");
        } catch (Exception ex) {
            Log(dir, "foreground err=" + ex.Message);
        }
        return false;
    }

    static int Main() {
        var dir = Path.GetFullPath(AppDomain.CurrentDomain.BaseDirectory);
        Directory.SetCurrentDirectory(dir);

        // 序列化多開啟動：避免兩個客端同時卡在 Splash 初始化衝突，並確保上限檢查無競態條件。
        using (var launchMutex = new Mutex(false, LaunchMutexName)) {
            bool acquired = false;
            try {
                acquired = launchMutex.WaitOne(30000);
            } catch (AbandonedMutexException) {
                acquired = true;
            }
            if (!acquired) {
                MessageBoxW(IntPtr.Zero, "另一個遊戲視窗正在啟動中，請稍候完成後再試。", "NosCore 多開", 0x30);
                return 10;
            }
            try {
                return LaunchOne(dir);
            } finally {
                try { launchMutex.ReleaseMutex(); } catch { }
            }
        }
    }

    static int LaunchOne(string dir) {
        int running = CountRunningClients();
        if (running >= MaxClients) {
            Log(dir, "REFUSE multi-client limit reached running=" + running + " max=" + MaxClients);
            MessageBoxW(IntPtr.Zero,
                "已達到單機多開上限（最多同時開啟 " + MaxClients + " 個 Nostale 客端）。\n" +
                "目前已有 " + running + " 個客端正在執行，請先關閉其中一個後再試。",
                "NosCore 多開限制", 0x30);
            return ExitCodeLimitReached;
        }

        // 僅在目前無任何運行中客端時清空舊 log，避免干擾已開啟客端的 log 寫入。
        if (running == 0) {
            try { File.Delete(Path.Combine(dir, "inject-debug.log")); } catch { }
            try { File.Delete(Path.Combine(dir, "utf8text.log")); } catch { }
            try { File.Delete(Path.Combine(dir, "cnfix.log")); } catch { }
            try { File.Delete(Path.Combine(dir, "launch-status.txt")); } catch { }
        }

        int slot = running + 1;
        Log(dir, "=== Launch slot #" + slot + "/" + MaxClients + " (existing=" + running + ") ===");

        var client = Path.Combine(dir, "NostaleClientX_patched.exe");
        var gf = Path.Combine(dir, "noscore_gf.dll");
        if (!File.Exists(client)) { Log(dir, "missing patched client"); return 2; }
        var gfLen = new FileInfo(gf).Length;
        if (gfLen < 100000) { Log(dir, "REFUSE bad noscore_gf size=" + gfLen); return 3; }
        Log(dir, "noscore_gf.dll OK size=" + gfLen + " (untouched)");

        // 歐版 lang：0=DE 1=UK ... 7=TR；中文放 UK 槽 + lang=1；若已設定則免重複覆寫。
        var cfgPath = Path.Combine(dir, "Config.dat");
        var cfg = File.ReadAllBytes(cfgPath);
        if (cfg.Length > 17 && (cfg[17] != 1 || cfg[2] != 1)) {
            cfg[17] = 1; cfg[2] = 1;
            File.WriteAllBytes(cfgPath, cfg);
            Log(dir, "Config lang=1 updated (UK slot = Chinese UTF-8)");
        } else {
            Log(dir, "Config lang=1 OK (UK slot = Chinese UTF-8)");
        }

        // 記錄注入前 utf8text.log 的檔案長度，後續只驗證本次客端新寫入的 hook 紀錄。
        var utfLog = Path.Combine(dir, "utf8text.log");
        long utfLogStartOffset = 0;
        try { if (File.Exists(utfLog)) utfLogStartOffset = new FileInfo(utfLog).Length; } catch { }

        var si = new STARTUPINFO(); si.cb = Marshal.SizeOf(typeof(STARTUPINFO));
        PROCESS_INFORMATION pi;
        var cmd = "\"" + client + "\" EntwellNostaleClient";
        if (!CreateProcessW(client, cmd, IntPtr.Zero, IntPtr.Zero, false, CREATE_SUSPENDED, IntPtr.Zero, dir, ref si, out pi)) {
            Log(dir, "CreateProcess SUSPENDED err=" + Marshal.GetLastWin32Error());
            return 4;
        }
        Log(dir, "started SUSPENDED pid=" + pi.dwProcessId);

        var hp = OpenProcess(0x001F0FFF, false, pi.dwProcessId);
        if (hp == IntPtr.Zero) {
            Log(dir, "OpenProcess err=" + Marshal.GetLastWin32Error());
            TerminateProcess(pi.hProcess, 1);
            return 5;
        }

        // 修補記憶體內 EWSF.EWS 獨佔檢查，讓第 2、3 個客端能與既有客端共存。
        // 修補失敗就唔好 Resume：否則第 2 開會靜默即死，用戶以為開唔到。
        if (!PatchEwsfShareMode(dir, hp)) {
            Log(dir, "FAIL PatchEwsfShare; abort before resume");
            TerminateProcess(pi.hProcess, 1);
            CloseHandle(hp);
            CloseHandle(pi.hThread);
            CloseHandle(pi.hProcess);
            MessageBoxW(IntPtr.Zero, "無法解除客端單開鎖定，遊戲未啟動。請睇 inject-debug.log。", "NosCore 多開", 0x10);
            return 11;
        }

        uint h1, h2;
        bool okCn = Inject(dir, hp, "cnfix.dll", out h1);
        bool okUtf = Inject(dir, hp, "utf8text.dll", out h2);
        var resume = ResumeThread(pi.hThread);
        Log(dir, "ResumeThread prevCount=" + resume);
        CloseHandle(hp);
        CloseHandle(pi.hThread);
        CloseHandle(pi.hProcess);

        if (!okCn && !okUtf) { Log(dir, "FAIL both injects failed"); return 6; }

        Log(dir, "waiting for utf8text recv hook (nameplate UTF-8)...");
        bool recvOk = false, attachOk = false, textA = false;
        for (int i = 0; i < 60; i++) {
            Thread.Sleep(250);
            string txt;
            try { txt = ReadLogDelta(utfLog, utfLogStartOffset); } catch { continue; }
            if (txt.Length == 0) continue;
            if (txt.Contains("dll attach")) attachOk = true;
            if (txt.Contains("TextOutA") && txt.Contains("-> 1")) textA = true;
            if (txt.Contains("inline recv hook ok") || txt.Contains("recv hook ok")) {
                recvOk = true;
                Log(dir, "recv hook OK at +" + (i * 250) + "ms");
                break;
            }
        }
        if (!recvOk && File.Exists(utfLog)) {
            for (int i = 0; i < 40; i++) {
                Thread.Sleep(250);
                try {
                    var txt = ReadLogDelta(utfLog, utfLogStartOffset);
                    if (txt.Contains("inline recv hook ok")) { recvOk = true; Log(dir, "recv hook OK (late)"); break; }
                    if (txt.Contains("TextOutA") && txt.Contains("-> 1")) textA = true;
                } catch { }
            }
        }

        if (File.Exists(Path.Combine(dir, "cnfix.log")))
            Log(dir, "cnfix.log OK len=" + new FileInfo(Path.Combine(dir, "cnfix.log")).Length);
        if (File.Exists(utfLog))
            Log(dir, "utf8text.log len=" + new FileInfo(utfLog).Length);

        Log(dir, "attach=" + attachOk + " TextOutA=" + textA + " recvHook=" + recvOk);

        bool alive = false;
        try {
            alive = !Process.GetProcessById(pi.dwProcessId).HasExited;
            Log(dir, alive ? "client alive pid=" + pi.dwProcessId : "client dead");
            if (!alive) {
                MessageBoxW(IntPtr.Zero, "注入後客端已結束。請睇 inject-debug.log。", "NosCore 中文", 0x10);
                return 7;
            }
        } catch {
            Log(dir, "client process missing");
            MessageBoxW(IntPtr.Zero, "找不到客端行程。請睇 inject-debug.log。", "NosCore 中文", 0x10);
            return 7;
        }

        // 成功：拉前台（同時確保主視窗已建立完成才釋放啟動鎖）、寫狀態、立即退出
        ForegroundClient(dir, pi.dwProcessId);

        // 繪窗模組要包在 utf8text 的 recv hook 外面，所以等 hook 完成再注入。
        if (File.Exists(Path.Combine(dir, "noscore_ui.dll"))) {
            try {
                var uiProc = Process.GetProcessById(pi.dwProcessId);
                var uiHp = OpenProcess(0x001F0FFF, false, uiProc.Id);
                uint hUi;
                if (uiHp != IntPtr.Zero) {
                    Inject(dir, uiHp, "noscore_ui.dll", out hUi);
                    CloseHandle(uiHp);
                } else {
                    Log(dir, "noscore_ui OpenProcess err=" + Marshal.GetLastWin32Error());
                }
            } catch (Exception ex) {
                Log(dir, "noscore_ui inject err=" + ex.Message);
            }
        }

        if (attachOk && (recvOk || textA)) {
            Log(dir, "SUCCESS UTF-8 Chinese chain slot #" + slot + "; game should be visible; enter character after this line");
            return 0;
        }
        Log(dir, "PARTIAL: hooks incomplete — nameplates may still show ??");
        MessageBoxW(IntPtr.Zero,
            "客端已啟動，但 recv hook 未確認。\n名牌可能仍係 ??。\n請睇 inject-debug.log / utf8text.log。\n\n遊戲視窗應已出現。",
            "NosCore 中文", 0x30);
        return 8;
    }
}
