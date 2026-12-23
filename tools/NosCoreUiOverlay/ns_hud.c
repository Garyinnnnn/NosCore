#include "ns_plugin.h"

/* Measured from the live 1280x800 client: N and gear are 28px squares.
   N starts 64px left of the client right edge. The button sits 4px left of N,
   on the same baseline, 9px above the client bottom. */
#define HUD_BTN 28
#define HUD_GAP 4
#define HUD_N_FROM_RIGHT 64
#define HUD_BOTTOM_GAP 9
#define HUD_TIP_W 92
#define HUD_TIP_H 22

static int g_hudHover;
static int g_hudShown;

int NsHudIsChrome(HWND hwnd)
{
    return hwnd && (hwnd == g_hud || hwnd == g_hudTip);
}

static int GameIsForeground(void)
{
    HWND fg = GetForegroundWindow();
    DWORD fgPid = 0;
    if (!fg) return 0;
    GetWindowThreadProcessId(fg, &fgPid);
    return fgPid == GetCurrentProcessId();
}

static void HudHide(void)
{
    if (g_hud) ShowWindow(g_hud, SW_HIDE);
    if (g_hudTip) ShowWindow(g_hudTip, SW_HIDE);
    if (g_hudShown)
    {
        g_hudShown = 0;
        Log("hud hidden");
    }
}

static void HudPlace(void)
{
    RECT client;
    RECT now;
    POINT origin;
    POINT corner;
    int x;
    int y;
    if (!g_game || !IsWindow(g_game)) NsGameWndRefresh();
    if (!g_hud || !g_game || !IsWindow(g_game) || IsIconic(g_game) || !g_inGame || !GameIsForeground())
    {
        HudHide();
        return;
    }

    GetClientRect(g_game, &client);
    origin.x = 0;
    origin.y = 0;
    corner.x = client.right;
    corner.y = client.bottom;
    ClientToScreen(g_game, &origin);
    ClientToScreen(g_game, &corner);
    x = corner.x - HUD_N_FROM_RIGHT - HUD_GAP - HUD_BTN;
    y = corner.y - HUD_BOTTOM_GAP - HUD_BTN;
    if (x < origin.x + 4) x = origin.x + 4;
    if (y < origin.y + 4) y = origin.y + 4;
    GetWindowRect(g_hud, &now);
    if (now.left != x || now.top != y || !IsWindowVisible(g_hud))
        SetWindowPos(g_hud, HWND_TOPMOST, x, y, HUD_BTN, HUD_BTN, SWP_NOACTIVATE | SWP_SHOWWINDOW);
    if (!g_hudShown)
    {
        char line[96];
        g_hudShown = 1;
        sprintf(line, "hud shown %d,%d", x, y);
        Log(line);
    }

    if (g_hudHover && g_hudTip)
    {
        int tipX = x + HUD_BTN / 2 - HUD_TIP_W / 2;
        int tipY = y - HUD_TIP_H - 4;
        if (tipX < origin.x + 4) tipX = origin.x + 4;
        if (tipX + HUD_TIP_W > corner.x - 4) tipX = corner.x - 4 - HUD_TIP_W;
        if (tipY < origin.y + 4) tipY = y + HUD_BTN + 4;
        SetWindowPos(g_hudTip, HWND_TOPMOST, tipX, tipY, HUD_TIP_W, HUD_TIP_H, SWP_NOACTIVATE | SWP_SHOWWINDOW);
    }
    else if (g_hudTip)
    {
        ShowWindow(g_hudTip, SW_HIDE);
    }
}

static void HudOpenOrFocus(void)
{
    if (!g_inGame) return;
    if (g_overlay && IsWindowVisible(g_overlay))
    {
        ShowWindow(g_overlay, SW_SHOW);
        SetWindowPos(g_overlay, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_SHOWWINDOW);
        SetForegroundWindow(g_overlay);
        return;
    }
    SendUi("open", 0);
}

