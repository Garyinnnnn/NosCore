#define WIN32_LEAN_AND_MEAN
#include <winsock2.h>
#include <windows.h>
#include <stdio.h>
#include <string.h>
#include <stdlib.h>

#pragma comment(lib, "ws2_32.lib")
#pragma comment(lib, "user32.lib")
#pragma comment(lib, "gdi32.lib")

#define WM_NSUI (WM_APP + 41)
#define MAX_ROWS 10
#define WORLD_PORT 1337

typedef int (WINAPI *RecvFn)(SOCKET, char *, int, int);
typedef int (WINAPI *SendFn)(SOCKET, const char *, int, int);
typedef int (WINAPI *WsaRecvFn)(SOCKET, LPWSABUF, DWORD, LPDWORD, LPDWORD, LPWSAOVERLAPPED, LPWSAOVERLAPPED_COMPLETION_ROUTINE);

static RecvFn g_recv;
static SendFn g_send;
static WsaRecvFn g_wsaRecv;
static BYTE g_recvStolen[16];
static BYTE g_sendStolen[16];
static BYTE g_wsaRecvStolen[16];
static void *g_recvTramp;
static void *g_sendTramp;
static void *g_wsaRecvTramp;
static unsigned char g_rx[8192];
static int g_rxLen;
static int g_loggedPackets;
static CRITICAL_SECTION g_lock;
static SOCKET g_world = INVALID_SOCKET;
static int g_sessionId;
static int g_sessionKnown;
static unsigned short g_keepAlive;
static int g_injected;
static int g_helloSent;
static int g_inGame;
static HWND g_game;
static HWND g_overlay;
static HFONT g_font;
static char g_mode[16];
static char g_gear[96];
static int g_locked;
static int g_rare;
static int g_count;
static int g_levels[MAX_ROWS];
static int g_values[MAX_ROWS];
static char g_names[MAX_ROWS][64];
static char g_logPath[MAX_PATH];

static void Log(const char *msg)
{
    FILE *f = fopen(g_logPath, "a");
    if (!f) return;
    fprintf(f, "%s\n", msg);
    fclose(f);
}

static int Hook(void *target, void *detour, BYTE *stolen, void **trampOut)
{
    DWORD old;
    BYTE *tramp;
    DWORD rel;
    if (!VirtualProtect(target, 16, PAGE_EXECUTE_READWRITE, &old)) return 0;
    memcpy(stolen, target, 5);
    tramp = (BYTE *)VirtualAlloc(NULL, 32, MEM_COMMIT | MEM_RESERVE, PAGE_EXECUTE_READWRITE);
    if (!tramp) return 0;
    if (stolen[0] == 0xE9)
    {
        /* Existing hook jump is relative to its own address. Retarget it from the trampoline. */
        DWORD oldDest = (DWORD)((BYTE *)target + 5 + *(DWORD *)(stolen + 1));
        tramp[0] = 0xE9;
        rel = oldDest - (DWORD)(tramp + 5);
        memcpy(tramp + 1, &rel, 4);
    }
    else
    {
        memcpy(tramp, stolen, 5);
        tramp[5] = 0xE9;
        rel = (DWORD)((BYTE *)target + 5 - (tramp + 10));
        memcpy(tramp + 6, &rel, 4);
    }
    ((BYTE *)target)[0] = 0xE9;
    rel = (DWORD)((BYTE *)detour - ((BYTE *)target + 5));
    memcpy((BYTE *)target + 1, &rel, 4);
    VirtualProtect(target, 16, old, &old);
    FlushInstructionCache(GetCurrentProcess(), target, 16);
    *trampOut = tramp;
    return 1;
}

static int IsWorld(SOCKET s)
{
    struct sockaddr_in addr;
    int len = sizeof(addr);
    if (getpeername(s, (struct sockaddr *)&addr, &len) != 0) return 0;
    return ntohs(addr.sin_port) == WORLD_PORT;
}

static void NoteWorldSocket(SOCKET s)
{
    if (g_world != INVALID_SOCKET && g_world != s)
    {
        g_sessionKnown = 0;
        g_injected = 0;
        g_helloSent = 0;
        g_inGame = 0;
        g_keepAlive = 0;
        g_rxLen = 0;
        Log("world socket changed");
    }
    g_world = s;
}

