#include "ns_plugin.h"

#define PICKER_PAGE 6
#define PICKER_W 320
#define PICKER_H 200
#define PICKER_BOTTOM_BAR 42

static void CopyDisplayable(const char *text, char *out, int cap)
{
    int o = 0;
    if (!text) text = "";
    while (*text && o + 1 < cap)
    {
        unsigned char ch = (unsigned char)*text++;
        /* Drop controls. Big5 trail bytes and UTF-8 bytes stay above 0x20. */
        if (ch < 0x20 || ch == 0x7F) continue;
        out[o++] = (char)ch;
    }
    out[o] = 0;
}

void DrawCp(HDC dc, UINT cp, const char *text, RECT *rc, UINT format)
{
    wchar_t wide[256];
    char clean[512];
    CopyDisplayable(text, clean, sizeof(clean));
    wide[0] = 0;
    if (!MultiByteToWideChar(cp, 0, clean, -1, wide, 256))
        wide[0] = 0;
    DrawTextW(dc, wide, -1, rc, format);
}

void DrawServerText(HDC dc, const char *text, RECT *rc, UINT format)
{
    /* World packets are encoded as Big5. */
    DrawCp(dc, 950, text, rc, format);
}

void DrawUtf8(HDC dc, const char *text, RECT *rc, UINT format)
{
    DrawCp(dc, CP_UTF8, text, rc, format);
}

void DrawButton(HDC dc, RECT rc, const char *label, COLORREF fill)
{
    HBRUSH brush = CreateSolidBrush(fill);
    FillRect(dc, &rc, brush);
    DeleteObject(brush);
    SetBkMode(dc, TRANSPARENT);
    SetTextColor(dc, g_skin.text_main);
    DrawUtf8(dc, label, &rc, DT_CENTER | DT_VCENTER | DT_SINGLELINE);
}

void DrawPanel(HDC dc, RECT rc, COLORREF fill, COLORREF border)
{
    HBRUSH brush = CreateSolidBrush(fill);
    HPEN pen = CreatePen(PS_SOLID, 1, border);
    HGDIOBJ oldBrush = SelectObject(dc, brush);
    HGDIOBJ oldPen = SelectObject(dc, pen);
    Rectangle(dc, rc.left, rc.top, rc.right, rc.bottom);
    SelectObject(dc, oldBrush);
    SelectObject(dc, oldPen);
    DeleteObject(brush);
    DeleteObject(pen);
}

int Hit(RECT rc, int x, int y)
{
    return x >= rc.left && x <= rc.right && y >= rc.top && y <= rc.bottom;
}

int IsResultMode(void)
{
    return strcmp(g_mode, "result") == 0;
}

int IsStoppedMode(void)
{
    return strcmp(g_mode, "stopped") == 0;
}

RECT TabRect(int index)
{
    RECT rc = { 8 + index * 96, 34, 100 + index * 96, 58 };
    return rc;
}

RECT CloseRect(void)
{
    int right = NsLogicalW();
    RECT rc = { right - 28, 6, right - 8, 26 };
    /* 關閉鈕跟著目前可視寬度，收合右側數值後仍留在外框右上。 */
    return rc;
}

RECT InfoToggleRect(void)
{
    if (NsInfoCollapsed())
    {
        RECT rc = { WIN_LEFT - 40, 214, WIN_LEFT - 2, 246 };
        return rc;
    }
    {
        RECT rc = { WIN_W - 78, 36, WIN_W - 16, 58 };
        return rc;
    }
}

RECT PageHeaderRect(void)
{
    RECT rc = { 16, 78, 656, 94 };
    return rc;
}

RECT PageRowRect(int index)
{
    RECT rc = { 16, 98 + index * 30, 656, 124 + index * 30 };
    return rc;
}

RECT PageLevelRect(int index)
{
    RECT row = PageRowRect(index);
    RECT rc = { 42, row.top + 3, 110, row.bottom - 3 };
    return rc;
}

