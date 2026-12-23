#include "ns_plugin.h"

HWND g_game;

typedef struct FindGameState
{
    DWORD pid;
    HWND best;
    int bestArea;
    int foundMain;
} FindGameState;

static int IsOurChromeClass(const char *cls)
{
    return strcmp(cls, "NosCoreUiOverlay") == 0
        || strcmp(cls, "NosCoreUiHud") == 0
        || strcmp(cls, "NosCoreUiHudTip") == 0;
}

static BOOL CALLBACK FindGame(HWND hwnd, LPARAM param)
{
    FindGameState *state = (FindGameState *)param;
    DWORD windowPid = 0;
    RECT rc;
    int area;
    int width;
    int height;
    char cls[64];
    GetWindowThreadProcessId(hwnd, &windowPid);
    if (windowPid != state->pid || !IsWindowVisible(hwnd))
        return TRUE;
    /* Overlay and the HUD button are top-level windows in this process.
       Anchoring to them makes the follow timer walk away from the game. */
    if (hwnd == g_overlay || NsHudIsChrome(hwnd)) return TRUE;
    cls[0] = 0;
    if (GetClassNameA(hwnd, cls, sizeof(cls)) > 0 && IsOurChromeClass(cls))
        return TRUE;
    if (!GetWindowRect(hwnd, &rc)) return TRUE;
    width = rc.right - rc.left;
    height = rc.bottom - rc.top;
    if (width < 320 || height < 240) return TRUE;
    area = width * height;
    /* Delphi owns TNosTaleMainF from the hidden TApplication window.
       Skipping owned windows leaves g_game empty, so the corner button never shows. */
    if (strcmp(cls, "TNosTaleMainF") == 0)
    {
        state->best = hwnd;
        state->bestArea = area;
        state->foundMain = 1;
        return FALSE;
    }
    if (!state->foundMain && area > state->bestArea)
    {
        state->bestArea = area;
        state->best = hwnd;
    }
    return TRUE;
}

void NsGameWndRefresh(void)
{
    FindGameState state;
    memset(&state, 0, sizeof(state));
    state.pid = GetCurrentProcessId();
    EnumWindows(FindGame, (LPARAM)&state);
    g_game = state.best;
}

HWND NsGameWnd(void)
{
    return g_game;
}