static LRESULT CALLBACK HudTipProc(HWND hwnd, UINT msg, WPARAM wp, LPARAM lp)
{
    if (msg == WM_PAINT)
    {
        PAINTSTRUCT ps;
        HDC dc = BeginPaint(hwnd, &ps);
        RECT rc;
        GetClientRect(hwnd, &rc);
        DrawPanel(dc, rc, RGB(0x12, 0x10, 0x0E), g_skin.border_gold);
        if (g_font) SelectObject(dc, g_font);
        SetBkMode(dc, TRANSPARENT);
        SetTextColor(dc, g_skin.border_gold);
        DrawUtf8(dc, "輔助強化", &rc, DT_CENTER | DT_VCENTER | DT_SINGLELINE);
        EndPaint(hwnd, &ps);
        return 0;
    }
    if (msg == WM_MOUSEACTIVATE) return MA_NOACTIVATE;
    return DefWindowProc(hwnd, msg, wp, lp);
}

static LRESULT CALLBACK HudProc(HWND hwnd, UINT msg, WPARAM wp, LPARAM lp)
{
    switch (msg)
    {
    case WM_PAINT:
    {
        PAINTSTRUCT ps;
        HDC dc = BeginPaint(hwnd, &ps);
        RECT rc;
        RECT inner;
        GetClientRect(hwnd, &rc);
        DrawPanel(dc, rc, g_hudHover ? RGB(0x29, 0x22, 0x19) : RGB(0x16, 0x13, 0x10), g_skin.border_gold);
        inner = rc;
        inner.left += 1;
        inner.top += 1;
        inner.right -= 1;
        inner.bottom -= 1;
        if (g_font) SelectObject(dc, g_font);
        SetBkMode(dc, TRANSPARENT);
        SetTextColor(dc, g_skin.text_main);
        DrawUtf8(dc, "輔", &inner, DT_CENTER | DT_VCENTER | DT_SINGLELINE);
        EndPaint(hwnd, &ps);
        return 0;
    }
    case WM_MOUSEMOVE:
        if (!g_hudHover)
        {
            TRACKMOUSEEVENT track;
            g_hudHover = 1;
            track.cbSize = sizeof(track);
            track.dwFlags = TME_LEAVE;
            track.hwndTrack = hwnd;
            track.dwHoverTime = 0;
            TrackMouseEvent(&track);
            InvalidateRect(hwnd, NULL, FALSE);
            HudPlace();
        }
        return 0;
    case WM_MOUSELEAVE:
        g_hudHover = 0;
        InvalidateRect(hwnd, NULL, FALSE);
        if (g_hudTip) ShowWindow(g_hudTip, SW_HIDE);
        return 0;
    case WM_LBUTTONUP:
        HudOpenOrFocus();
        return 0;
    case WM_MOUSEACTIVATE:
        return MA_NOACTIVATE;
    case WM_TIMER:
        HudPlace();
        return 0;
    }
    return DefWindowProc(hwnd, msg, wp, lp);
}

void NsHudCreate(HINSTANCE inst)
{
    WNDCLASSA wc;
    memset(&wc, 0, sizeof(wc));
    wc.lpfnWndProc = HudProc;
    wc.hInstance = inst;
    wc.lpszClassName = "NosCoreUiHud";
    wc.hCursor = LoadCursor(NULL, IDC_HAND);
    wc.hbrBackground = (HBRUSH)GetStockObject(NULL_BRUSH);
    RegisterClassA(&wc);

    memset(&wc, 0, sizeof(wc));
    wc.lpfnWndProc = HudTipProc;
    wc.hInstance = inst;
    wc.lpszClassName = "NosCoreUiHudTip";
    wc.hCursor = LoadCursor(NULL, IDC_ARROW);
    wc.hbrBackground = (HBRUSH)GetStockObject(NULL_BRUSH);
    RegisterClassA(&wc);

    g_hud = CreateWindowExA(WS_EX_TOPMOST | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE,
        "NosCoreUiHud", "輔助強化", WS_POPUP, 0, 0, HUD_BTN, HUD_BTN, NULL, NULL, inst, NULL);
    g_hudTip = CreateWindowExA(WS_EX_TOPMOST | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE,
        "NosCoreUiHudTip", "輔助強化", WS_POPUP, 0, 0, HUD_TIP_W, HUD_TIP_H, NULL, NULL, inst, NULL);
    if (!g_hud)
    {
        Log("hud create failed");
        return;
    }
    Log("hud created");
    SetTimer(g_hud, 1, 200, NULL);
}