RECT PageDropRect(int index)
{
    RECT row = PageRowRect(index);
    RECT rc = { 114, row.top + 2, 400, row.bottom - 2 };
    return rc;
}

RECT PageValueRect(int index)
{
    RECT row = PageRowRect(index);
    RECT rc = { 408, row.top + 3, 500, row.bottom - 3 };
    return rc;
}

RECT PageRangeRect(int index)
{
    RECT row = PageRowRect(index);
    RECT rc = { 508, row.top, 608, row.bottom };
    return rc;
}

RECT PageClearRect(int index)
{
    RECT row = PageRowRect(index);
    RECT rc = { 616, row.top + 3, 648, row.bottom - 3 };
    return rc;
}

void DrawValueField(HDC dc, RECT rc, const char *text, int focused, int hovered, int placeholder)
{
    COLORREF border = focused ? RGB(0xE8, 0xC9, 0x5A) : hovered ? RGB(0x9E, 0x7E, 0x3E) : RGB(0x5A, 0x4A, 0x32);
    RECT textRc = { rc.left + 6, rc.top, rc.right - 4, rc.bottom };
    DrawPanel(dc, rc, RGB(0x11, 0x0E, 0x0B), border);
    SetBkMode(dc, TRANSPARENT);
    SetTextColor(dc, placeholder ? g_skin.text_hint : g_skin.text_main);
    DrawUtf8(dc, text, &textRc, DT_LEFT | DT_VCENTER | DT_SINGLELINE);
}

RECT ShieldRowRect(int index)
{
    RECT rc = { 16, 128 + index * 26, 684, 152 + index * 26 };
    return rc;
}

RECT ConfirmRect(void)
{
    /* 盾鎖按鈕上移，讓停機狀態列畫在按鈕下方，避免兩層字疊在一起。 */
    RECT rc = { 16, 396, 150, 424 };
    return rc;
}

RECT UnlockRect(void)
{
    RECT rc = { 160, 396, 294, 424 };
    return rc;
}

RECT StartRect(void)
{
    RECT rc = { 420, 514, 550, 548 };
    return rc;
}

RECT CancelRect(void)
{
    RECT rc = { 560, 514, 684, 548 };
    return rc;
}

RECT MaxScrollRect(void)
{
    RECT rc = { 92, 514, 176, 548 };
    return rc;
}

RECT MaxScrollLabelRect(void)
{
    RECT rc = { 12, 514, 88, 548 };
    return rc;
}

RECT TargetRect(void)
{
    RECT rc = { 12, 78, 180, 106 };
    return rc;
}

RECT RareLockRect(void)
{
    RECT rc = { 12, 118, 180, 146 };
    return rc;
}

RECT TargetOptionRect(int rare)
{
    RECT rc = { 190, 78 + rare * 24, 250, 100 + rare * 24 };
    return rc;
}

RECT MatchRect(void)
{
    /* 與第 10 列、狀態列、底排拉開，避免「要中 N / M」被字或彈窗壓住。 */
    RECT rc = { 16, 412, 250, 446 };
    return rc;
}

RECT ClearPageRect(void)
{
    RECT rc = { 258, 412, 378, 446 };
    return rc;
}

RECT StatusRect(void)
{
    /* 只供繪製。點擊不可 Hit 這塊，否則會蓋住「要中」或底排按鈕。 */
    RECT rc = { 12, 454, WIN_LEFT - 16, 480 };
    return rc;
}

RECT HintRect(void)
{
    RECT rc = { 12, 484, WIN_LEFT - 16, 508 };
    return rc;
}

RECT PickerMenuRect(void)
{
    RECT anchor = PageDropRect(g_editRow < 0 ? 0 : g_editRow);
    /* 觸發格與選單都在畫布面板座標，邊界夾在左欄與狀態列上方。 */
    RECT client = { 0, 0, WIN_LEFT, WIN_H };
    return NsCalcDropdownRect(anchor, client, PICKER_W, PICKER_H, PICKER_BOTTOM_BAR);
}