static void DecodeServerPacket(const unsigned char *src, int len, char *out, int outCap)
{
    int i = 0, o = 0;
    while (i < len && o + 1 < outCap)
    {
        int n = src[i++];
        int k;
        if (n <= 0) break;
        for (k = 0; k < n && i < len && o + 1 < outCap; k++, i++)
            out[o++] = (char)(unsigned char)~src[i];
    }
    out[o] = 0;
}

static unsigned short NextKeep(unsigned short last)
{
    return last >= 65534 ? 0 : (unsigned short)(last + 1);
}

static unsigned short AdvanceKeep(unsigned short last, int steps)
{
    while (steps-- > 0) last = NextKeep(last);
    return last;
}

static void SessionDecrypt(const unsigned char *src, int len, int sessionId, unsigned char *plain)
{
    unsigned char key = (unsigned char)(sessionId & 0xFF);
    unsigned char mode = (unsigned char)(((sessionId >> 6) & 0xFF) & 0x03);
    int i;
    for (i = 0; i < len; i++)
    {
        unsigned char b = src[i];
        switch (mode)
        {
        case 0: b = (unsigned char)(b - (key + 0x40)); break;
        case 1: b = (unsigned char)(b + (key + 0x40)); break;
        case 2: b = (unsigned char)((b - (key + 0x40)) ^ 0xC3); break;
        default: b = (unsigned char)((b + (key + 0x40)) ^ 0xC3); break;
        }
        plain[i] = b;
    }
}

/* Same packed-mode index skip as Utf8WorldDecoder.DecryptPrivate. */
static void DecryptPrivatePiece(const unsigned char *str, int strLen, char *out, int outCap)
{
    static const char alphabet[] = " -.0123456789n";
    int count, o = 0;
    for (count = 0; count < strLen; count++)
    {
        if (str[count] <= 0x7A)
        {
            int n = str[count];
            int i;
            for (i = 0; i < n; i++)
            {
                unsigned char b = 255;
                count++;
                if (count < strLen) b = (unsigned char)(str[count] ^ 0xFF);
                if (o + 1 < outCap) out[o++] = (char)b;
            }
        }
        else
        {
            int n = str[count] & 0x7F;
            int i;
            for (i = 0; i < n; i++)
            {
                unsigned char packed = 0;
                int high, low;
                count++;
                if (count < strLen) packed = str[count];
                high = (packed & 0xF0) >> 4;
                low = packed & 0x0F;
                if (high != 0 && high != 0xF)
                {
                    if (high >= 1 && high <= 14 && o + 1 < outCap) out[o++] = alphabet[high - 1];
                    i++;
                }
                if (low != 0 && low != 0xF)
                {
                    if (low >= 1 && low <= 14 && o + 1 < outCap) out[o++] = alphabet[low - 1];
                }
            }
        }
    }
    out[o] = 0;
}

static int DecodeClientPackets(const unsigned char *src, int len, int sessionId, char packets[][512], int maxPackets)
{
    unsigned char plain[2048];
    int i = 0, count = 0;
    if (len <= 0 || len > (int)sizeof(plain)) return -1;
    SessionDecrypt(src, len, sessionId, plain);
    while (i < len && count < maxPackets)
    {
        int start = i;
        while (i < len && plain[i] != 0xFF) i++;
        if (i > start)
        {
            DecryptPrivatePiece(plain + start, i - start, packets[count], 512);
            count++;
        }
        if (i >= len) break;
        i++;
    }
    return count;
}

static int EncryptClientPacket(const char *plain, int sessionId, unsigned char *out, int outCap)
{
    unsigned char body[2048];
    int bodyLen = 0;
    int i = 0;
    int plainLen = (int)strlen(plain);
    unsigned char key = (unsigned char)(sessionId & 0xFF);
    unsigned char mode = (unsigned char)(((sessionId >> 6) & 0xFF) & 0x03);
    while (i < plainLen)
    {
        int chunk = plainLen - i;
        int k;
        if (chunk > 0x7A) chunk = 0x7A;
        if (bodyLen + 1 + chunk + 1 >= (int)sizeof(body)) return 0;
        body[bodyLen++] = (unsigned char)chunk;
        for (k = 0; k < chunk; k++)
            body[bodyLen++] = (unsigned char)(plain[i++] ^ 0xFF);
    }
    body[bodyLen++] = 0xFF;
    if (bodyLen > outCap) return 0;
    for (i = 0; i < bodyLen; i++)
    {
        unsigned char b = body[i];
        switch (mode)
        {
        case 0: b = (unsigned char)(b + (key + 0x40)); break;
        case 1: b = (unsigned char)(b - (key + 0x40)); break;
        case 2: b = (unsigned char)(((b ^ 0xC3) + (key + 0x40))); break;
        default: b = (unsigned char)(((b ^ 0xC3) - (key + 0x40))); break;
        }
        out[i] = b;
    }
    return bodyLen;
}

