#include "ns_plugin.h"

void SendUi(const char *action, int line)
{
    char command[96];
    if (line > 0) sprintf(command, "$NsUi %s %d", action, line);
    else sprintf(command, "$NsUi %s", action);
    SendUiText(command);
}

void SendUiMaxScrolls(const char *action)
{
    char command[96];
    /* Value 位放 MaxScrolls。留空或 0 仍送 0，舊伺服器以外的欄位保持相容。 */
    sprintf(command, "$NsUi %s 0 0 0 0 %d", action, MaxScrollValue());
    if (action && (strcmp(action, "start") == 0 || strcmp(action, "resume") == 0))
    {
        g_autoRunning = 1;
        g_escNotice = 0;
    }
    SendUiText(command);
}

int NsAssistRunning(void)
{
    return g_autoRunning;
}

void NsAssistRequestCancel(void)
{
    char line[96];
    if (!g_autoRunning)
    {
        sprintf(line, "esc cancel skipped running=0");
        Log(line);
        return;
    }
    /* 輸入框若在編輯，先結束草稿，避免 ESC 只被當成離焦。 */
    CommitActiveEdits();
    g_autoRunning = 0;
    g_escNotice = 1;
    /* 協定沒有 EscCancel，沿用 cancel；伺服器停止原因是 Cancelled。 */
    SendUi("cancel", 0);
    sprintf(line, "esc cancel sent running=0 packet=cancel");
    Log(line);
    if (g_game) SetFocus(g_game);
    if (g_overlay) InvalidateRect(g_overlay, NULL, FALSE);
}

void NsAssistPollEsc(void)
{
    static int escWas;
    int down;
    HWND fg;
    DWORD pid = 0;
    if (!g_autoRunning)
    {
        escWas = 0;
        return;
    }
    fg = GetForegroundWindow();
    if (fg) GetWindowThreadProcessId(fg, &pid);
    if (pid != GetCurrentProcessId()) return;
    down = (GetAsyncKeyState(VK_ESCAPE) & 0x8000) ? 1 : 0;
    if (down && !escWas)
    {
        char line[120];
        sprintf(line, "esc layer=poll running=%d editMatch=%d fgPid=%lu",
            g_autoRunning, g_editMatch, (unsigned long)pid);
        Log(line);
        NsAssistRequestCancel();
    }
    escWas = down;
}

void SendUiPick(int slot)
{
    char command[96];
    sprintf(command, "$NsUi pick 0 0 0 0 %d", slot);
    SendUiText(command);
}

void SendUiPage(const char *action, int line, int page)
{
    char command[96];
    sprintf(command, "$NsUi %s %d %d", action, line, page);
    SendUiText(command);
}

void SendCondition(int page, int row)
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

static void ParseGearChoices(char *text)
{
    char *ctx = NULL;
    char *item;
    g_gearCount = 0;
    if (!text || !text[0] || strcmp(text, "-") == 0) return;
    item = strtok_s(text, ";", &ctx);
    while (item && g_gearCount < MAX_GEAR)
    {
        int slot = -1, rare = 0, shells = 0;
        char name[96] = {0};
        if (sscanf(item, "%d,%d,%d,%95s", &slot, &rare, &shells, name) >= 3)
        {
            g_gearSlot[g_gearCount] = slot;
            g_gearRare[g_gearCount] = rare;
            g_gearShells[g_gearCount] = shells;
            strncpy(g_gearNames[g_gearCount], name, sizeof(g_gearNames[0]) - 1);
            CaretToText(g_gearNames[g_gearCount]);
            g_gearCount++;
        }
        item = strtok_s(NULL, ";", &ctx);
    }
}

const char *PoolName(int type)
{
    int i;
    for (i = 0; i < g_poolCount; i++)
        if (g_poolType[i] == type) return g_poolName[i];
    return "選擇盾效";
}

static void ParseRanges(char *text)
{
    char *ctx = NULL;
    char *item;
    g_rangeCount = 0;
    if (!text || !text[0] || strcmp(text, "-") == 0) return;
    item = strtok_s(text, ";", &ctx);
    while (item && g_rangeCount < 160)
    {
        int type = 0, level = 0, minValue = 0, maxValue = 0;
        if (sscanf(item, "%d,%d,%d,%d", &type, &level, &minValue, &maxValue) == 4)
        {
            g_rangeType[g_rangeCount] = type;
            g_rangeLevel[g_rangeCount] = level;
            g_rangeMin[g_rangeCount] = minValue;
            g_rangeMax[g_rangeCount] = maxValue;
            g_rangeCount++;
        }
        item = strtok_s(NULL, ";", &ctx);
    }
}

