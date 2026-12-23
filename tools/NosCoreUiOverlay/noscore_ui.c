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
static unsigned char g_rx[16384];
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
static int g_lockScrolls;
static int g_unlockScrolls;
static int g_tab;
static int g_pick;
static int g_levels[MAX_ROWS];
static int g_values[MAX_ROWS];
static char g_names[MAX_ROWS][96];
static char g_logPath[MAX_PATH];
static char g_iniPath[MAX_PATH];
static int g_rareLock;
static int g_targetRare;
static int g_match[5];
static int g_condLevel[5][MAX_ROWS];
static int g_condType[5][MAX_ROWS];
static int g_condValue[5][MAX_ROWS];
static int g_poolCount;
static int g_poolType[64];
static char g_poolName[64][96];
static int g_editRow;
static int g_poolOffset;
static int g_targetMenu;
static int g_editMatch;
static char g_matchDraft[8];
static int g_editValueRow;
static char g_valueDraft[8];
static BYTE g_keyWas[256];
static int g_editFresh;
static int g_dragging;
static int g_dragDx;
static int g_dragDy;
static int g_hasOffset;
static int g_offX;
static int g_offY;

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

static void SendUiText(const char *command)
{
    char plain[160];
    unsigned char enc[320];
    int n;
    SOCKET s;
    EnterCriticalSection(&g_lock);
    s = g_world;
    if (!g_sessionKnown || s == INVALID_SOCKET || !g_send)
    {
        LeaveCriticalSection(&g_lock);
        return;
    }
    /* Injected packets consume the next keepalive serial, so later client packets must shift. */
    g_keepAlive = NextKeep(g_keepAlive);
    g_injected++;
    sprintf(plain, "%u %s", (unsigned)g_keepAlive, command);
    n = EncryptClientPacket(plain, g_sessionId, enc, sizeof(enc));
    if (n > 0) g_send(s, (const char *)enc, n, 0);
    LeaveCriticalSection(&g_lock);
}

static void SendUi(const char *action, int line)
{
    char command[96];
    if (line > 0) sprintf(command, "$NsUi %s %d", action, line);
    else sprintf(command, "$NsUi %s", action);
    SendUiText(command);
}

static void SendUiPage(const char *action, int line, int page)
{
    char command[96];
    sprintf(command, "$NsUi %s %d %d", action, line, page);
    SendUiText(command);
}

static void SendCondition(int page, int row)
{
    char command[128];
    int value = g_condValue[page][row];
    sprintf(command, "$NsUi set %d %d %d %d %d", row, page, g_condLevel[page][row], g_condType[page][row], value);
    SendUiText(command);
}

static void CaretToText(char *s)
{
    for (; *s; s++) if (*s == '^') *s = ' ';
}

static int ParseRow(char *row, int *level, int *value, char *name, int nameLen)
{
    char *first;
    char *second;
    first = strchr(row, ',');
    if (!first) return 0;
    second = strchr(first + 1, ',');
    if (!second) return 0;
    *level = atoi(row);
    *value = atoi(first + 1);
    strncpy(name, second + 1, nameLen - 1);
    name[nameLen - 1] = 0;
    return 1;
}

static char *NextToken(char **cursor)
{
    char *start;
    while (**cursor == ' ') (*cursor)++;
    if (!**cursor) return NULL;
    start = *cursor;
    while (**cursor && **cursor != ' ') (*cursor)++;
    if (**cursor)
    {
        **cursor = 0;
        (*cursor)++;
    }
    return start;
}

static void ParseConditions(char *text)
{
    char *ctx = NULL;
    char *item;
    int p;
    int r;
    memset(g_condLevel, 0, sizeof(g_condLevel));
    memset(g_condType, 0, sizeof(g_condType));
    for (p = 0; p < 5; p++)
        for (r = 0; r < MAX_ROWS; r++)
            g_condValue[p][r] = -1;
    if (!text || !text[0] || strcmp(text, "-") == 0) return;
    item = strtok_s(text, ";", &ctx);
    while (item)
    {
        int page = 0, row = 0, level = 0, type = 0, value = -1;
        if (sscanf(item, "%d,%d,%d,%d,%d", &page, &row, &level, &type, &value) == 5
            && page >= 0 && page < 5 && row >= 0 && row < MAX_ROWS)
        {
            g_condLevel[page][row] = level;
            g_condType[page][row] = type;
            g_condValue[page][row] = value;
        }
        item = strtok_s(NULL, ";", &ctx);
    }
}

static void ParseMatches(char *text)
{
    int i;
    for (i = 0; i < 5; i++) g_match[i] = 0;
    if (!text || !text[0] || strcmp(text, "-") == 0) return;
    sscanf(text, "%d,%d,%d,%d,%d", &g_match[0], &g_match[1], &g_match[2], &g_match[3], &g_match[4]);
}