static void DecryptPrivateOnly(const unsigned char *src, int len, char *out, int outCap)
{
    static const char alphabet[] = " -.0123456789n";
    int i = 0, o = 0;
    while (i < len && o + 1 < outCap)
    {
        unsigned char c = src[i++];
        int k;
        if (c <= 0x7A)
        {
            for (k = 0; k < c && i < len && o + 1 < outCap; k++)
                out[o++] = (char)(src[i++] ^ 0xFF);
        }
        else
        {
            int count = c & 0x7F;
            for (k = 0; k < count && i < len; k++)
            {
                unsigned char packed = src[i++];
                int high = (packed & 0xF0) >> 4;
                int low = packed & 0x0F;
                if (high != 0 && high != 0xF && o + 1 < outCap) out[o++] = alphabet[high - 1];
                if (low != 0 && low != 0xF && o + 1 < outCap) out[o++] = alphabet[low - 1];
            }
        }
    }
    out[o] = 0;
}

static void RememberSessionFromFirstPacket(const unsigned char *src, int len)
{
    unsigned char raw[256];
    char plain[128];
    char line[160];
    int end = -1;
    int i;
    int sessionId = 0;
    unsigned int keep = 0;
    if (g_sessionKnown || len < 3) return;
    for (i = 0; i < len; i++)
    {
        if (src[i] == 0x0E) { end = i; break; }
    }
    if (end <= 1 || end >= (int)sizeof(raw))
    {
        sprintf(line, "session packet has no 0x0E end, len=%d", len);
        Log(line);
        return;
    }
    for (i = 0; i < end; i++) raw[i] = (unsigned char)(src[i] - 0x0F);
    /* First world packet is only private-encrypted. Its first byte is often above 0x7A. */
    DecryptPrivateOnly(raw, end, plain, sizeof(plain));
    if (sscanf(plain, "%u %d", &keep, &sessionId) == 2)
    {
        g_keepAlive = (unsigned short)keep;
        g_sessionId = sessionId;
        g_sessionKnown = 1;
        sprintf(line, "session key captured id=%d keep=%u", sessionId, keep);
        Log(line);
    }
    else
    {
        sprintf(line, "session parse failed plain=%s", plain);
        Log(line);
    }
}

static int RewriteClientSend(const unsigned char *src, int len, unsigned char *out, int outCap)
{
    char packets[8][512];
    int count = DecodeClientPackets(src, len, g_sessionId, packets, 8);
    int i, used = 0;
    if (count <= 0) return -1;
    for (i = 0; i < count; i++)
    {
        unsigned int keep = 0;
        char rebuilt[512];
        char *rest;
        unsigned char enc[640];
        int n;
        unsigned short sent;
        if (sscanf(packets[i], "%u", &keep) != 1 || keep > 65534) return -1;
        sent = AdvanceKeep((unsigned short)keep, g_injected);
        rest = strchr(packets[i], ' ');
        sprintf(rebuilt, "%u%s", (unsigned)sent, rest ? rest : "");
        n = EncryptClientPacket(rebuilt, g_sessionId, enc, sizeof(enc));
        if (n <= 0 || used + n > outCap) return -1;
        memcpy(out + used, enc, n);
        used += n;
        g_keepAlive = sent;
    }
    return used;
}

static void RememberKeepAlive(const unsigned char *src, int len)
{
    char packets[8][512];
    int count;
    unsigned int keep = 0;
    if (!g_sessionKnown) return;
    count = DecodeClientPackets(src, len, g_sessionId, packets, 8);
    if (count > 0 && sscanf(packets[count - 1], "%u", &keep) == 1 && keep <= 65534)
        g_keepAlive = (unsigned short)keep;
}

