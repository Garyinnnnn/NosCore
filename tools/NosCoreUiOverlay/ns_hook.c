#include "ns_plugin.h"

RecvFn g_recv;
SendFn g_send;
WsaRecvFn g_wsaRecv;
int g_loggedPackets;

static BYTE g_recvStolen[16];
static BYTE g_sendStolen[16];
static BYTE g_wsaRecvStolen[16];
static void *g_recvTramp;
static void *g_sendTramp;
static void *g_wsaRecvTramp;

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

void ObserveServerBytes(const char *buf, int len)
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
        char plain[12288];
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
        if (strncmp(plain, "inv ", 4) == 0 || strncmp(plain, "ivn ", 4) == 0) NsItemsObserve(plain);
        if (strncmp(plain, "e_info ", 7) == 0) NsItemsObserveEInfo(plain);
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
        n = NsStripSilentEInfo(buf, n);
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
        *recvd = (DWORD)NsStripSilentEInfo(bufs[0].buf, (int)*recvd);
    }
    else if (r != 0 && IsWorld(s) && overlapped)
    {
        Log("world WSARecv pending or failed");
    }
    return r;
}

/* 遊戲以 send 回傳值判斷是否送完。改寫後長度若變短，客戶端會把原密文尾巴再送一次，伺服器就會判定 keepalive 錯亂。 */
static int SendWorldBytes(SOCKET s, const char *buf, int len, int flags)
{
    int sent = 0;
    while (sent < len)
    {
        int n = g_send(s, buf + sent, len - sent, flags);
        if (n <= 0) return n == 0 ? sent : n;
        sent += n;
    }
    return sent;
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
        char line[220];
        int count = DecodeClientPackets((const unsigned char *)buf, len, g_sessionId, packets, 8);
        if (count > 0 && g_loggedPackets < 400)
        {
            _snprintf(line, sizeof(line), "client packet %s", packets[0]);
            line[sizeof(line) - 1] = 0;
            Log(line);
            g_loggedPackets++;
        }
        if (count > 0)
        {
            int pi;
            for (pi = 0; pi < count; pi++) NsBagPickObserveClient(packets[pi]);
        }
        else if (count <= 0 && g_loggedPackets < 400)
        {
            _snprintf(line, sizeof(line), "client decode failed len=%d", len);
            line[sizeof(line) - 1] = 0;
            Log(line);
            g_loggedPackets++;
        }
    }

    {
        int pickedSlot = -1;
        rewrittenLen = NsBagPickFilterSend((const unsigned char *)buf, len, rewritten, sizeof(rewritten), &pickedSlot);
        if (rewrittenLen < 0)
        {
            /* 改寫失敗時仍送出原包，避免丟掉序號後被伺服器踢線。 */
            Log("bag pick rewrite failed");
            rewrittenLen = 0;
        }
        if (rewrittenLen > 0)
        {
            char line[120];
            result = SendWorldBytes(s, (const char *)rewritten, rewrittenLen, flags);
            _snprintf(line, sizeof(line), "bag pick replace orig=%d out=%d sent=%d slot=%d keep=%u inj=%d",
                len, rewrittenLen, result, pickedSlot, (unsigned)g_keepAlive, g_injected);
            line[sizeof(line) - 1] = 0;
            Log(line);
            /* 先讓被替換的原序號到達伺服器，再注入選裝。 */
            if (result == rewrittenLen && pickedSlot >= 0) NsSelectGearSlot(pickedSlot);
            LeaveCriticalSection(&g_lock);
            /* 回報遊戲原本的長度，避免它重送被吞掉的密文尾巴。 */
            return result == rewrittenLen ? len : result;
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
        result = SendWorldBytes(s, (const char *)rewritten, rewrittenLen, flags);
        LeaveCriticalSection(&g_lock);
        /* 序號位數變長時改寫包會比原包長；仍回報原長度，避免客戶端重送。 */
        return result == rewrittenLen ? len : result;
    }

    RememberKeepAlive((const unsigned char *)buf, len);
    result = g_send(s, buf, len, flags);
    LeaveCriticalSection(&g_lock);
    return result;
}

DWORD WINAPI HookThread(LPVOID unused)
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
    NsTextHookInstall();
    Log("hooks ready");
    for (;;)
    {
        NsGameWndRefresh();
        Sleep(1000);
    }
    return 0;
}
