#include "ns_plugin.h"

CRITICAL_SECTION g_lock;
SOCKET g_world = INVALID_SOCKET;
int g_sessionId;
int g_sessionKnown;
unsigned short g_keepAlive;
int g_injected;
int g_helloSent;
int g_inGame;
unsigned char g_rx[16384];
int g_rxLen;

void NsSessionInit(void)
{
    InitializeCriticalSection(&g_lock);
}

int IsWorld(SOCKET s)
{
    struct sockaddr_in addr;
    int len = sizeof(addr);
    if (getpeername(s, (struct sockaddr *)&addr, &len) != 0) return 0;
    return ntohs(addr.sin_port) == WORLD_PORT;
}

void NoteWorldSocket(SOCKET s)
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

void RememberSessionFromFirstPacket(const unsigned char *src, int len)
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
    /* 握手正文只有「序號 金鑰」，序號必須是 16 位元。誤把後面的遊戲包當成握手，會用錯金鑰加密注入包，伺服器就會判定沒有存活序號並斷線。 */
    if (sscanf(plain, "%u %d", &keep, &sessionId) == 2 && keep <= 65534 && sessionId != 0)
    {
        char extra[8];
        if (sscanf(plain, "%u %d %7s", &keep, &sessionId, extra) == 2)
        {
            g_keepAlive = (unsigned short)keep;
            g_sessionId = sessionId;
            g_sessionKnown = 1;
            sprintf(line, "session key captured id=%d keep=%u", sessionId, keep);
            Log(line);
        }
        else
        {
            sprintf(line, "session handshake rejected plain=%s", plain);
            Log(line);
        }
    }
    else
    {
        sprintf(line, "session parse failed plain=%s", plain);
        Log(line);
    }
}

int RewriteClientSend(const unsigned char *src, int len, unsigned char *out, int outCap)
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

void RememberKeepAlive(const unsigned char *src, int len)
{
    char packets[8][512];
    int count;
    unsigned int keep = 0;
    if (!g_sessionKnown) return;
    count = DecodeClientPackets(src, len, g_sessionId, packets, 8);
    if (count > 0 && sscanf(packets[count - 1], "%u", &keep) == 1 && keep <= 65534)
        g_keepAlive = (unsigned short)keep;
}

void SendUiText(const char *command)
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
    if (n > 0)
    {
        char line[180];
        g_send(s, (const char *)enc, n, 0);
        _snprintf(line, sizeof(line), "inject keep=%u inj=%d %s", (unsigned)g_keepAlive, g_injected, command);
        line[sizeof(line) - 1] = 0;
        Log(line);
    }
    LeaveCriticalSection(&g_lock);
}