static void SendUi(const char *action, int line)
{
    char plain[96];
    unsigned char enc[256];
    int n;
    SOCKET s;
    EnterCriticalSection(&g_lock);
    s = g_world;
    if (!g_sessionKnown || s == INVALID_SOCKET || !g_send)
    {
        LeaveCriticalSection(&g_lock);
        return;
    }
    /* 插入的封包會佔用下一個存活序號。之後客戶端封包要一併往後推，否則伺服器會斷線。 */
    g_keepAlive = NextKeep(g_keepAlive);
    g_injected++;
    if (line > 0) sprintf(plain, "%u $NsUi %s %d", (unsigned)g_keepAlive, action, line);
    else sprintf(plain, "%u $NsUi %s", (unsigned)g_keepAlive, action);
    n = EncryptClientPacket(plain, g_sessionId, enc, sizeof(enc));
    if (n > 0) g_send(s, (const char *)enc, n, 0);
    LeaveCriticalSection(&g_lock);
}

static void CaretToText(char *s)
{
    for (; *s; s++) if (*s == '^') *s = ' ';
}

static void ParseNsui(const char *text)
{
    char mode[16], gear[96], rows[1024];
    int locked = 0, count = 0, rare = 0;
    if (sscanf(text, "nsui %15s %d %d %d %95s %1023s", mode, &locked, &count, &rare, gear, rows) < 5)
        return;
    if (strcmp(mode, "close") == 0)
    {
        PostMessage(g_overlay ? g_overlay : HWND_BROADCAST, WM_NSUI, 0, 0);
        return;
    }
    EnterCriticalSection(&g_lock);
    strncpy(g_mode, mode, sizeof(g_mode) - 1);
    strncpy(g_gear, gear, sizeof(g_gear) - 1);
    CaretToText(g_gear);
    g_locked = locked;
    g_rare = rare;
    g_count = count > MAX_ROWS ? MAX_ROWS : count;
    memset(g_names, 0, sizeof(g_names));
    if (strcmp(rows, "-") != 0)
    {
        char *ctx = NULL;
        char *row = strtok_s(rows, ";", &ctx);
        int i = 0;
        while (row && i < g_count)
        {
            char name[64] = {0};
            int level = 0, value = 0;
            if (sscanf(row, "%d,%d,%63s", &level, &value, name) >= 2)
            {
                g_levels[i] = level;
                g_values[i] = value;
                strncpy(g_names[i], name, sizeof(g_names[i]) - 1);
                CaretToText(g_names[i]);
            }
            i++;
            row = strtok_s(NULL, ";", &ctx);
        }
        g_count = i;
    }
    LeaveCriticalSection(&g_lock);
    if (g_overlay) PostMessage(g_overlay, WM_NSUI, 1, 0);
}

static void ObserveServerBytes(const char *buf, int len)
{
    int i;
    if (len <= 0) return;
    if (g_rxLen + len > (int)sizeof(g_rx)) g_rxLen = 0;
    memcpy(g_rx + g_rxLen, buf, len);
    g_rxLen += len;
    i = 0;
    while (i < g_rxLen)
    {
        int start = i;
        char plain[2048];
        while (i < g_rxLen && g_rx[i] != 0xFF) i++;
        if (i >= g_rxLen) break;
        DecodeServerPacket(g_rx + start, i - start, plain, sizeof(plain));
        if (g_loggedPackets < 12)
        {
            char line[160];
            char head[48];
            int h = 0;
            while (plain[h] && plain[h] != ' ' && h < 40) { head[h] = plain[h]; h++; }
            head[h] = 0;
            sprintf(line, "world packet %s", head);
            Log(line);
            g_loggedPackets++;
        }
        if (strncmp(plain, "nsui ", 5) == 0) ParseNsui(plain);
        /* Hello is an in-game command. Sending it on the character list is refused. */
        if (strncmp(plain, "stat ", 5) == 0 || strncmp(plain, "c_info ", 7) == 0) g_inGame = 1;
        if (!g_helloSent && g_sessionKnown && g_inGame)
        {
            g_helloSent = 1;
            Log("sending hello");
            SendUi("hello", 0);
        }
        i++;
    }
    if (i > 0)
    {
        memmove(g_rx, g_rx + i, g_rxLen - i);
        g_rxLen -= i;
    }
}

static int WINAPI HookRecv(SOCKET s, char *buf, int len, int flags)
{
    int n = g_recv(s, buf, len, flags);
    if (n > 0 && IsWorld(s))
    {
        EnterCriticalSection(&g_lock);
        NoteWorldSocket(s);
        LeaveCriticalSection(&g_lock);
        ObserveServerBytes(buf, n);
    }
    return n;
}

