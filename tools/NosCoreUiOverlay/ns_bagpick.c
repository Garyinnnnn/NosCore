#include "ns_plugin.h"

/* 物品欄格位取自進遊戲截圖：10 欄、每頁 2 列、格距 41。
   參考畫面寬 1454、高 810，第一格左上約 (422, 722)，因此改成依目前客戶區底部與寬度平移。 */
#define INV_COLS 10
#define INV_ROWS 2
#define INV_PAGE_SLOTS 20
#define INV_PITCH 41
#define INV_REF_W 1454
#define INV_REF_LEFT 422
#define INV_BOTTOM_GAP 88

static HWND g_hooked;
static WNDPROC g_prevProc;
static int g_swallowUp;
static int g_markSlot = -1;
static int g_markVnum;

static int ChoiceIndex(int slot)
{
    int i;
    for (i = 0; i < g_gearCount; i++)
        if (g_gearSlot[i] == slot) return i;
    return -1;
}

static void SetHint(const char *text)
{
    strncpy(g_pickHint, text ? text : "", sizeof(g_pickHint) - 1);
    g_pickHint[sizeof(g_pickHint) - 1] = 0;
}

static void NotifyOverlay(void)
{
    if (g_overlay) PostMessage(g_overlay, WM_NSGEAR, 0, 0);
}

void NsGearFocusSlot(int slot)
{
    int index = ChoiceIndex(slot);
    if (index < 0) return;
    /* 選裝後只同步清單位置。強制打開選單會讓「裝備欄」看起來像被點過。 */
    g_gearHover = index;
    if (g_gearMenu) g_gearOffset = (index / 7) * 7;
}

void NsGearClearSelection(void)
{
    g_markSlot = -1;
    g_markVnum = 0;
    g_gearStale = 0;
    g_gearHover = -1;
    NsBagPickCancel();
}

void NsGearRememberSelection(void)
{
    /* 只在尚未記下原格時跟伺服器選定同步。之後格號或物品變了要重選，不能默默改綁。 */
    if (g_markSlot < 0 && g_selectedSlot >= 0)
    {
        g_markSlot = g_selectedSlot;
        g_markVnum = NsBagVnum(g_selectedSlot);
        g_gearStale = 0;
    }
    NsGearCheckStale();
}

void NsGearCheckStale(void)
{
    int vnum;
    if (g_selectedSlot < 0 && g_markSlot < 0)
    {
        g_gearStale = 0;
        return;
    }
    if (g_markSlot < 0) NsGearRememberSelection();
    if (g_markSlot < 0) return;
    if (g_selectedSlot >= 0 && g_selectedSlot != g_markSlot)
    {
        g_gearStale = 1;
        SetHint("裝備已移動，請重新選裝");
        return;
    }
    vnum = NsBagVnum(g_markSlot);
    if (g_markVnum <= 0)
    {
        if (vnum > 0) g_markVnum = vnum;
        return;
    }
    if (vnum != g_markVnum)
    {
        g_gearStale = 1;
        SetHint("裝備已移動，請重新選裝");
    }
}

int NsGearSelectionStale(void)
{
    NsGearCheckStale();
    return g_gearStale;
}

int NsSelectGearSlot(int slot)
{
    if (ChoiceIndex(slot) < 0)
    {
        SetHint("請打開裝備欄，點選可強化的武器或防具");
        g_bagPick = 1;
        NotifyOverlay();
        return 0;
    }
    g_markSlot = slot;
    g_markVnum = NsBagVnum(slot);
    g_gearStale = 0;
    SetHint("");
    g_bagPick = 0;
    /* 放開滑鼠仍要吞掉。這裡清掉的話，遊戲會再送一次 eqinfo 或 wear。 */
    SendUiPick(slot);
    NsGearFocusSlot(slot);
    g_gearMenu = 0;
    NotifyOverlay();
    return 1;
}

void NsBagPickCancel(void)
{
    g_bagPick = 0;
    g_swallowUp = 0;
    if (strcmp(g_pickHint, "拾取中：請打開裝備欄，點選要強化的裝備") == 0) SetHint("");
    NotifyOverlay();
}

void NsBagPickToggle(void)
{
    if (g_bagPick)
    {
        NsBagPickCancel();
        return;
    }
    g_bagPick = 1;
    g_gearMenu = 0;
    SetHint("拾取中：請打開裝備欄，點選要強化的裝備");
    NotifyOverlay();
}

