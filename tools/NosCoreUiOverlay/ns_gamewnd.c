#include "ns_plugin.h"

HWND g_game;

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
    if (hwnd == g_overlay || NsHudIsChrome(hwnd)) return TRUE;
    if (GetClassNameA(hwnd, cls, sizeof(cls)) > 0
        && (strcmp(cls, "NosCoreUiOverlay") == 0 || strcmp(cls, "NosCoreUiHud") == 0 || strcmp(cls, "NosCoreUiHudTip") == 0))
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

void NsGameWndRefresh(void)
{
    g_gameCandidate = NULL;
    g_gameArea = 0;
    EnumWindows(FindGame, (LPARAM)GetCurrentProcessId());
    g_game = g_gameCandidate;
}

HWND NsGameWnd(void)
{
    return g_game;
}