static int WINAPI HookWSARecv(SOCKET s, LPWSABUF bufs, DWORD count, LPDWORD recvd, LPDWORD flags,
    LPWSAOVERLAPPED overlapped, LPWSAOVERLAPPED_COMPLETION_ROUTINE completion)
{
    int r = g_wsaRecv(s, bufs, count, recvd, flags, overlapped, completion);
    if (r == 0 && recvd && *recvd > 0 && IsWorld(s) && bufs && count > 0 && bufs[0].buf)
    {
        EnterCriticalSection(&g_lock);
        NoteWorldSocket(s);
        LeaveCriticalSection(&g_lock);
        ObserveServerBytes(bufs[0].buf, (int)*recvd);
    }
    else if (r != 0 && IsWorld(s) && overlapped)
    {
        Log("world WSARecv pending or failed");
    }
    return r;
}

static int WINAPI HookSend(SOCKET s, const char *buf, int len, int flags)
{
    unsigned char rewritten[4096];
    int rewrittenLen = 0;
    int result;
    if (len <= 0 || !IsWorld(s)) return g_send(s, buf, len, flags);

    EnterCriticalSection(&g_lock);
    NoteWorldSocket(s);
    if (!g_sessionKnown)
    {
        char line[80];
        sprintf(line, "world send len=%d first=%02X", len, (unsigned char)buf[0]);
        Log(line);
        RememberSessionFromFirstPacket((const unsigned char *)buf, len);
        result = g_send(s, buf, len, flags);
        LeaveCriticalSection(&g_lock);
        return result;
    }

    {
        char packets[8][512];
        char line[180];
        int count = DecodeClientPackets((const unsigned char *)buf, len, g_sessionId, packets, 8);
        if (count > 0 && g_loggedPackets < 40)
        {
            sprintf(line, "client packet %s", packets[0]);
            Log(line);
            g_loggedPackets++;
        }
        else if (count <= 0 && g_loggedPackets < 40)
        {
            sprintf(line, "client decode failed len=%d", len);
            Log(line);
            g_loggedPackets++;
        }
    }

    if (g_injected > 0)
    {
        rewrittenLen = RewriteClientSend((const unsigned char *)buf, len, rewritten, sizeof(rewritten));
        if (rewrittenLen <= 0)
        {
            Log("client rewrite failed");
            result = g_send(s, buf, len, flags);
            LeaveCriticalSection(&g_lock);
            return result;
        }
        result = g_send(s, (const char *)rewritten, rewrittenLen, flags);
        LeaveCriticalSection(&g_lock);
        return result;
    }

    RememberKeepAlive((const unsigned char *)buf, len);
    result = g_send(s, buf, len, flags);
    LeaveCriticalSection(&g_lock);
    return result;
}

static BOOL CALLBACK FindGame(HWND hwnd, LPARAM pid)
{
    DWORD windowPid = 0;
    GetWindowThreadProcessId(hwnd, &windowPid);
    if (windowPid == (DWORD)pid && IsWindowVisible(hwnd) && GetWindow(hwnd, GW_OWNER) == NULL)
    {
        g_game = hwnd;
        return FALSE;
    }
    return TRUE;
}

static void DrawCp(HDC dc, UINT cp, const char *text, RECT *rc, UINT format)
{
    wchar_t wide[256];
    MultiByteToWideChar(cp, 0, text, -1, wide, 256);
    DrawTextW(dc, wide, -1, rc, format);
}

static void DrawUtf8(HDC dc, const char *text, RECT *rc, UINT format)
{
    DrawCp(dc, CP_UTF8, text, rc, format);
}

static void DrawButton(HDC dc, RECT rc, const char *label, COLORREF fill)
{
    HBRUSH brush = CreateSolidBrush(fill);
    FillRect(dc, &rc, brush);
    DeleteObject(brush);
    SetBkMode(dc, TRANSPARENT);
    SetTextColor(dc, RGB(240, 230, 200));
    DrawUtf8(dc, label, &rc, DT_CENTER | DT_VCENTER | DT_SINGLELINE);
}

static RECT RowRect(int index)
{
    RECT rc = { 16, 78 + index * 28, 430, 104 + index * 28 };
    return rc;
}

static RECT LockRect(int index)
{
    RECT rc = { 438, 78 + index * 28, 530, 104 + index * 28 };
    return rc;
}