static void ParseHitPages(char *text)
{
    int i;
    for (i = 0; i < 5; i++) g_hitPage[i] = 0;
    if (!text || !text[0] || strcmp(text, "-") == 0) return;
    sscanf(text, "%d,%d,%d,%d,%d", &g_hitPage[0], &g_hitPage[1], &g_hitPage[2], &g_hitPage[3], &g_hitPage[4]);
}

static void ParseHitSlots(char *text)
{
    char *ctx = NULL;
    char *item;
    int i;
    for (i = 0; i < MAX_ROWS; i++) g_hitSlot[i] = 0;
    if (!text || !text[0] || strcmp(text, "-") == 0) return;
    item = strtok_s(text, ",", &ctx);
    while (item)
    {
        int slot = atoi(item);
        if (slot >= 1 && slot <= MAX_ROWS) g_hitSlot[slot - 1] = 1;
        item = strtok_s(NULL, ",", &ctx);
    }
}

void ParseNsui(const char *text)
{
    char buf[12288];
    char *cursor;
    char *tok[32];
    int n = 0;
    int locked, count, rare, lockScrolls, unlockScrolls, rareLock, targetRare;
    strncpy(buf, text, sizeof(buf) - 1);
    buf[sizeof(buf) - 1] = 0;
    cursor = buf;
    while (n < 32)
    {
        tok[n] = NextToken(&cursor);
        if (!tok[n]) break;
        n++;
    }
    if (n < 2 || strcmp(tok[0], "nsui") != 0) return;
    if (strcmp(tok[1], "close") == 0)
    {
        /* 只關本進程的隱藏訊息窗。HWND_BROADCAST 會把 WM_NSUI 送到另一個客戶端，對方輔助窗會被關掉或用不了。 */
        if (g_overlay) PostMessage(g_overlay, WM_NSUI, 0, 0);
        else NsNativeWinRequestShow(0);
        /* 開始強化也會 close。進行中不要清掉，否則 ESC 攔不到。 */
        return;
    }
    /* nsui mode ... pool [ranges hitKind hitPages hitSlots] */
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
    /* 連衝期間若誤送 refresh，不可清掉 Running，否則 ESC 攔不到。 */
    if (strcmp(tok[1], "result") == 0 || strcmp(tok[1], "stopped") == 0)
        g_autoRunning = 0;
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
    g_targetMenu = 0;
    /* Refresh and result keep the row the player is editing. First open still follows the packet mode. */
    if (strcmp(tok[1], "refresh") != 0 && strcmp(tok[1], "result") != 0 && strcmp(tok[1], "stopped") != 0)
    {
        g_editRow = -1;
        g_tab = strcmp(tok[1], "shield") == 0 ? 5 : 0;
    }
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
    ParseRanges(n > 14 ? tok[14] : "-");
    strncpy(g_hitKind, n > 15 ? tok[15] : "-", sizeof(g_hitKind) - 1);
    g_hitKind[sizeof(g_hitKind) - 1] = 0;
    ParseHitPages(n > 16 ? tok[16] : "-");
    ParseHitSlots(n > 17 ? tok[17] : "-");
    strncpy(g_stopReason, n > 18 ? tok[18] : "-", sizeof(g_stopReason) - 1);
    g_stopReason[sizeof(g_stopReason) - 1] = 0;
    g_attempts = n > 19 ? atoi(tok[19]) : 0;
    g_goldSpent = n > 20 ? atoi(tok[20]) : 0;
    strncpy(g_consumed, n > 21 ? tok[21] : "-", sizeof(g_consumed) - 1);
    g_consumed[sizeof(g_consumed) - 1] = 0;
    CaretToText(g_consumed);
    g_totalAttempts = n > 22 ? atoi(tok[22]) : g_attempts;
    ParseGearChoices(n > 23 ? tok[23] : "-");
    g_canStart = n > 24 ? atoi(tok[24]) : 1;
    strncpy(g_blockReason, n > 25 ? tok[25] : "-", sizeof(g_blockReason) - 1);
    g_blockReason[sizeof(g_blockReason) - 1] = 0;
    CaretToText(g_blockReason);
    g_selectedSlot = n > 26 ? atoi(tok[26]) : -1;
    g_segmentScrolls = n > 27 ? atoi(tok[27]) : 0;
    g_totalScrolls = n > 28 ? atoi(tok[28]) : g_segmentScrolls;
    NsGearRememberSelection();
    NsGearSyncSelectedShells();
    /* 停機或結果視窗回來時重拿情報，右方數值與盾效等級不會留在舊快取。 */
    if (strcmp(tok[1], "refresh") == 0 || strcmp(tok[1], "result") == 0 || strcmp(tok[1], "stopped") == 0)
        NsGearInfoInvalidate();
    LeaveCriticalSection(&g_lock);
    if (g_overlay) PostMessage(g_overlay, WM_NSUI, 1, 0);
}