static int GridOrigin(HWND hwnd, int *left, int *top, int *width, int *height)
{
    RECT client;
    if (!hwnd || !GetClientRect(hwnd, &client)) return 0;
    *width = INV_COLS * INV_PITCH;
    *height = INV_ROWS * INV_PITCH;
    *left = INV_REF_LEFT + (client.right - INV_REF_W) / 2;
    *top = client.bottom - INV_BOTTOM_GAP;
    return 1;
}

static int PageButtonAt(HWND hwnd, int x, int y)
{
    int left, top, width, height;
    int page;
    if (!GridOrigin(hwnd, &left, &top, &width, &height)) return -1;
    if (x < left + width + 2 || x > left + width + 24) return -1;
    if (y < top || y >= top + height) return -1;
    page = (y - top) / 28;
    if (page < 0) page = 0;
    if (page > 5) page = 5;
    return page;
}

static int SlotAt(HWND hwnd, int x, int y)
{
    int left, top, width, height;
    int col, row;
    if (!GridOrigin(hwnd, &left, &top, &width, &height)) return -1;
    if (x < left || y < top || x >= left + width || y >= top + height) return -1;
    col = (x - left) / INV_PITCH;
    row = (y - top) / INV_PITCH;
    if (col < 0 || col >= INV_COLS || row < 0 || row >= INV_ROWS) return -1;
    return g_bagPage * INV_PAGE_SLOTS + row * INV_COLS + col;
}

static const char *CommandOf(const char *plain, unsigned *keep)
{
    const char *space;
    if (!plain || sscanf(plain, "%u", keep) != 1) return NULL;
    space = strchr(plain, ' ');
    if (!space) return NULL;
    while (*space == ' ') space++;
    return space;
}

void NsBagPickObserveClient(const char *plain)
{
    unsigned keep = 0;
    const char *cmd = CommandOf(plain, &keep);
    int type = 0, slot = 0, mate = 0, shop = 0;
    (void)keep;
    if (!cmd) return;
    /* 拾取模式會吞掉 eqinfo，伺服器不會回 e_info，這時不要記下檢視格。 */
    if (!g_bagPick && sscanf(cmd, "eqinfo %d %d %d %d", &type, &slot, &mate, &shop) >= 2)
        NsItemsNoteInspect(type, slot);
}

static int ShouldSwallow(const char *plain, int *pickedSlot)
{
    unsigned keep = 0;
    const char *cmd = CommandOf(plain, &keep);
    int a = 0, b = 0, c = 0, d = 0, e = 0;
    (void)keep;
    if (pickedSlot) *pickedSlot = -1;
    if (!g_bagPick || !cmd) return 0;
    /* 拾取期間吞掉裝備欄的穿戴、使用、檢視與搬移，避免點擊順便把裝備穿上或用掉。 */
    if (sscanf(cmd, "wear %d %d", &a, &b) >= 1)
    {
        if (pickedSlot && b == 0) *pickedSlot = a;
        return 1;
    }
    if (sscanf(cmd, "u_i %d %d %d %d", &a, &b, &c, &d) == 4)
    {
        if (pickedSlot && c == 0) *pickedSlot = d;
        return 1;
    }
    if (sscanf(cmd, "eqinfo %d %d", &a, &b) == 2 && a == 1)
    {
        if (pickedSlot) *pickedSlot = b;
        return 1;
    }
    if (strncmp(cmd, "mve ", 4) == 0) return 1;
    return 0;
}

