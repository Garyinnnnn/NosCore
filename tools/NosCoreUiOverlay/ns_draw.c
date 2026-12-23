#include "ns_plugin.h"

void DrawCp(HDC dc, UINT cp, const char *text, RECT *rc, UINT format)
{
    wchar_t wide[256];
    MultiByteToWideChar(cp, 0, text, -1, wide, 256);
    DrawTextW(dc, wide, -1, rc, format);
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
    SetTextColor(dc, RGB(240, 230, 200));
    DrawUtf8(dc, label, &rc, DT_CENTER | DT_VCENTER | DT_SINGLELINE);
}

int Hit(RECT rc, int x, int y)
{
    return x >= rc.left && x <= rc.right && y >= rc.top && y <= rc.bottom;
}

RECT TabRect(int index)
{
    RECT rc = { 8 + index * 96, 34, 100 + index * 96, 58 };
    return rc;
}

RECT CloseRect(void)
{
    RECT rc = { WIN_W - 28, 6, WIN_W - 8, 26 };
    return rc;
}

RECT PageRowRect(int index)
{
    RECT rc = { 36, 128 + index * 26, 620, 150 + index * 26 };
    return rc;
}

RECT ShieldRowRect(int index)
{
    RECT rc = { 16, 128 + index * 26, 684, 152 + index * 26 };
    return rc;
}

RECT ConfirmRect(void)
{
    RECT rc = { 16, 456, 150, 484 };
    return rc;
}

RECT UnlockRect(void)
{
    RECT rc = { 160, 456, 294, 484 };
    return rc;
}

RECT StartRect(void)
{
    RECT rc = { 420, 492, 550, 518 };
    return rc;
}

RECT CancelRect(void)
{
    RECT rc = { 560, 492, 684, 518 };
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
    RECT rc = { 12, 456, 200, 484 };
    return rc;
}

RECT ClearPageRect(void)
{
    RECT rc = { 210, 456, 330, 484 };
    return rc;
}

RECT PickerRect(int index)
{
    RECT rc = { 390, 128 + index * 22, 684, 148 + index * 22 };
    return rc;
}

int FilledOnTab(int tab)
{
    int i, n = 0;
    if (tab < 0 || tab > 4) return 0;
    for (i = 0; i < MAX_ROWS; i++) if (g_condType[tab][i] > 0) n++;
    return n;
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