static LRESULT CALLBACK OverlayProc(HWND hwnd, UINT msg, WPARAM wp, LPARAM lp)
{
    switch (msg)
    {
    case WM_NSUI:
        if (wp == 0) ShowWindow(hwnd, SW_HIDE);
        else
        {
            ShowWindow(hwnd, SW_SHOW);
            InvalidateRect(hwnd, NULL, TRUE);
        }
        return 0;
    case WM_PAINT:
    {
        PAINTSTRUCT ps;
        HDC dc = BeginPaint(hwnd, &ps);
        RECT client;
        char title[160];
        int i;
        GetClientRect(hwnd, &client);
        FillRect(dc, &client, (HBRUSH)GetStockObject(BLACK_BRUSH));
        SelectObject(dc, g_font);
        SetBkMode(dc, TRANSPARENT);
        SetTextColor(dc, RGB(232, 196, 96));
        sprintf(title, "R%d", g_rare);
        {
            RECT tr = { 12, 8, 400, 32 };
            RECT gr = { 280, 8, 540, 32 };
            DrawUtf8(dc, strcmp(g_mode, "rarify") == 0 ? "沖裝條件" : "鎖定盾效", &tr, DT_LEFT | DT_VCENTER | DT_SINGLELINE);
            DrawCp(dc, 950, g_gear, &gr, DT_RIGHT | DT_VCENTER | DT_SINGLELINE);
        }
        SetTextColor(dc, RGB(210, 210, 210));
        {
            RECT ir = { 12, 34, 540, 70 };
            DrawUtf8(dc, strcmp(g_mode, "rarify") == 0
                ? "先鎖定要保留的盾效，再按開始強化。鎖定會消耗單條鎖定捲軸。"
                : "選擇一條盾效鎖定。鎖定後，傳奇覺醒只重洗這一條。",
                &ir, DT_LEFT | DT_WORDBREAK);
        }
        for (i = 0; i < g_count; i++)
        {
            char line[128];
            RECT rr = RowRect(i);
            RECT lr = LockRect(i);
            sprintf(line, "%d.  %s  %d", i + 1, g_names[i], g_values[i]);
            SetTextColor(dc, g_locked == i + 1 ? RGB(120, 220, 140) : RGB(230, 230, 230));
            DrawCp(dc, 950, line, &rr, DT_LEFT | DT_VCENTER | DT_SINGLELINE);
            if (g_locked == i + 1) DrawButton(dc, lr, "已鎖定", RGB(40, 80, 48));
            else if (g_locked == 0) DrawButton(dc, lr, "鎖定", RGB(72, 56, 28));
            else DrawButton(dc, lr, "保護中", RGB(48, 48, 48));
        }
        if (strcmp(g_mode, "rarify") == 0)
        {
            RECT start = { 120, 78 + MAX_ROWS * 28 + 8, 250, 110 + MAX_ROWS * 28 + 8 };
            RECT cancel = { 270, 78 + MAX_ROWS * 28 + 8, 400, 110 + MAX_ROWS * 28 + 8 };
            DrawButton(dc, start, "開始強化", RGB(96, 64, 24));
            DrawButton(dc, cancel, "取消", RGB(64, 40, 40));
        }
        else
        {
            RECT unlock = { 120, 78 + MAX_ROWS * 28 + 8, 250, 110 + MAX_ROWS * 28 + 8 };
            RECT cancel = { 270, 78 + MAX_ROWS * 28 + 8, 400, 110 + MAX_ROWS * 28 + 8 };
            DrawButton(dc, unlock, "解除鎖定", RGB(48, 64, 88));
            DrawButton(dc, cancel, "取消", RGB(64, 40, 40));
        }
        EndPaint(hwnd, &ps);
        return 0;
    }
    case WM_LBUTTONDOWN:
    {
        int x = (short)LOWORD(lp);
        int y = (short)HIWORD(lp);
        int i;
        for (i = 0; i < g_count; i++)
        {
            RECT lr = LockRect(i);
            if (x >= lr.left && x <= lr.right && y >= lr.top && y <= lr.bottom && g_locked == 0)
            {
                SendUi("lock", i + 1);
                return 0;
            }
        }
        if (y >= 78 + MAX_ROWS * 28 + 8 && y <= 110 + MAX_ROWS * 28 + 8)
        {
            if (x >= 120 && x <= 250)
            {
                if (strcmp(g_mode, "rarify") == 0) SendUi("start", 0);
                else SendUi("unlock", 0);
            }
            else if (x >= 270 && x <= 400) SendUi("cancel", 0);
        }
        return 0;
    }
    case WM_TIMER:
        if (g_game)
        {
            RECT rc;
            GetWindowRect(g_game, &rc);
            SetWindowPos(hwnd, HWND_TOP, rc.left + 180, rc.top + 120, 560, 78 + MAX_ROWS * 28 + 52, SWP_NOACTIVATE);
        }
        return 0;
    }
    return DefWindowProc(hwnd, msg, wp, lp);
}