int NsBagPickFilterSend(const unsigned char *src, int len, unsigned char *out, int outCap, int *pickedSlot)
{
    char packets[8][512];
    int count;
    int i;
    int used = 0;
    int changed = 0;
    int picked = -1;
    if (pickedSlot) *pickedSlot = -1;
    if (!g_sessionKnown || len <= 0) return 0;
    count = DecodeClientPackets(src, len, g_sessionId, packets, 8);
    if (count <= 0) return 0;
    for (i = 0; i < count; i++)
    {
        int slot = -1;
        NsBagPickObserveClient(packets[i]);
        if (ShouldSwallow(packets[i], &slot))
        {
            changed = 1;
            if (slot >= 0) picked = slot;
        }
    }
    if (!changed) return 0;
    for (i = 0; i < count; i++)
    {
        unsigned int keep = 0;
        char rebuilt[512];
        char *rest;
        unsigned char enc[640];
        int n;
        unsigned short sent;
        int slot = -1;
        if (sscanf(packets[i], "%u", &keep) != 1 || keep > 65534) return -1;
        sent = g_injected > 0 ? AdvanceKeep((unsigned short)keep, g_injected) : (unsigned short)keep;
        if (ShouldSwallow(packets[i], &slot))
        {
            /* 客戶端閒置心跳是「序號 0」。只送序號會讓後面的選裝包搶先，伺服器判定 keepalive 錯亂並踢線。 */
            sprintf(rebuilt, "%u 0", (unsigned)sent);
        }
        else
        {
            rest = strchr(packets[i], ' ');
            sprintf(rebuilt, "%u%s", (unsigned)sent, rest ? rest : "");
        }
        n = EncryptClientPacket(rebuilt, g_sessionId, enc, sizeof(enc));
        if (n <= 0 || used + n > outCap) return -1;
        memcpy(out + used, enc, n);
        used += n;
        g_keepAlive = sent;
    }
    /* 選裝注入必須等這包改寫送出後再做，否則 $NsUi pick 會用到下一個序號並先到達伺服器。 */
    if (pickedSlot) *pickedSlot = picked;
    if (picked < 0)
    {
        SetHint("請打開裝備欄，點選可強化的武器或防具");
        NotifyOverlay();
    }
    return used;
}

static LRESULT CALLBACK GameProc(HWND hwnd, UINT msg, WPARAM wp, LPARAM lp)
{
    int x = (short)LOWORD(lp);
    int y = (short)HIWORD(lp);
    /* 背包 subclass 在最外層。進行中先攔 ESC，避免後面的 HUD 沒收到。 */
    if (((msg == WM_KEYDOWN || msg == WM_SYSKEYDOWN || msg == WM_KEYUP || msg == WM_SYSKEYUP)
            && wp == VK_ESCAPE
            || msg == WM_CHAR && wp == 27
            || msg == WM_SYSCOMMAND && (wp & 0xFFF0) == SC_KEYMENU))
    {
        int running = NsAssistRunning();
        char line[120];
        sprintf(line, "esc layer=bagpick msg=%u running=%d editMatch=%d",
            (unsigned)msg, running, g_editMatch);
        Log(line);
        if (running)
        {
            if (msg == WM_KEYDOWN || msg == WM_SYSKEYDOWN || msg == WM_SYSCOMMAND || msg == WM_CHAR)
                NsAssistRequestCancel();
            return 0;
        }
    }
    if (msg == WM_LBUTTONDOWN || msg == WM_LBUTTONDBLCLK || msg == WM_RBUTTONDOWN)
    {
        int page = PageButtonAt(hwnd, x, y);
        if (page >= 0) g_bagPage = page;
        if (g_bagPick)
        {
            int slot = SlotAt(hwnd, x, y);
            if (slot >= 0)
            {
                char line[80];
                g_swallowUp = 1;
                sprintf(line, "bag pick click slot=%d page=%d", slot, g_bagPage);
                Log(line);
                NsSelectGearSlot(slot);
                return 0;
            }
        }
    }
    else if ((msg == WM_LBUTTONUP || msg == WM_RBUTTONUP) && g_swallowUp)
    {
        g_swallowUp = 0;
        return 0;
    }
    else if (msg == WM_SETCURSOR && g_bagPick)
    {
        POINT pt;
        int slot;
        GetCursorPos(&pt);
        ScreenToClient(hwnd, &pt);
        slot = SlotAt(hwnd, pt.x, pt.y);
        if (slot >= 0)
        {
            SetCursor(LoadCursor(NULL, IDC_CROSS));
            return TRUE;
        }
    }
    if (msg == WM_MOUSEWHEEL)
        NsNativeWinWheel(hwnd, (short)LOWORD(lp), (short)HIWORD(lp), GET_WHEEL_DELTA_WPARAM(wp));
    return CallWindowProc(g_prevProc, hwnd, msg, wp, lp);
}

void NsBagPickAttach(void)
{
    HWND game = NsGameWnd();
    if (!game || !IsWindow(game)) return;
    if (game == g_hooked && g_prevProc) return;
    if (g_hooked && g_prevProc && IsWindow(g_hooked))
        SetWindowLongPtr(g_hooked, GWLP_WNDPROC, (LONG_PTR)g_prevProc);
    g_prevProc = (WNDPROC)SetWindowLongPtr(game, GWLP_WNDPROC, (LONG_PTR)GameProc);
    g_hooked = game;
    if (g_prevProc) Log("bag pick subclass ready");
}