RECT PickerItemRect(int visible)
{
    RECT menu = PickerMenuRect();
    RECT rc = { menu.left + 6, menu.top + 46 + visible * 22, menu.right - 6, menu.top + 66 + visible * 22 };
    return rc;
}

RECT PickerPrevRect(void)
{
    RECT menu = PickerMenuRect();
    RECT rc = { menu.left + 8, menu.bottom - 24, menu.left + 88, menu.bottom - 4 };
    return rc;
}

RECT PickerNextRect(void)
{
    RECT menu = PickerMenuRect();
    RECT rc = { menu.right - 88, menu.bottom - 24, menu.right - 8, menu.bottom - 4 };
    return rc;
}

RECT PickerAllRect(void)
{
    RECT menu = PickerMenuRect();
    RECT rc = { menu.left + 8, menu.top + 24, menu.left + 72, menu.top + 44 };
    return rc;
}

RECT PickerPvpRect(void)
{
    RECT menu = PickerMenuRect();
    RECT rc = { menu.left + 80, menu.top + 24, menu.left + 144, menu.top + 44 };
    return rc;
}

RECT ResultStopRect(void)
{
    RECT rc = { 168, 368, 330, 400 };
    return rc;
}

RECT ResultResumeRect(void)
{
    RECT rc = { 370, 368, 532, 400 };
    return rc;
}

RECT ResultBoxRect(void)
{
    /* 底邊停在 404，讓下方「要中 N / M」仍看得到、點得到。 */
    RECT rc = { 120, 120, 580, 404 };
    return rc;
}

RECT ResultRowRect(int index)
{
    RECT rc = { 136, 198 + index * 16, 564, 214 + index * 16 };
    return rc;
}

int FilledOnTab(int tab)
{
    int i, n = 0;
    if (tab < 0 || tab > 4) return 0;
    for (i = 0; i < MAX_ROWS; i++) if (g_condType[tab][i] > 0) n++;
    return n;
}

static int PoolIsPvp(int index)
{
    return index >= 0 && index < g_poolCount && strncmp(g_poolName[index], "PVP", 3) == 0;
}

int FilteredPoolCount(void)
{
    int i, n = 0;
    for (i = 0; i < g_poolCount; i++)
        if (!g_pickerFilter || PoolIsPvp(i)) n++;
    return n;
}

int FilteredPoolIndex(int visible)
{
    int i, n = 0;
    if (visible < 0) return -1;
    for (i = 0; i < g_poolCount; i++)
    {
        if (g_pickerFilter && !PoolIsPvp(i)) continue;
        if (n == visible) return i;
        n++;
    }
    return -1;
}

int PickerPageCount(void)
{
    int count = FilteredPoolCount();
    int pages = (count + PICKER_PAGE - 1) / PICKER_PAGE;
    return pages < 1 ? 1 : pages;
}

int RangeFor(int type, int level, int *minValue, int *maxValue)
{
    int i;
    int found = 0;
    int lo = 0;
    int hi = 0;
    for (i = 0; i < g_rangeCount; i++)
    {
        if (g_rangeType[i] != type) continue;
        if (level != 0 && g_rangeLevel[i] != level) continue;
        if (!found || g_rangeMin[i] < lo) lo = g_rangeMin[i];
        if (!found || g_rangeMax[i] > hi) hi = g_rangeMax[i];
        found = 1;
    }
    if (!found) return 0;
    *minValue = lo;
    *maxValue = hi;
    return 1;
}

const char *CondLevelText(int level)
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

const char *LevelText(int level)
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

int NextLevel(int level)
{
    static const int order[] = { 0, 1, 2, 3, 4, 9, 10, 11, 12 };
    int i;
    for (i = 0; i < 8; i++)
        if (order[i] == level) return order[i + 1];
    return 0;
}

void DrawTab(HDC dc, int index, const char *label)
{
    RECT rc = TabRect(index);
    COLORREF fill = g_tab == index ? RGB(168, 132, 48) : RGB(48, 40, 32);
    DrawButton(dc, rc, label, fill);
}