static void ParsePool(char *text)
{
    char *ctx = NULL;
    char *item;
    g_poolCount = 0;
    if (!text || !text[0] || strcmp(text, "-") == 0) return;
    item = strtok_s(text, ";", &ctx);
    while (item && g_poolCount < 64)
    {
        char *comma = strchr(item, ',');
        if (comma)
        {
            *comma = 0;
            g_poolType[g_poolCount] = atoi(item);
            strncpy(g_poolName[g_poolCount], comma + 1, sizeof(g_poolName[0]) - 1);
            g_poolName[g_poolCount][sizeof(g_poolName[0]) - 1] = 0;
            CaretToText(g_poolName[g_poolCount]);
            g_poolCount++;
        }
        item = strtok_s(NULL, ";", &ctx);
    }
}

static const char *PoolName(int type)
{
    int i;
    for (i = 0; i < g_poolCount; i++)
        if (g_poolType[i] == type) return g_poolName[i];
    return "選擇盾效";
}

static void ParseNsui(const char *text)
{
    char buf[8192];
    char *cursor;
    char *tok[14];
    int n = 0;
    int locked, count, rare, lockScrolls, unlockScrolls, rareLock, targetRare;
    strncpy(buf, text, sizeof(buf) - 1);
    buf[sizeof(buf) - 1] = 0;
    cursor = buf;
    while (n < 14)
    {
        tok[n] = NextToken(&cursor);
        if (!tok[n]) break;
        n++;
    }
    if (n < 2 || strcmp(tok[0], "nsui") != 0) return;
    if (strcmp(tok[1], "close") == 0)
    {
        PostMessage(g_overlay ? g_overlay : HWND_BROADCAST, WM_NSUI, 0, 0);
        return;
    }
    /* nsui mode locked count rare lockScrolls unlockScrolls rareLock targetRare gear rows conditions matches pool */
    if (n < 13) return;
    locked = atoi(tok[2]);
    count = atoi(tok[3]);
    rare = atoi(tok[4]);
    lockScrolls = atoi(tok[5]);
    unlockScrolls = atoi(tok[6]);
    rareLock = atoi(tok[7]);
    targetRare = atoi(tok[8]);
    EnterCriticalSection(&g_lock);
    strncpy(g_mode, tok[1], sizeof(g_mode) - 1);
    g_mode[sizeof(g_mode) - 1] = 0;
    strncpy(g_gear, tok[9], sizeof(g_gear) - 1);
    g_gear[sizeof(g_gear) - 1] = 0;
    CaretToText(g_gear);
    g_locked = locked;
    g_rare = rare;
    g_lockScrolls = lockScrolls;
    g_unlockScrolls = unlockScrolls;
    g_rareLock = rareLock;
    g_targetRare = targetRare;
    if (g_targetRare < 0) g_targetRare = 0;
    if (g_targetRare > 8) g_targetRare = 8;
    g_count = count > MAX_ROWS ? MAX_ROWS : count;
    g_pick = 0;
    g_editRow = -1;
    g_targetMenu = 0;
    /* Refresh keeps the tab the player is editing. First open still follows the packet mode. */
    if (strcmp(tok[1], "refresh") != 0)
        g_tab = strcmp(tok[1], "shield") == 0 ? 5 : 0;
    memset(g_names, 0, sizeof(g_names));
    memset(g_levels, 0, sizeof(g_levels));
    memset(g_values, 0, sizeof(g_values));
    if (tok[10][0] && strcmp(tok[10], "-") != 0)
    {
        char *ctx = NULL;
        char *row = strtok_s(tok[10], ";", &ctx);
        int i = 0;
        while (row && i < g_count)
        {
            char name[96] = {0};
            int level = 0, value = 0;
            if (ParseRow(row, &level, &value, name, sizeof(name)))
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
    ParseConditions(tok[11]);
    ParseMatches(tok[12]);
    ParsePool(n > 13 ? tok[13] : "-");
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
        char plain[8192];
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

static HWND g_gameCandidate;
static int g_gameArea;

static BOOL CALLBACK FindGame(HWND hwnd, LPARAM pid)
{
    DWORD windowPid = 0;
    RECT rc;
    int area;
    char cls[64];
    GetWindowThreadProcessId(hwnd, &windowPid);
    if (windowPid != (DWORD)pid || !IsWindowVisible(hwnd) || GetWindow(hwnd, GW_OWNER) != NULL)
        return TRUE;
    /* Overlay is also a visible top-level window. Anchoring to it makes the timer walk down-right. */
    if (hwnd == g_overlay) return TRUE;
    if (GetClassNameA(hwnd, cls, sizeof(cls)) > 0 && strcmp(cls, "NosCoreUiOverlay") == 0)
        return TRUE;
    if (!GetWindowRect(hwnd, &rc)) return TRUE;
    area = (rc.right - rc.left) * (rc.bottom - rc.top);
    if (area > g_gameArea)
    {
        g_gameArea = area;
        g_gameCandidate = hwnd;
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

#define WIN_W 700
#define WIN_H 530
#define TAB_SHIELD 5
#define TAB_RARELOCK 6
#define TAB_COUNT 7

static int Hit(RECT rc, int x, int y)
{
    return x >= rc.left && x <= rc.right && y >= rc.top && y <= rc.bottom;
}

static RECT TabRect(int index)
{
    RECT rc = { 8 + index * 96, 34, 100 + index * 96, 58 };
    return rc;
}

static RECT CloseRect(void)
{
    RECT rc = { WIN_W - 28, 6, WIN_W - 8, 26 };
    return rc;
}

static RECT PageRowRect(int index)
{
    RECT rc = { 36, 128 + index * 26, 620, 150 + index * 26 };
    return rc;
}

static RECT ShieldRowRect(int index)
{
    RECT rc = { 16, 128 + index * 26, 684, 152 + index * 26 };
    return rc;
}

static RECT ConfirmRect(void)
{
    RECT rc = { 16, 456, 150, 484 };
    return rc;
}

static RECT UnlockRect(void)
{
    RECT rc = { 160, 456, 294, 484 };
    return rc;
}

static RECT StartRect(void)
{
    RECT rc = { 420, 492, 550, 518 };
    return rc;
}

static RECT CancelRect(void)
{
    RECT rc = { 560, 492, 684, 518 };
    return rc;
}

static RECT TargetRect(void)
{
    RECT rc = { 12, 78, 180, 106 };
    return rc;
}

static RECT RareLockRect(void)
{
    RECT rc = { 12, 118, 180, 146 };
    return rc;
}

static RECT TargetOptionRect(int rare)
{
    RECT rc = { 190, 78 + rare * 24, 250, 100 + rare * 24 };
    return rc;
}

static int FilledOnTab(int tab)
{
    int i, n = 0;
    if (tab < 0 || tab > 4) return 0;
    for (i = 0; i < MAX_ROWS; i++) if (g_condType[tab][i] > 0) n++;
    return n;
}

static void CommitValueDraft(void);
static void CommitMatchDraft(void)
{
    int filled = FilledOnTab(g_tab);
    int value;
    if (!g_editMatch) return;
    g_editMatch = 0;
    g_editFresh = 0;
    if (filled <= 0)
    {
        SendUiPage("match", 0, g_tab);
        return;
    }
    if (!g_matchDraft[0])
    {
        /* Empty input keeps the previous K instead of sending a broken packet. */
        return;
    }
    value = atoi(g_matchDraft);
    if (value < 1) value = 1;
    if (value > filled) value = filled;
    SendUiPage("match", value, g_tab);
}

static void GrabKeyboard(HWND hwnd)
{
    DWORD gameThread = 0;
    DWORD ourThread = GetCurrentThreadId();
    if (g_game) gameThread = GetWindowThreadProcessId(g_game, NULL);
    if (gameThread && gameThread != ourThread) AttachThreadInput(ourThread, gameThread, TRUE);
    SetForegroundWindow(hwnd);
    SetActiveWindow(hwnd);
    SetFocus(hwnd);
    if (gameThread && gameThread != ourThread) AttachThreadInput(ourThread, gameThread, FALSE);
}

static void SyncKeyState(void)
{
    int vk;
    for (vk = 0; vk < 256; vk++)
        g_keyWas[vk] = (GetAsyncKeyState(vk) & 0x8000) ? 1 : 0;
}

static void BeginMatchEdit(HWND hwnd)
{
    int filled = FilledOnTab(g_tab);
    int shown;
    if (filled <= 0) return;
    if (g_editValueRow >= 0) CommitValueDraft();
    if (g_editMatch)
    {
        GrabKeyboard(hwnd);
        return;
    }
    g_editMatch = 1;
    shown = g_match[g_tab] > 0 ? g_match[g_tab] : filled;
    sprintf(g_matchDraft, "%d", shown);
    g_editFresh = 1;
    SyncKeyState();
    GrabKeyboard(hwnd);
}

static void CommitValueDraft(void)
{
    int value;
    if (g_editValueRow < 0 || g_tab < 0 || g_tab > 4) return;
    /* Empty min value means any roll, sent as -1. */
    if (!g_valueDraft[0]) value = -1;
    else
    {
        value = atoi(g_valueDraft);
        if (value < 0) value = -1;
        if (value > 1000) value = 1000;
    }
    g_condValue[g_tab][g_editValueRow] = value;
    SendCondition(g_tab, g_editValueRow);
    g_editValueRow = -1;
    g_valueDraft[0] = 0;
    g_editFresh = 0;
}

static void BeginValueEdit(HWND hwnd, int row)
{
    if (g_editMatch) CommitMatchDraft();
    if (g_editValueRow == row)
    {
        GrabKeyboard(hwnd);
        return;
    }
    if (g_editValueRow >= 0) CommitValueDraft();
    g_editValueRow = row;
    if (g_condValue[g_tab][row] >= 0) sprintf(g_valueDraft, "%d", g_condValue[g_tab][row]);
    else g_valueDraft[0] = 0;
    g_editFresh = 1;
    SyncKeyState();
    GrabKeyboard(hwnd);
}

static void CommitActiveEdits(void)
{
    if (g_editMatch) CommitMatchDraft();
    if (g_editValueRow >= 0) CommitValueDraft();
}

static void AppendDigit(char *draft, int cap, char digit)
{
    size_t n;
    if (g_editFresh)
    {
        draft[0] = 0;
        g_editFresh = 0;
    }
    n = strlen(draft);
    if ((int)n + 1 >= cap) return;
    draft[n] = digit;
    draft[n + 1] = 0;
}

static void BackspaceDraft(char *draft)
{
    size_t n = strlen(draft);
    if (n > 0) draft[n - 1] = 0;
    g_editFresh = 0;
}

static int KeyPressed(int vk)
{
    SHORT now = GetAsyncKeyState(vk);
    int down = (now & 0x8000) != 0;
    int pressed = (now & 0x0001) || (down && !g_keyWas[vk]);
    g_keyWas[vk] = down ? 1 : 0;
    return pressed;
}

static int EditDigitCap(void)
{
    return g_editMatch ? 2 : 4;
}

static void PollEditKeys(HWND hwnd)
{
    int vk;
    char *draft;
    int cap;
    int changed = 0;
    if (!g_editMatch && g_editValueRow < 0)
    {
        SyncKeyState();
        return;
    }
    /* Overlay already receives WM_CHAR when it owns focus; polling is the fallback. */
    if (GetFocus() == hwnd)
    {
        SyncKeyState();
        return;
    }
    draft = g_editMatch ? g_matchDraft : g_valueDraft;
    cap = EditDigitCap() + 1;
    if (KeyPressed(VK_RETURN) || KeyPressed(VK_ESCAPE))
    {
        CommitActiveEdits();
        InvalidateRect(hwnd, NULL, TRUE);
        return;
    }
    if (KeyPressed(VK_BACK))
    {
        BackspaceDraft(draft);
        changed = 1;
    }
    for (vk = '0'; vk <= '9'; vk++)
        if (KeyPressed(vk) && (g_editFresh || (int)strlen(draft) < EditDigitCap()))
        {
            AppendDigit(draft, cap, (char)vk);
            changed = 1;
        }
    for (vk = VK_NUMPAD0; vk <= VK_NUMPAD9; vk++)
        if (KeyPressed(vk) && (g_editFresh || (int)strlen(draft) < EditDigitCap()))
        {
            AppendDigit(draft, cap, (char)('0' + (vk - VK_NUMPAD0)));
            changed = 1;
        }
    if (changed) InvalidateRect(hwnd, NULL, TRUE);
}

static RECT MatchRect(void)
{
    RECT rc = { 12, 456, 200, 484 };
    return rc;
}

static RECT ClearPageRect(void)
{
    RECT rc = { 210, 456, 330, 484 };
    return rc;
}

static RECT PickerRect(int index)
{
    RECT rc = { 390, 128 + index * 22, 684, 148 + index * 22 };
    return rc;
}

static const char *CondLevelText(int level)
{
    switch (level)
    {
    case 0: return "任意";
    case 1: return "C";
    case 2: return "B";
    case 3: return "A";
    case 4: return "S";
    case 9: return "PvP-C";
    case 10: return "PvP-B";
    case 11: return "PvP-A";
    case 12: return "PvP-S";
    default: return "?";
    }
}

static int NextLevel(int level)
{
    static const int order[] = { 0, 1, 2, 3, 4, 9, 10, 11, 12 };
    int i;
    for (i = 0; i < 8; i++)
        if (order[i] == level) return order[i + 1];
    return 0;
}

static void LoadOffset(void)
{
    g_offX = GetPrivateProfileIntA("overlay", "offx", 160, g_iniPath);
    g_offY = GetPrivateProfileIntA("overlay", "offy", 90, g_iniPath);
    g_hasOffset = GetPrivateProfileIntA("overlay", "saved", 0, g_iniPath);
}

static void SaveOffset(void)
{
    char buf[16];
    sprintf(buf, "%d", g_offX);
    WritePrivateProfileStringA("overlay", "offx", buf, g_iniPath);
    sprintf(buf, "%d", g_offY);
    WritePrivateProfileStringA("overlay", "offy", buf, g_iniPath);
    WritePrivateProfileStringA("overlay", "saved", "1", g_iniPath);
    g_hasOffset = 1;
}

static const char *LevelText(int level)
{
    switch (level)
    {
    case 1: return "C";
    case 2: return "B";
    case 3: return "A";
    case 4: return "S";
    case 9: return "PvP-C";
    case 10: return "PvP-B";
    case 11: return "PvP-A";
    case 12: return "PvP-S";
    default: return "?";
    }
}

static void DrawTab(HDC dc, int index, const char *label)
{
    RECT rc = TabRect(index);
    COLORREF fill = g_tab == index ? RGB(168, 132, 48) : RGB(48, 40, 32);
    DrawButton(dc, rc, label, fill);
}

static LRESULT CALLBACK OverlayProc(HWND hwnd, UINT msg, WPARAM wp, LPARAM lp)
{
    switch (msg)
    {
    case WM_NSUI:
        if (wp == 0)
        {
            g_editMatch = 0;
            g_editValueRow = -1;
            g_targetMenu = 0;
            ShowWindow(hwnd, SW_HIDE);
        }
        else
        {
            ShowWindow(hwnd, SW_SHOW);
            InvalidateRect(hwnd, NULL, TRUE);
        }
        return 0;
    case WM_MOUSEACTIVATE:
        return MA_ACTIVATE;
    case WM_CHAR:
        if ((g_editMatch || g_editValueRow >= 0) && g_tab >= 0 && g_tab <= 4)
        {
            char *draft = g_editMatch ? g_matchDraft : g_valueDraft;
            int cap = g_editMatch ? (int)sizeof(g_matchDraft) : (int)sizeof(g_valueDraft);
            if (wp == '\r')
            {
                if (g_editMatch) CommitMatchDraft();
                else CommitValueDraft();
                InvalidateRect(hwnd, NULL, TRUE);
                return 0;
            }
            if (wp == '\b')
            {
                BackspaceDraft(draft);
                InvalidateRect(hwnd, NULL, TRUE);
                return 0;
            }
            if (wp >= '0' && wp <= '9' && (g_editFresh || (int)strlen(draft) < (g_editMatch ? 2 : 4)))
            {
                AppendDigit(draft, cap, (char)wp);
                InvalidateRect(hwnd, NULL, TRUE);
                return 0;
            }
        }
        return 0;
    case WM_PAINT:
    {
        PAINTSTRUCT ps;
        HDC dc = BeginPaint(hwnd, &ps);
        RECT client;
        HBRUSH bg;
        int i;
        static const char *tabs[] = { "頁一", "頁二", "頁三", "頁四", "頁五", "盾鎖", "稀鎖" };
        GetClientRect(hwnd, &client);
        bg = CreateSolidBrush(RGB(28, 24, 22));
        FillRect(dc, &client, bg);
        DeleteObject(bg);
        SelectObject(dc, g_font);
        SetBkMode(dc, TRANSPARENT);
        SetTextColor(dc, RGB(232, 196, 96));
        {
            RECT tr = { 12, 6, 280, 28 };
            RECT gr = { 280, 6, WIN_W - 36, 28 };
            DrawUtf8(dc, "輔助強化視窗", &tr, DT_LEFT | DT_VCENTER | DT_SINGLELINE);
            DrawCp(dc, 950, g_gear, &gr, DT_RIGHT | DT_VCENTER | DT_SINGLELINE);
        }
        DrawButton(dc, CloseRect(), "X", RGB(72, 40, 40));
        for (i = 0; i < TAB_COUNT; i++) DrawTab(dc, i, tabs[i]);
        if (g_tab == TAB_RARELOCK)
        {
            char cap[64];
            char rareLock[48];
            RECT hintRc = { 12, 156, 684, 200 };
            sprintf(cap, "目標稀有度 R%d", g_targetRare);
            sprintf(rareLock, g_rareLock ? "稀鎖：開" : "稀鎖：關");
            DrawButton(dc, TargetRect(), cap, RGB(48, 44, 36));
            DrawButton(dc, RareLockRect(), rareLock, g_rareLock ? RGB(96, 64, 24) : RGB(48, 48, 48));
            if (g_targetMenu)
            {
                for (i = 0; i <= 8; i++)
                {
                    char opt[8];
                    sprintf(opt, "R%d", i);
                    DrawButton(dc, TargetOptionRect(i), opt, i == g_targetRare ? RGB(96, 64, 24) : RGB(36, 36, 40));
                }
            }
            SetTextColor(dc, RGB(190, 190, 190));
            DrawUtf8(dc, "稀鎖會鎖住全部盾效，只重骰稀有度 0–8。達到目標稀有度即停止。", &hintRc, DT_LEFT | DT_WORDBREAK);
        }
        else if (g_tab != TAB_SHIELD)
        {
            char hint[96];
            char match[48];
            int filled = FilledOnTab(g_tab);
            int shownK = g_match[g_tab] > 0 ? g_match[g_tab] : filled;
            RECT hintRc = { 12, 66, 684, 90 };
            SetTextColor(dc, RGB(190, 190, 190));
            DrawUtf8(dc, "任何一頁達成即停止；數值空白＝任何數值。", &hintRc, DT_LEFT | DT_VCENTER | DT_SINGLELINE);
            for (i = 0; i < MAX_ROWS; i++)
            {
                char num[8];
                char value[16];
                RECT rr = PageRowRect(i);
                RECT levelRc = { 12, rr.top, 64, rr.bottom };
                RECT numRc = { 68, rr.top, 92, rr.bottom };
                RECT drop = { 96, rr.top, 430, rr.bottom };
                RECT val = { 438, rr.top, 560, rr.bottom };
                RECT del = { 572, rr.top, 596, rr.bottom };
                int type = g_condType[g_tab][i];
                sprintf(num, "%d.", i + 1);
                if (g_editValueRow == i) sprintf(value, "%s", g_valueDraft[0] ? g_valueDraft : "_");
                else if (g_condValue[g_tab][i] < 0) strcpy(value, "任何");
                else sprintf(value, ">=%d", g_condValue[g_tab][i]);
                SetTextColor(dc, RGB(220, 200, 140));
                DrawButton(dc, levelRc, CondLevelText(g_condLevel[g_tab][i]), RGB(40, 40, 44));
                DrawUtf8(dc, num, &numRc, DT_LEFT | DT_VCENTER | DT_SINGLELINE);
                DrawButton(dc, drop, "", RGB(36, 36, 40));
                SetTextColor(dc, RGB(230, 230, 230));
                if (type > 0) DrawCp(dc, 950, PoolName(type), &drop, DT_LEFT | DT_VCENTER | DT_SINGLELINE);
                else DrawUtf8(dc, "選擇盾效", &drop, DT_LEFT | DT_VCENTER | DT_SINGLELINE);
                DrawButton(dc, val, value, RGB(36, 36, 40));
                DrawButton(dc, del, "X", RGB(56, 36, 36));
            }
            if (g_editRow >= 0)
            {
                int shown = g_poolCount - g_poolOffset;
                if (shown > 11) shown = 11;
                for (i = 0; i < shown; i++)
                {
                    RECT pick = PickerRect(i);
                    DrawButton(dc, pick, "", RGB(28, 32, 40));
                    SetTextColor(dc, RGB(230, 230, 230));
                    DrawCp(dc, 950, g_poolName[g_poolOffset + i], &pick, DT_LEFT | DT_VCENTER | DT_SINGLELINE);
                }
                if (g_poolCount > 11)
                    DrawButton(dc, PickerRect(11), "下一頁", RGB(48, 44, 36));
            }
            if (filled <= 0) sprintf(match, "要中 0 / 0");
            else if (g_editMatch) sprintf(match, "要中 %s / %d", g_matchDraft[0] ? g_matchDraft : "_", filled);
            else sprintf(match, "要中 %d / %d", shownK, filled);
            DrawButton(dc, MatchRect(), match, filled > 0 ? RGB(48, 44, 36) : RGB(36, 36, 36));
            DrawButton(dc, ClearPageRect(), "清空本頁", RGB(56, 40, 36));
            (void)hint;
        }
        else if (g_tab == TAB_SHIELD)
        {
            char status[160];
            char scrolls[96];
            RECT st = { 12, 66, 684, 88 };
            RECT sc = { 12, 90, 684, 112 };
            RECT hint = { 12, 112, 684, 128 };
            if (g_locked > 0) sprintf(status, "狀態：只洗第 %d 條，其餘已鎖定保護", g_locked);
            else sprintf(status, "狀態：未鎖定。選一條後按確認鎖定。");
            sprintf(scrolls, "鎖定捲軸 %d    解除鎖定捲軸 %d", g_lockScrolls, g_unlockScrolls);
            SetTextColor(dc, RGB(232, 196, 96));
            DrawUtf8(dc, status, &st, DT_LEFT | DT_VCENTER | DT_SINGLELINE);
            SetTextColor(dc, RGB(200, 200, 200));
            DrawUtf8(dc, scrolls, &sc, DT_LEFT | DT_VCENTER | DT_SINGLELINE);
            DrawUtf8(dc, "以下為這件裝備目前的盾效，編號對應鎖定目標。", &hint, DT_LEFT | DT_VCENTER | DT_SINGLELINE);
            for (i = 0; i < g_count; i++)
            {
                char line[160];
                RECT rr = ShieldRowRect(i);
                RECT markRc = { rr.left + 8, rr.top, rr.left + 130, rr.bottom };
                RECT textRc = { rr.left + 132, rr.top, rr.right - 8, rr.bottom };
                const char *mark = "";
                COLORREF fill = RGB(36, 34, 32);
                if (g_locked == i + 1)
                {
                    mark = "[只洗此條]";
                    fill = RGB(40, 72, 48);
                }
                else if (g_locked > 0)
                {
                    mark = "[已鎖定保護]";
                    fill = RGB(40, 40, 44);
                }
                else if (g_pick == i + 1)
                {
                    mark = "[已選取]";
                    fill = RGB(72, 56, 28);
                }
                sprintf(line, "%d.  %s  %s  %d", i + 1, LevelText(g_levels[i]), g_names[i], g_values[i]);
                DrawButton(dc, rr, "", fill);
                SetTextColor(dc, g_locked == i + 1 ? RGB(140, 230, 160) : RGB(230, 230, 230));
                if (mark[0]) DrawUtf8(dc, mark, &markRc, DT_LEFT | DT_VCENTER | DT_SINGLELINE);
                DrawCp(dc, 950, line, &textRc, DT_LEFT | DT_VCENTER | DT_SINGLELINE);
            }
            if (g_locked == 0)
                DrawButton(dc, ConfirmRect(), "確認鎖定", g_pick > 0 ? RGB(96, 64, 24) : RGB(48, 48, 48));
            else
                DrawButton(dc, ConfirmRect(), "確認鎖定", RGB(40, 40, 40));
            if (g_locked > 0)
                DrawButton(dc, UnlockRect(), "解除鎖定", RGB(48, 64, 88));
            else
                DrawButton(dc, UnlockRect(), "解除鎖定", RGB(40, 40, 40));
        }
        DrawButton(dc, StartRect(), "開始強化", RGB(120, 84, 28));
        DrawButton(dc, CancelRect(), "取消", RGB(64, 40, 40));
        EndPaint(hwnd, &ps);
        return 0;
    }
    case WM_LBUTTONDOWN:
    {
        int x = (short)LOWORD(lp);
        int y = (short)HIWORD(lp);
        int i;
        if (Hit(CloseRect(), x, y) || Hit(CancelRect(), x, y))
        {
            g_editMatch = 0;
            g_editValueRow = -1;
            SendUi("cancel", 0);
            return 0;
        }
        {
            int keepMatch = (g_tab >= 0 && g_tab <= 4) && Hit(MatchRect(), x, y);
            int keepValue = 0;
            if (g_editValueRow >= 0 && g_tab >= 0 && g_tab <= 4)
            {
                RECT rr = PageRowRect(g_editValueRow);
                RECT val = { 438, rr.top, 560, rr.bottom };
                keepValue = Hit(val, x, y);
            }
            if (!keepMatch && !keepValue) CommitActiveEdits();
        }
        for (i = 0; i < TAB_COUNT; i++)
        {
            if (Hit(TabRect(i), x, y))
            {
                g_tab = i;
                g_editRow = -1;
                g_targetMenu = 0;
                InvalidateRect(hwnd, NULL, TRUE);
                return 0;
            }
        }
        if (y < 32 && !Hit(CloseRect(), x, y))
        {
            POINT pt;
            RECT now;
            GetCursorPos(&pt);
            GetWindowRect(hwnd, &now);
            g_dragging = 1;
            g_dragDx = pt.x - now.left;
            g_dragDy = pt.y - now.top;
            SetCapture(hwnd);
            return 0;
        }
        if (g_tab == TAB_SHIELD)
        {
            if (g_locked == 0)
            {
                for (i = 0; i < g_count; i++)
                {
                    if (Hit(ShieldRowRect(i), x, y))
                    {
                        g_pick = i + 1;
                        InvalidateRect(hwnd, NULL, TRUE);
                        return 0;
                    }
                }
            }
            if (Hit(ConfirmRect(), x, y) && g_locked == 0 && g_pick > 0)
            {
                SendUi("lock", g_pick);
                return 0;
            }
            if (Hit(UnlockRect(), x, y) && g_locked > 0)
            {
                SendUi("unlock", 0);
                return 0;
            }
        }
        else if (g_tab == TAB_RARELOCK)
        {
            if (g_targetMenu)
            {
                for (i = 0; i <= 8; i++)
                {
                    if (Hit(TargetOptionRect(i), x, y))
                    {
                        char command[48];
                        sprintf(command, "$NsUi target %d", i);
                        SendUiText(command);
                        g_targetMenu = 0;
                        return 0;
                    }
                }
            }
            if (Hit(TargetRect(), x, y))
            {
                g_targetMenu = !g_targetMenu;
                InvalidateRect(hwnd, NULL, TRUE);
                return 0;
            }
            if (Hit(RareLockRect(), x, y))
            {
                char command[48];
                sprintf(command, "$NsUi rarelock %d", g_rareLock ? 0 : 1);
                SendUiText(command);
                return 0;
            }
        }
        else
        {
            if (Hit(MatchRect(), x, y))
            {
                BeginMatchEdit(hwnd);
                InvalidateRect(hwnd, NULL, TRUE);
                return 0;
            }
            if (Hit(ClearPageRect(), x, y))
            {
                SendUiPage("clear", 0, g_tab);
                return 0;
            }
            if (g_editRow >= 0)
            {
                int shown = g_poolCount - g_poolOffset;
                if (shown > 11) shown = 11;
                if (g_poolCount > 11 && Hit(PickerRect(11), x, y))
                {
                    g_poolOffset += 11;
                    if (g_poolOffset >= g_poolCount) g_poolOffset = 0;
                    InvalidateRect(hwnd, NULL, TRUE);
                    return 0;
                }
                for (i = 0; i < shown; i++)
                {
                    if (Hit(PickerRect(i), x, y))
                    {
                        g_condType[g_tab][g_editRow] = g_poolType[g_poolOffset + i];
                        SendCondition(g_tab, g_editRow);
                        g_editRow = -1;
                        InvalidateRect(hwnd, NULL, TRUE);
                        return 0;
                    }
                }
                g_editRow = -1;
            }
            for (i = 0; i < MAX_ROWS; i++)
            {
                RECT rr = PageRowRect(i);
                RECT levelRc = { 12, rr.top, 64, rr.bottom };
                RECT drop = { 96, rr.top, 430, rr.bottom };
                RECT val = { 438, rr.top, 560, rr.bottom };
                RECT del = { 572, rr.top, 596, rr.bottom };
                if (Hit(levelRc, x, y))
                {
                    g_condLevel[g_tab][i] = NextLevel(g_condLevel[g_tab][i]);
                    if (g_condType[g_tab][i] > 0) SendCondition(g_tab, i);
                    InvalidateRect(hwnd, NULL, TRUE);
                    return 0;
                }
                if (Hit(drop, x, y))
                {
                    g_editRow = i;
                    g_poolOffset = 0;
                    InvalidateRect(hwnd, NULL, TRUE);
                    return 0;
                }
                if (Hit(val, x, y) && g_condType[g_tab][i] > 0)
                {
                    BeginValueEdit(hwnd, i);
                    InvalidateRect(hwnd, NULL, TRUE);
                    return 0;
                }
                if (Hit(del, x, y))
                {
                    g_condLevel[g_tab][i] = 0;
                    g_condType[g_tab][i] = 0;
                    g_condValue[g_tab][i] = -1;
                    SendCondition(g_tab, i);
                    return 0;
                }
            }
        }
        if (Hit(StartRect(), x, y)) SendUi("start", 0);
        return 0;
    }
    case WM_RBUTTONDOWN:
    {
        int x = (short)LOWORD(lp);
        int y = (short)HIWORD(lp);
        int i;
        if (g_tab == TAB_SHIELD || g_tab == TAB_RARELOCK) return 0;
        if (g_editMatch) CommitMatchDraft();
        for (i = 0; i < MAX_ROWS; i++)
        {
            RECT rr = PageRowRect(i);
            RECT val = { 438, rr.top, 560, rr.bottom };
            if (Hit(val, x, y) && g_condType[g_tab][i] > 0)
            {
                g_condValue[g_tab][i] = -1;
                g_editValueRow = -1;
                g_valueDraft[0] = 0;
                SendCondition(g_tab, i);
                return 0;
            }
        }
        return 0;
    }
    case WM_MOUSEMOVE:
        if (g_dragging)
        {
            POINT pt;
            GetCursorPos(&pt);
            SetWindowPos(hwnd, HWND_TOPMOST, pt.x - g_dragDx, pt.y - g_dragDy, WIN_W, WIN_H, SWP_NOACTIVATE);
        }
        return 0;
    case WM_LBUTTONUP:
        if (g_dragging)
        {
            RECT game;
            RECT now;
            g_dragging = 0;
            ReleaseCapture();
            if (g_game && GetWindowRect(g_game, &game) && GetWindowRect(hwnd, &now))
            {
                g_offX = now.left - game.left;
                g_offY = now.top - game.top;
                SaveOffset();
            }
        }
        return 0;
    case WM_TIMER:
        PollEditKeys(hwnd);
        if (!g_dragging && g_game && g_game != hwnd)
        {
            RECT rc;
            RECT now;
            int x;
            int y;
            GetWindowRect(g_game, &rc);
            GetWindowRect(hwnd, &now);
            x = rc.left + (g_hasOffset ? g_offX : 160);
            y = rc.top + (g_hasOffset ? g_offY : 90);
            if (now.left != x || now.top != y)
                SetWindowPos(hwnd, HWND_TOP, x, y, WIN_W, WIN_H, SWP_NOACTIVATE);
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
    LoadOffset();
    g_editRow = -1;
    g_editValueRow = -1;
    g_overlay = CreateWindowExA(WS_EX_TOPMOST, "NosCoreUiOverlay", "輔助強化視窗",
        WS_POPUP | WS_BORDER, 200, 160, WIN_W, WIN_H, NULL, NULL, wc.hInstance, NULL);
    SetTimer(g_overlay, 1, 40, NULL);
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
        g_gameCandidate = NULL;
        g_gameArea = 0;
        EnumWindows(FindGame, (LPARAM)GetCurrentProcessId());
        g_game = g_gameCandidate;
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
        sprintf(g_iniPath, "%s\\noscore_ui.ini", dir);
        Log("dll attach");
        CreateThread(NULL, 0, UiThread, NULL, 0, NULL);
        CreateThread(NULL, 0, HookThread, NULL, 0, NULL);
    }
    return TRUE;
}
