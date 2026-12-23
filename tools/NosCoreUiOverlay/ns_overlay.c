#include "ns_plugin.h"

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

DWORD WINAPI UiThread(LPVOID unused)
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