static DWORD WINAPI UiThread(LPVOID unused)
{
    WNDCLASSA wc;
    MSG msg;
    (void)unused;
    memset(&wc, 0, sizeof(wc));
    wc.lpfnWndProc = OverlayProc;
    wc.hInstance = GetModuleHandle(NULL);
    wc.lpszClassName = "NosCoreUiOverlay";
    wc.hCursor = LoadCursor(NULL, IDC_ARROW);
    RegisterClassA(&wc);
    g_font = CreateFontA(16, 0, 0, 0, FW_NORMAL, 0, 0, 0, DEFAULT_CHARSET, 0, 0, 0, 0, "Microsoft JhengHei");
    g_overlay = CreateWindowExA(WS_EX_TOPMOST | WS_EX_TOOLWINDOW, "NosCoreUiOverlay", "NosCore UI",
        WS_POPUP | WS_BORDER, 200, 160, 560, 420, NULL, NULL, wc.hInstance, NULL);
    SetTimer(g_overlay, 1, 250, NULL);
    while (GetMessage(&msg, NULL, 0, 0) > 0)
    {
        TranslateMessage(&msg);
        DispatchMessage(&msg);
    }
    return 0;
}

static DWORD WINAPI HookThread(LPVOID unused)
{
    HMODULE ws;
    int tries;
    (void)unused;
    for (tries = 0; tries < 80; tries++)
    {
        ws = GetModuleHandleA("ws2_32.dll");
        if (ws) break;
        Sleep(100);
    }
    if (!ws) { Log("ws2_32 missing"); return 0; }
    g_recv = (RecvFn)GetProcAddress(ws, "recv");
    g_send = (SendFn)GetProcAddress(ws, "send");
    g_wsaRecv = (WsaRecvFn)GetProcAddress(ws, "WSARecv");
    if (!g_recv || !g_send || !g_wsaRecv) { Log("recv/send missing"); return 0; }
    /* utf8text patches recv after launch; wait until its jump is in place, then wrap it. */
    for (tries = 0; tries < 80; tries++)
    {
        if (((BYTE *)g_recv)[0] == 0xE9) break;
        Sleep(100);
    }
    if (!Hook((void *)g_recv, (void *)HookRecv, g_recvStolen, &g_recvTramp)) { Log("recv hook failed"); return 0; }
    g_recv = (RecvFn)g_recvTramp;
    if (!Hook((void *)g_send, (void *)HookSend, g_sendStolen, &g_sendTramp)) { Log("send hook failed"); return 0; }
    g_send = (SendFn)g_sendTramp;
    /* Client reads through wsock32.recv, which calls WSARecv rather than recv. */
    if (!Hook((void *)g_wsaRecv, (void *)HookWSARecv, g_wsaRecvStolen, &g_wsaRecvTramp)) { Log("WSARecv hook failed"); return 0; }
    g_wsaRecv = (WsaRecvFn)g_wsaRecvTramp;
    Log("hooks ready");
    for (;;)
    {
        g_game = NULL;
        EnumWindows(FindGame, (LPARAM)GetCurrentProcessId());
        Sleep(1000);
    }
    return 0;
}

BOOL WINAPI DllMain(HINSTANCE inst, DWORD reason, LPVOID reserved)
{
    char dir[MAX_PATH];
    (void)reserved;
    if (reason == DLL_PROCESS_ATTACH)
    {
        DisableThreadLibraryCalls(inst);
        InitializeCriticalSection(&g_lock);
        GetModuleFileNameA(inst, dir, MAX_PATH);
        {
            char *slash = strrchr(dir, '\\');
            if (slash) *slash = 0;
        }
        sprintf(g_logPath, "%s\\noscore_ui.log", dir);
        Log("dll attach");
        CreateThread(NULL, 0, UiThread, NULL, 0, NULL);
        CreateThread(NULL, 0, HookThread, NULL, 0, NULL);
    }
    return TRUE;
}
