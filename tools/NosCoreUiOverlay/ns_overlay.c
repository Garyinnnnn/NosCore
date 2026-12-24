#include "ns_plugin.h"

static RECT GearPickRect(void)
{
    RECT rc = { WIN_LEFT - 116, 6, WIN_LEFT - 36, 28 };
    return rc;
}

static RECT BagPickRect(void)
{
    RECT rc = { WIN_LEFT - 214, 6, WIN_LEFT - 122, 28 };
    return rc;
}

#define GEAR_PAGE 7

static RECT GearMenuRect(void)
{
    /* Seven rows plus a pager bar. The old 250px menu let the pager cover the last row. */
    RECT rc = { 250, 32, WIN_LEFT - 12, 292 };
    return rc;
}

static RECT GearMenuRowRect(int visible)
{
    RECT menu = GearMenuRect();
    RECT rc = { menu.left + 6, menu.top + 26 + visible * 28, menu.right - 6, menu.top + 52 + visible * 28 };
    return rc;
}

static void Big5ToUtf8(const char *src, char *out, int cap)
{
    wchar_t wide[128];
    out[0] = 0;
    if (!src) return;
    wide[0] = 0;
    MultiByteToWideChar(950, 0, src, -1, wide, 128);
    WideCharToMultiByte(CP_UTF8, 0, wide, -1, out, cap, NULL, NULL);
    out[cap - 1] = 0;
}

static void GearLine(int index, char *line, int cap)
{
    int slot = g_gearSlot[index];
    int vnum = NsBagVnum(slot);
    int upgrade = NsBagUpgrade(slot);
    const char *raw = vnum > 0 ? NsItemName(vnum) : NULL;
    char name[128];
    char shells[96];
    if (raw && raw[0]) Big5ToUtf8(raw, name, sizeof(name));
    else if (vnum > 0) sprintf(name, "#%d", vnum);
    else Big5ToUtf8(g_gearNames[index], name, sizeof(name));
    if (!name[0] && vnum > 0) sprintf(name, "#%d", vnum);
    NsGearShellSummary(slot, g_gearShells[index], shells, sizeof(shells));
    /* 格號用玩家看到的 1 起算，方便對上物品欄位置。 */
    if (upgrade > 0)
        _snprintf(line, cap, "[#%02d] %s R%d +%d | %s", slot + 1, name, g_gearRare[index], upgrade, shells);
    else
        _snprintf(line, cap, "[#%02d] %s R%d | %s", slot + 1, name, g_gearRare[index], shells);
    line[cap - 1] = 0;
}

static void DrawGearDetail(HDC dc)
{
    int index = g_gearHover;
    int slot;
    int i;
    char name[96];
    char shells[160];
    char line[240];
    RECT rc = { 168, 6, WIN_LEFT - 222, 28 };
    if (index < 0 || index >= g_gearCount)
    {
        index = -1;
        for (i = 0; i < g_gearCount; i++)
            if (g_gearSlot[i] == g_selectedSlot) index = i;
    }
    if (index < 0) 
    {
        RECT gr = { 200, 6, WIN_LEFT - 222, 28 };
        DrawServerText(dc, g_gear, &gr, DT_RIGHT | DT_VCENTER | DT_SINGLELINE);
        return;
    }
    slot = g_gearSlot[index];
    if (NsBagVnum(slot) > 0 && NsItemName(NsBagVnum(slot)))
        Big5ToUtf8(NsItemName(NsBagVnum(slot)), name, sizeof(name));
    else
        Big5ToUtf8(g_gearNames[index], name, sizeof(name));
    NsGearShellDetail(slot, g_gearShells[index], shells, sizeof(shells));
    _snprintf(line, sizeof(line), "[#%02d] %s R%d +%d | %s", slot + 1, name,
        g_gearRare[index], NsBagUpgrade(slot), shells);
    line[sizeof(line) - 1] = 0;
    SetTextColor(dc, g_gearStale ? g_skin.danger_hover : g_skin.border_gold);
    DrawUtf8(dc, line, &rc, DT_RIGHT | DT_VCENTER | DT_SINGLELINE | DT_END_ELLIPSIS);
}

static void DrawGearMenu(HDC dc)
{
    RECT menu;
    RECT title;
    int i;
    int shown;
    if (!g_gearMenu) return;
    menu = GearMenuRect();
    DrawPanel(dc, menu, RGB(0x12, 0x10, 0x0E), g_skin.border_gold);
    title = menu;
    title.bottom = menu.top + 24;
    SetTextColor(dc, g_skin.text_main);
    DrawUtf8(dc, "裝備欄", &title, DT_CENTER | DT_VCENTER | DT_SINGLELINE);
    shown = g_gearCount - g_gearOffset;
    if (shown > GEAR_PAGE) shown = GEAR_PAGE;
    for (i = 0; i < shown; i++)
    {
        int index = g_gearOffset + i;
        RECT row = GearMenuRowRect(i);
        RECT text = row;
        char line[180];
        int vnum = NsBagVnum(g_gearSlot[index]);
        DrawPanel(dc, row,
            (g_gearSlot[index] == g_selectedSlot || g_gearHover == index) ? RGB(0x29, 0x22, 0x19) : g_skin.bg_row_set,
            g_gearSlot[index] == g_selectedSlot ? g_skin.border_gold : g_skin.border_dim);
        NsDrawItemIcon(dc, vnum, row.left + 2, row.top + 2, 22);
        text.left += 28;
        GearLine(index, line, sizeof(line));
        SetTextColor(dc, g_skin.text_main);
        DrawUtf8(dc, line, &text, DT_LEFT | DT_VCENTER | DT_SINGLELINE | DT_END_ELLIPSIS);
    }
    if (g_gearCount == 0)
    {
        RECT empty = { menu.left + 8, menu.top + 40, menu.right - 8, menu.top + 64 };
        SetTextColor(dc, g_skin.text_hint);
        DrawUtf8(dc, "裝備欄沒有可強化的武器或防具", &empty, DT_LEFT | DT_VCENTER | DT_SINGLELINE);
    }
    if (g_gearCount > GEAR_PAGE)
    {
        RECT prev = { menu.left + 8, menu.bottom - 24, menu.left + 70, menu.bottom - 4 };
        RECT next = { menu.right - 70, menu.bottom - 24, menu.right - 8, menu.bottom - 4 };
        DrawButton(dc, prev, "上頁", RGB(48, 44, 36));
        DrawButton(dc, next, "下頁", RGB(48, 44, 36));
    }
}

static void DrawPicker(HDC dc)
{
    RECT menu;
    RECT title;
    RECT pageRc;
    char pageText[16];
    int shown;
    int i;
    int pages;
    int page;
    if (g_editRow < 0 || g_tab < 0 || g_tab > 4 || IsResultMode()) return;
    menu = PickerMenuRect();
    DrawPanel(dc, menu, RGB(0x12, 0x10, 0x0E), g_skin.border_gold);
    title = menu;
    title.bottom = menu.top + 22;
    SetTextColor(dc, g_skin.text_main);
    DrawUtf8(dc, "選擇盾效", &title, DT_CENTER | DT_VCENTER | DT_SINGLELINE);
    DrawButton(dc, PickerAllRect(), "全部", g_pickerFilter ? g_skin.bg_row_empty : RGB(96, 64, 24));
    DrawButton(dc, PickerPvpRect(), "PVP", g_pickerFilter ? RGB(96, 64, 24) : g_skin.bg_row_empty);
    shown = FilteredPoolCount() - g_poolOffset;
    if (shown > 6) shown = 6;
    for (i = 0; i < shown; i++)
    {
        int pool = FilteredPoolIndex(g_poolOffset + i);
        RECT item = PickerItemRect(i);
        COLORREF fill = (g_pickerHover == i) ? RGB(72, 56, 28) : g_skin.bg_row_set;
        if (pool < 0) continue;
        DrawPanel(dc, item, fill, g_pickerHover == i ? g_skin.border_gold : g_skin.border_dim);
        SetTextColor(dc, g_skin.text_main);
        DrawCp(dc, 950, g_poolName[pool], &item, DT_LEFT | DT_VCENTER | DT_SINGLELINE);
    }
    pages = PickerPageCount();
    page = g_poolOffset / 6 + 1;
    sprintf(pageText, "%d / %d", page, pages);
    pageRc = menu;
    pageRc.top = menu.bottom - 24;
    pageRc.bottom = menu.bottom - 4;
    SetTextColor(dc, g_skin.text_hint);
    DrawUtf8(dc, pageText, &pageRc, DT_CENTER | DT_VCENTER | DT_SINGLELINE);
    DrawButton(dc, PickerPrevRect(), "上一頁", g_poolOffset > 0 ? RGB(48, 44, 36) : RGB(36, 34, 32));
    DrawButton(dc, PickerNextRect(), "下一頁", g_poolOffset + 6 < FilteredPoolCount() ? RGB(48, 44, 36) : RGB(36, 34, 32));
}

static void FormatConsumed(char *out, int cap)
{
    char copy[160];
    char *ctx = NULL;
    char *item;
    int used = 0;
    out[0] = 0;
    if (!g_consumed[0] || strcmp(g_consumed, "-") == 0)
    {
        strncpy(out, "-", cap - 1);
        out[cap - 1] = 0;
        return;
    }
    strncpy(copy, g_consumed, sizeof(copy) - 1);
    copy[sizeof(copy) - 1] = 0;
    item = strtok_s(copy, ",", &ctx);
    while (item && used < cap - 1)
    {
        int vnum = 0, amount = 0;
        char piece[48];
        if (sscanf(item, "%d:%d", &vnum, &amount) == 2)
        {
            if (vnum == 1014) sprintf(piece, "賽爾 %d", amount);
            else sprintf(piece, "%d 次數 %d", vnum, amount);
            if (used > 0 && used < cap - 1) out[used++] = ' ';
            strncpy(out + used, piece, cap - 1 - used);
            used = (int)strlen(out);
        }
        item = strtok_s(NULL, ",", &ctx);
    }
    if (!out[0])
    {
        strncpy(out, g_consumed, cap - 1);
        out[cap - 1] = 0;
    }
}

static void DrawStatus(HDC dc)
{
    char line[240];
    RECT rc = StatusRect();
    /* 狀態列只畫字，不參與 Hit-test。 */
    if (g_escNotice)
    {
        SetTextColor(dc, g_skin.border_gold);
        DrawUtf8(dc, "已觸發 ESC 終止", &rc, DT_LEFT | DT_VCENTER | DT_SINGLELINE);
        return;
    }
    if (!IsStoppedMode() && (!g_stopReason[0] || strcmp(g_stopReason, "-") == 0))
    {
        SetTextColor(dc, g_skin.text_hint);
        DrawUtf8(dc, "狀態：待命", &rc, DT_LEFT | DT_VCENTER | DT_SINGLELINE);
        return;
    }
    sprintf(line, "本輪沖 %d 次，消耗符咒 %d 個｜累計沖 %d 次，消耗符咒 %d 個｜金幣 %d｜原因 %s",
        g_attempts, g_segmentScrolls, g_totalAttempts, g_totalScrolls, g_goldSpent, g_stopReason);
    SetTextColor(dc, g_skin.border_gold);
    DrawUtf8(dc, line, &rc, DT_LEFT | DT_VCENTER | DT_SINGLELINE | DT_END_ELLIPSIS);
}

static void DrawResult(HDC dc)
{
    RECT box = ResultBoxRect();
    RECT title = { 136, 132, 564, 156 };
    RECT hint = { 136, 156, 564, 178 };
    int i;
    if (!IsResultMode()) return;
    /* 切到盾鎖時收起清單，讓鎖定列可點；保留停止／繼續，避免暫停態無法收尾。 */
    if (g_tab == TAB_SHIELD)
    {
        /* 盾鎖確認鈕在 y=396，停止／繼續下移，避免蓋住鎖定操作。 */
        RECT stop = { 168, 430, 330, 458 };
        RECT resume = { 370, 430, 532, 458 };
        DrawButton(dc, stop, "保留並停止", RGB(64, 40, 40));
        DrawButton(dc, resume, "繼續沖", RGB(120, 84, 28));
        return;
    }
    DrawPanel(dc, box, RGB(0x12, 0x10, 0x0E), g_skin.border_gold);
    SetTextColor(dc, g_skin.border_gold);
    DrawUtf8(dc, "條件已達成，已暫停強化", &title, DT_LEFT | DT_VCENTER | DT_SINGLELINE);
    SetTextColor(dc, g_skin.text_hint);
    if (strcmp(g_hitKind, "rare") == 0) DrawUtf8(dc, "稀鎖已達目標稀有度。關閉視窗即停止。", &hint, DT_LEFT | DT_VCENTER | DT_SINGLELINE);
    else if (strcmp(g_hitKind, "both") == 0) DrawUtf8(dc, "頁條件與稀鎖皆已達成。關閉視窗即停止。", &hint, DT_LEFT | DT_VCENTER | DT_SINGLELINE);
    else DrawUtf8(dc, "高亮列為符合條件的盾效。關閉視窗即停止。", &hint, DT_LEFT | DT_VCENTER | DT_SINGLELINE);
    {
        char stats[220];
        RECT statsRc = { 136, 176, 564, 196 };
        sprintf(stats, "本輪沖 %d 次，符咒 %d 個｜累計沖 %d 次，符咒 %d 個｜原因 %s",
            g_attempts, g_segmentScrolls, g_totalAttempts, g_totalScrolls, g_stopReason);
        DrawUtf8(dc, stats, &statsRc, DT_LEFT | DT_VCENTER | DT_SINGLELINE);
    }
    /* 彈窗要列出與右側現時裝備數值相同的完整盾效，不可只畫前 7 條。 */
    for (i = 0; i < g_count; i++)
    {
        char line[160];
        RECT row = ResultRowRect(i);
        sprintf(line, "%d.  %s  %s  %d", i + 1, LevelText(g_levels[i]), g_names[i], g_values[i]);
        if (g_hitSlot[i]) DrawPanel(dc, row, RGB(72, 56, 28), g_skin.border_gold);
        SetTextColor(dc, g_hitSlot[i] ? g_skin.text_main : g_skin.text_hint);
        DrawCp(dc, 950, line, &row, DT_LEFT | DT_VCENTER | DT_SINGLELINE);
    }
    DrawButton(dc, ResultStopRect(), "保留並停止", RGB(64, 40, 40));
    DrawButton(dc, ResultResumeRect(), "繼續沖", RGB(120, 84, 28));
}

static void LogMatchProbe(const char *where, int x, int y, int hit, int entered)
{
    RECT rc = MatchRect();
    RECT scaled;
    int filled = (g_tab >= 0 && g_tab <= 4) ? FilledOnTab(g_tab) : 0;
    int enabled = filled > 0;
    int logicalW = NsLogicalW();
    int formW = g_fitFormW > 0 ? g_fitFormW : logicalW;
    int formH = g_fitFormH > 0 ? g_fitFormH : WIN_H;
    char line[280];
    if (logicalW < 1) logicalW = 1;
    /* 縮放後座標：邏輯 rect 乘上目前表單實際寬高。 */
    scaled.left = rc.left * formW / logicalW;
    scaled.top = rc.top * formH / WIN_H;
    scaled.right = rc.right * formW / logicalW;
    scaled.bottom = rc.bottom * formH / WIN_H;
    sprintf(line,
        "match probe %s click %d,%d rect %d,%d-%d,%d scaled %d,%d-%d,%d form %dx%d logical %dx%d filled %d enabled %d hit %d entered %d tab %d edit %d result %d picker %d",
        where, x, y, rc.left, rc.top, rc.right, rc.bottom,
        scaled.left, scaled.top, scaled.right, scaled.bottom,
        formW, formH, logicalW, WIN_H, filled, enabled, hit, entered,
        g_tab, g_editMatch, IsResultMode(), g_editRow);
    Log(line);
}

static int HandleMatchClick(HWND hwnd, int x, int y, const char *where)
{
    int filled;
    int hit;
    if (g_tab < 0 || g_tab > 4) return 0;
    hit = Hit(MatchRect(), x, y);
    if (!hit) return 0;
    filled = FilledOnTab(g_tab);
    /* 下拉選單若還開著，先收合，避免「要中」被父層選單吃掉。 */
    if (g_editRow >= 0)
    {
        g_editRow = -1;
        g_pickerHover = -1;
    }
    if (filled > 0) BeginMatchEdit(hwnd);
    LogMatchProbe(where, x, y, 1, filled > 0 && g_editMatch);
    InvalidateRect(hwnd, NULL, FALSE);
    return 1;
}

static int HandlePickerClick(HWND hwnd, int x, int y)
{
    int i;
    int shown;
    if (g_editRow < 0 || g_tab < 0 || g_tab > 4) return 0;
    /* 選單開啟時若點到「要中」，交給 Match 處理，不把這次點擊只當成關閉選單。 */
    if (Hit(MatchRect(), x, y))
        return HandleMatchClick(hwnd, x, y, "picker");
    if (Hit(PickerAllRect(), x, y))
    {
        g_pickerFilter = 0;
        g_poolOffset = 0;
        InvalidateRect(hwnd, NULL, FALSE);
        return 1;
    }
    if (Hit(PickerPvpRect(), x, y))
    {
        g_pickerFilter = 1;
        g_poolOffset = 0;
        InvalidateRect(hwnd, NULL, FALSE);
        return 1;
    }
    if (Hit(PickerPrevRect(), x, y))
    {
        if (g_poolOffset >= 6) g_poolOffset -= 6;
        InvalidateRect(hwnd, NULL, FALSE);
        return 1;
    }
    if (Hit(PickerNextRect(), x, y))
    {
        if (g_poolOffset + 6 < FilteredPoolCount()) g_poolOffset += 6;
        InvalidateRect(hwnd, NULL, FALSE);
        return 1;
    }
    shown = FilteredPoolCount() - g_poolOffset;
    if (shown > 6) shown = 6;
    for (i = 0; i < shown; i++)
    {
        if (Hit(PickerItemRect(i), x, y))
        {
            int pool = FilteredPoolIndex(g_poolOffset + i);
            if (pool >= 0)
            {
                g_condType[g_tab][g_editRow] = g_poolType[pool];
                SendCondition(g_tab, g_editRow);
            }
            g_editRow = -1;
            g_pickerHover = -1;
            InvalidateRect(hwnd, NULL, FALSE);
            return 1;
        }
    }
    if (Hit(PickerMenuRect(), x, y)) return 1;
    /* Outside click only closes the menu so the covered X cannot fire. */
    g_editRow = -1;
    g_pickerHover = -1;
    InvalidateRect(hwnd, NULL, FALSE);
    return 1;
}

static LRESULT CALLBACK OverlayProc(HWND hwnd, UINT msg, WPARAM wp, LPARAM lp)
{
    switch (msg)
    {
    case WM_ERASEBKGND:
        /* 底層不再先擦成背景色，避免浮動選單與頁面互相閃爍。 */
        return 1;
    case WM_NSGEAR:
        NsGearInfoEnsure();
        InvalidateRect(hwnd, NULL, FALSE);
        return 0;
    case WM_NSUI:
        if (wp == 0)
        {
            g_editMatch = 0;
            g_editValueRow = -1;
            g_targetMenu = 0;
            g_editRow = -1;
            NsGearClearSelection();
            NsNativeWinRequestShow(0);
            ShowWindow(hwnd, SW_HIDE);
        }
        else
        {
            /* 輔助視窗改由遊戲原生表單顯示，這個 HWND 只收訊息。 */
            NsNativeWinRequestShow(1);
            NsGearInfoEnsure();
        }
        return 0;
    case WM_NSWHEEL:
        if (NsGearInfoWheel((int)wp, (int)lp))
            return 0;
        if (g_editRow >= 0 && g_tab >= 0 && g_tab <= 4 && !IsResultMode())
        {
            int delta = (int)lp;
            if (delta > 0 && g_poolOffset >= 6) g_poolOffset -= 6;
            else if (delta < 0 && g_poolOffset + 6 < FilteredPoolCount()) g_poolOffset += 6;
            g_pickerHover = -1;
        }
        return 0;
    case WM_MOUSEACTIVATE:
        return MA_ACTIVATE;
    case WM_KEYDOWN:
    case WM_SYSKEYDOWN:
        if (wp == VK_ESCAPE)
        {
            char line[120];
            int running = NsAssistRunning();
            sprintf(line, "esc layer=overlay-keydown running=%d editMatch=%d", running, g_editMatch);
            Log(line);
            if (running)
            {
                /* 隱藏 overlay 若搶到焦點，ESC 不會進遊戲 WndProc。進行中一律取消。 */
                NsAssistRequestCancel();
                return 0;
            }
        }
        break;
    case WM_CHAR:
        if (wp == 27)
        {
            char line[120];
            int running = NsAssistRunning();
            sprintf(line, "esc layer=overlay-char running=%d editMatch=%d", running, g_editMatch);
            Log(line);
            if (running)
            {
                NsAssistRequestCancel();
                return 0;
            }
        }
        if (IsResultMode() && !g_editMatch && g_editValueRow < 0) return 0;
        if (g_editMaxScrolls || ((g_editMatch || g_editValueRow >= 0) && g_tab >= 0 && g_tab <= 4))
        {
            char *draft = g_editMaxScrolls ? g_maxScrollDraft : (g_editMatch ? g_matchDraft : g_valueDraft);
            int cap = g_editMaxScrolls ? (int)sizeof(g_maxScrollDraft) : (g_editMatch ? (int)sizeof(g_matchDraft) : (int)sizeof(g_valueDraft));
            int digits = g_editMaxScrolls ? 5 : (g_editMatch ? 2 : 4);
            if (wp == '\r')
            {
                if (g_editMaxScrolls) CommitMaxScrollDraft();
                else if (g_editMatch) CommitMatchDraft();
                else CommitValueDraft();
                InvalidateRect(hwnd, NULL, FALSE);
                return 0;
            }
            if (wp == '\b')
            {
                BackspaceDraft(draft);
                InvalidateRect(hwnd, NULL, FALSE);
                return 0;
            }
            if (wp >= '0' && wp <= '9' && (g_editFresh || (int)strlen(draft) < digits))
            {
                AppendDigit(draft, cap, (char)wp);
                InvalidateRect(hwnd, NULL, FALSE);
                return 0;
            }
        }
        return 0;
    case WM_PAINT:
    {
        PAINTSTRUCT ps;
        BeginPaint(hwnd, &ps);
        EndPaint(hwnd, &ps);
        return 0;
    }
    case WM_LBUTTONDOWN:
    {
        int x = (short)LOWORD(lp);
        int y = (short)HIWORD(lp);
        int i;
        static DWORD lastDownTick;
        static int lastDownX;
        static int lastDownY;
        DWORD nowTick = GetTickCount();
        /* HUD 與 VMT 若各送一次 DOWN，第二次會把剛進入的「要中」編輯立刻提交。 */
        if (lastDownTick && nowTick - lastDownTick < 80
            && abs(x - lastDownX) < 8 && abs(y - lastDownY) < 8)
        {
            Log("match probe overlay-down duplicate ignored");
            return 0;
        }
        lastDownTick = nowTick;
        lastDownX = x;
        lastDownY = y;
        LogMatchProbe("overlay-down", x, y, Hit(MatchRect(), x, y), 0);
        if (IsResultMode())
        {
            RECT stop = ResultStopRect();
            RECT resume = ResultResumeRect();
            if (g_tab == TAB_SHIELD)
            {
                stop.top = 430; stop.bottom = 458;
                resume.top = 430; resume.bottom = 458;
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
            if (Hit(stop, x, y) || Hit(CloseRect(), x, y))
            {
                SendUi("stop", 0);
                return 0;
            }
            if (Hit(resume, x, y))
            {
                SendUiMaxScrolls("resume");
                return 0;
            }
            if (NsInfoCanToggle() && Hit(InfoToggleRect(), x, y))
            {
                NsInfoToggle();
                InvalidateRect(hwnd, NULL, FALSE);
                return 0;
            }
            for (i = 0; i < TAB_COUNT; i++)
            {
                if (Hit(TabRect(i), x, y))
                {
                    g_tab = i;
                    g_editRow = -1;
                    g_targetMenu = 0;
                    InvalidateRect(hwnd, NULL, FALSE);
                    return 0;
                }
            }
            /* 彈窗盾效列只帶到盾鎖分頁並選取該條，不送 set，避免覆寫頁一條件。 */
            if (g_tab != TAB_SHIELD)
            {
                for (i = 0; i < g_count; i++)
                {
                    if (Hit(ResultRowRect(i), x, y))
                    {
                        g_tab = TAB_SHIELD;
                        g_pick = i + 1;
                        InvalidateRect(hwnd, NULL, FALSE);
                        return 0;
                    }
                }
            }
            else
            {
                if (g_locked == 0)
                {
                    for (i = 0; i < g_count; i++)
                    {
                        if (Hit(ShieldRowRect(i), x, y))
                        {
                            g_pick = i + 1;
                            InvalidateRect(hwnd, NULL, FALSE);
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
                return 0;
            }
            /* 右側 X 與下方「要中」在彈窗外，暫停時仍可關掉條件 5/7。不開放下拉，避免誤改頁一。 */
            if (g_tab >= 0 && g_tab <= 4)
            {
                if (HandleMatchClick(hwnd, x, y, "result"))
                    return 0;
                if (Hit(ClearPageRect(), x, y))
                {
                    SendUiPage("clear", 0, g_tab);
                    return 0;
                }
                for (i = 0; i < MAX_ROWS; i++)
                {
                    if (Hit(PageClearRect(i), x, y) && g_condType[g_tab][i] > 0)
                    {
                        g_condLevel[g_tab][i] = 0;
                        g_condType[g_tab][i] = 0;
                        g_condValue[g_tab][i] = -1;
                        SendCondition(g_tab, i);
                        return 0;
                    }
                }
            }
            return 0;
        }
        if (NsInfoCanToggle() && Hit(InfoToggleRect(), x, y))
        {
            NsInfoToggle();
            InvalidateRect(hwnd, NULL, FALSE);
            return 0;
        }
        if (Hit(CloseRect(), x, y) || Hit(CancelRect(), x, y))
        {
            g_editMatch = 0;
            g_editValueRow = -1;
            g_editMaxScrolls = 0;
            NsGearClearSelection();
            SendUi("cancel", 0);
            return 0;
        }
        if (!IsResultMode() && Hit(MaxScrollRect(), x, y))
        {
            BeginMaxScrollEdit(hwnd);
            InvalidateRect(hwnd, NULL, FALSE);
            return 0;
        }
        if (g_editMaxScrolls) CommitMaxScrollDraft();
        /* 「要中」先於下拉、條件列與狀態列處理，避免文字或父容器把點擊吃掉。 */
        if (HandleMatchClick(hwnd, x, y, "overlay"))
            return 0;
        /* Header drag uses y < 32, which also covers the equipment buttons. Handle those first. */
        if (Hit(BagPickRect(), x, y))
        {
            NsBagPickToggle();
            InvalidateRect(hwnd, NULL, FALSE);
            return 0;
        }
        if (Hit(GearPickRect(), x, y) && (g_gearCount > 0 || strcmp(g_blockReason, "-") != 0))
        {
            g_gearMenu = !g_gearMenu;
            g_gearOffset = 0;
            g_gearHover = -1;
            InvalidateRect(hwnd, NULL, FALSE);
            return 0;
        }
        if (g_editRow >= 0 && g_tab >= 0 && g_tab <= 4)
        {
            HandlePickerClick(hwnd, x, y);
            return 0;
        }
        {
            int keepMatch = (g_tab >= 0 && g_tab <= 4) && Hit(MatchRect(), x, y);
            int keepValue = 0;
            if (g_editValueRow >= 0 && g_tab >= 0 && g_tab <= 4)
                keepValue = Hit(PageValueRect(g_editValueRow), x, y);
            if (!keepMatch && !keepValue) CommitActiveEdits();
        }
        for (i = 0; i < TAB_COUNT; i++)
        {
            if (Hit(TabRect(i), x, y))
            {
                g_tab = i;
                g_editRow = -1;
                g_targetMenu = 0;
                InvalidateRect(hwnd, NULL, FALSE);
                return 0;
            }
        }
        if (y < 32 && !Hit(CloseRect(), x, y) && !Hit(GearPickRect(), x, y) && !Hit(BagPickRect(), x, y))
        {
            /* 原生表單自己拖曳，不再移動外部 popup。 */
            if (NsNativeWinActive()) return 0;
            POINT pt;
            RECT now;
            GetCursorPos(&pt);
            GetWindowRect(hwnd, &now);
            g_dragging = 1;
            g_dragDx = pt.x - now.left;
            g_dragDy = pt.y - now.top;
            /* 不擷取滑鼠，避免同機另一個客戶端在拖曳期間點不到。 */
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
                        InvalidateRect(hwnd, NULL, FALSE);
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
                InvalidateRect(hwnd, NULL, FALSE);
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
            if (Hit(ClearPageRect(), x, y))
            {
                SendUiPage("clear", 0, g_tab);
                return 0;
            }
            for (i = 0; i < MAX_ROWS; i++)
            {
                if (Hit(PageLevelRect(i), x, y))
                {
                    g_condLevel[g_tab][i] = NextLevel(g_condLevel[g_tab][i]);
                    if (g_condType[g_tab][i] > 0) SendCondition(g_tab, i);
                    InvalidateRect(hwnd, NULL, FALSE);
                    return 0;
                }
                if (Hit(PageDropRect(i), x, y))
                {
                    g_editRow = i;
                    g_poolOffset = 0;
                    g_pickerHover = -1;
                    InvalidateRect(hwnd, NULL, FALSE);
                    return 0;
                }
                if (Hit(PageValueRect(i), x, y) && g_condType[g_tab][i] > 0)
                {
                    BeginValueEdit(hwnd, i);
                    InvalidateRect(hwnd, NULL, FALSE);
                    return 0;
                }
                if (Hit(PageClearRect(i), x, y))
                {
                    g_condLevel[g_tab][i] = 0;
                    g_condType[g_tab][i] = 0;
                    g_condValue[g_tab][i] = -1;
                    SendCondition(g_tab, i);
                    return 0;
                }
            }
        }
        if (g_gearMenu)
        {
            int shown = g_gearCount - g_gearOffset;
            if (shown > GEAR_PAGE) shown = GEAR_PAGE;
            for (i = 0; i < shown; i++)
            {
                if (Hit(GearMenuRowRect(i), x, y))
                {
                    NsSelectGearSlot(g_gearSlot[g_gearOffset + i]);
                    InvalidateRect(hwnd, NULL, FALSE);
                    return 0;
                }
            }
            if (g_gearCount > GEAR_PAGE)
            {
                RECT menu = GearMenuRect();
                RECT prev = { menu.left + 8, menu.bottom - 24, menu.left + 70, menu.bottom - 4 };
                RECT next = { menu.right - 70, menu.bottom - 24, menu.right - 8, menu.bottom - 4 };
                if (Hit(prev, x, y) && g_gearOffset >= GEAR_PAGE) g_gearOffset -= GEAR_PAGE;
                else if (Hit(next, x, y) && g_gearOffset + GEAR_PAGE < g_gearCount) g_gearOffset += GEAR_PAGE;
            }
            if (!Hit(GearMenuRect(), x, y) && !Hit(GearPickRect(), x, y))
            {
                g_gearMenu = 0;
                g_gearHover = -1;
            }
            else if (Hit(GearPickRect(), x, y))
            {
                g_gearMenu = 0;
                g_gearHover = -1;
            }
            InvalidateRect(hwnd, NULL, FALSE);
            return 0;
        }
        if (Hit(StartRect(), x, y))
        {
            if (NsGearSelectionStale())
            {
                InvalidateRect(hwnd, NULL, FALSE);
                return 0;
            }
            if (!g_canStart) return 0;
            /* 開始前先關原生情報窗。右側現時裝備數值不重畫、也不清選取格。 */
            NsNativeInfoDismiss();
            CommitMaxScrollDraft();
            if (IsStoppedMode() && (strcmp(g_stopReason, "MaxAttempts") == 0 || strcmp(g_stopReason, "MaxScrolls") == 0))
                SendUiMaxScrolls("resume");
            else SendUiMaxScrolls("start");
        }
        return 0;
    }
    case WM_RBUTTONDOWN:
    {
        int x = (short)LOWORD(lp);
        int y = (short)HIWORD(lp);
        int i;
        if (IsResultMode() || g_tab == TAB_SHIELD || g_tab == TAB_RARELOCK) return 0;
        if (g_editRow >= 0) return 0;
        if (g_editMatch) CommitMatchDraft();
        for (i = 0; i < MAX_ROWS; i++)
        {
            if (Hit(PageValueRect(i), x, y) && g_condType[g_tab][i] > 0)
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
    case WM_MOUSEWHEEL:
    {
        POINT pt;
        pt.x = (short)LOWORD(lp);
        pt.y = (short)HIWORD(lp);
        ScreenToClient(hwnd, &pt);
        if (NsGearInfoWheel(pt.x, GET_WHEEL_DELTA_WPARAM(wp)))
        {
            InvalidateRect(hwnd, NULL, FALSE);
            return 0;
        }
    }
        if (g_editRow >= 0 && g_tab >= 0 && g_tab <= 4 && !IsResultMode())
        {
            int delta = GET_WHEEL_DELTA_WPARAM(wp);
            if (delta > 0 && g_poolOffset >= 6) g_poolOffset -= 6;
            else if (delta < 0 && g_poolOffset + 6 < FilteredPoolCount()) g_poolOffset += 6;
            g_pickerHover = -1;
            InvalidateRect(hwnd, NULL, FALSE);
        }
        return 0;
    case WM_MOUSEMOVE:
    {
        int x = (short)LOWORD(lp);
        int y = (short)HIWORD(lp);
        int i;
        int hover = -1;
        int clear = -1;
        int valueHover = -1;
        if (g_dragging && !NsNativeWinActive())
        {
            POINT pt;
            GetCursorPos(&pt);
            SetWindowPos(hwnd, HWND_TOPMOST, pt.x - g_dragDx, pt.y - g_dragDy, WIN_W, WIN_H, SWP_NOACTIVATE);
            return 0;
        }
        if (g_editRow >= 0 && g_tab >= 0 && g_tab <= 4 && !IsResultMode())
        {
            int shown = FilteredPoolCount() - g_poolOffset;
            if (shown > 6) shown = 6;
            for (i = 0; i < shown; i++)
                if (Hit(PickerItemRect(i), x, y)) hover = i;
        }
        else if (g_tab >= 0 && g_tab <= 4 && !IsResultMode())
        {
            for (i = 0; i < MAX_ROWS; i++)
            {
                if (Hit(PageClearRect(i), x, y)) clear = i;
                if (Hit(PageValueRect(i), x, y) && g_condType[g_tab][i] > 0) valueHover = i;
            }
        }
        if (g_gearMenu)
        {
            int shown = g_gearCount - g_gearOffset;
            int gearHover = -1;
            if (shown > GEAR_PAGE) shown = GEAR_PAGE;
            for (i = 0; i < shown; i++)
                if (Hit(GearMenuRowRect(i), x, y)) gearHover = g_gearOffset + i;
            if (gearHover != g_gearHover)
            {
                g_gearHover = gearHover;
                InvalidateRect(hwnd, NULL, FALSE);
            }
        }
        if (hover != g_pickerHover || clear != g_hoverClear || valueHover != g_hoverValue)
        {
            g_pickerHover = hover;
            g_hoverClear = clear;
            g_hoverValue = valueHover;
            InvalidateRect(hwnd, NULL, FALSE);
        }
        return 0;
    }
    case WM_LBUTTONUP:
        if (g_dragging)
        {
            RECT game;
            RECT now;
            g_dragging = 0;
            if (GetCapture() == hwnd)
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
        NsAssistPollEsc();
        NsBagPickAttach();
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
    wc.hbrBackground = (HBRUSH)GetStockObject(NULL_BRUSH);
    RegisterClassA(&wc);
    g_font = CreateFontA(16, 0, 0, 0, FW_NORMAL, 0, 0, 0, DEFAULT_CHARSET, 0, 0, 0, 0, "Microsoft JhengHei");
    g_selectedSlot = -1;
    NsItemsLoad();
    LoadOffset();
    g_editRow = -1;
    g_editValueRow = -1;
    /* 隱藏訊息視窗：保留 WM_NSUI／WM_NSGEAR，不再顯示外部輔助視窗。 */
    g_overlay = CreateWindowExA(WS_EX_TOOLWINDOW, "NosCoreUiOverlay", "輔助強化視窗",
        WS_POPUP, 200, 160, WIN_W, WIN_H, NULL, NULL, wc.hInstance, NULL);
    SetTimer(g_overlay, 1, 40, NULL);
    NsHudCreate(wc.hInstance);
    while (GetMessage(&msg, NULL, 0, 0) > 0)
    {
        TranslateMessage(&msg);
        DispatchMessage(&msg);
    }
    return 0;
}

void NsAssistRender(HDC windowDc)
{
        HDC dc;
        HDC memDc;
        HBITMAP memBmp;
        HGDIOBJ oldBmp;
        RECT client;
        HBRUSH bg;
        int i;
        static const char *tabs[] = { "頁一", "頁二", "頁三", "頁四", "頁五", "盾鎖", "稀鎖" };
        client.left = 0;
        client.top = 0;
        client.right = WIN_W;
        client.bottom = WIN_H;
        /* 記憶體雙緩衝：整窗先畫到相容 DC，再一次 BitBlt，避免 hover 時反覆擦除。 */
        memDc = CreateCompatibleDC(windowDc);
        memBmp = memDc ? CreateCompatibleBitmap(windowDc, client.right, client.bottom) : NULL;
        oldBmp = NULL;
        if (memDc && memBmp)
        {
            oldBmp = SelectObject(memDc, memBmp);
            dc = memDc;
        }
        else
        {
            dc = windowDc;
        }
        bg = CreateSolidBrush(g_skin.bg_panel);
        FillRect(dc, &client, bg);
        DeleteObject(bg);
        SelectObject(dc, g_font);
        SetBkMode(dc, TRANSPARENT);
        SetTextColor(dc, g_skin.border_gold);
        {
            RECT tr = { 12, 6, 160, 28 };
            DrawUtf8(dc, "輔助強化視窗", &tr, DT_LEFT | DT_VCENTER | DT_SINGLELINE);
            DrawGearDetail(dc);
            DrawButton(dc, BagPickRect(), "點選背包", g_bagPick ? RGB(96, 64, 24) : RGB(48, 44, 36));
            DrawButton(dc, GearPickRect(), "裝備欄", g_gearMenu ? RGB(96, 64, 24) : RGB(48, 44, 36));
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
            SetTextColor(dc, g_skin.text_hint);
            DrawUtf8(dc, "鎖定整組盾效，只重骰稀有度。達到目標稀有度即停止；稀鎖開啟時頁條件不生效。", &hintRc, DT_LEFT | DT_WORDBREAK);
        }
        else if (g_tab != TAB_SHIELD)
        {
            char match[48];
            int filled = FilledOnTab(g_tab);
            int shownK = g_match[g_tab] > 0 ? g_match[g_tab] : filled;
            RECT hintRc = { 16, 60, 684, 74 };
            RECT header = PageHeaderRect();
            RECT headNum = { 16, header.top, 40, header.bottom };
            RECT headLevel = { 42, header.top, 110, header.bottom };
            RECT headName = { 114, header.top, 400, header.bottom };
            RECT headValue = { 408, header.top, 608, header.bottom };
            RECT headClear = { 616, header.top, 648, header.bottom };
            SetTextColor(dc, g_skin.text_hint);
            DrawUtf8(dc, "任何一頁達成即停止；數值空白＝任何數值。", &hintRc, DT_LEFT | DT_VCENTER | DT_SINGLELINE);
            DrawPanel(dc, header, g_skin.bg_row_empty, g_skin.border_dim);
            SetTextColor(dc, g_skin.text_hint);
            DrawUtf8(dc, "#", &headNum, DT_CENTER | DT_VCENTER | DT_SINGLELINE);
            DrawUtf8(dc, "等級", &headLevel, DT_CENTER | DT_VCENTER | DT_SINGLELINE);
            DrawUtf8(dc, "盾效名稱", &headName, DT_LEFT | DT_VCENTER | DT_SINGLELINE);
            DrawUtf8(dc, "最低數值 / 合法範圍", &headValue, DT_LEFT | DT_VCENTER | DT_SINGLELINE);
            DrawUtf8(dc, "清除", &headClear, DT_CENTER | DT_VCENTER | DT_SINGLELINE);
            for (i = 0; i < MAX_ROWS; i++)
            {
                char num[8];
                char value[24];
                char range[24];
                RECT rr = PageRowRect(i);
                RECT numRc = { 16, rr.top, 40, rr.bottom };
                RECT levelRc = PageLevelRect(i);
                RECT drop = PageDropRect(i);
                RECT val = PageValueRect(i);
                RECT rangeRc = PageRangeRect(i);
                RECT del = PageClearRect(i);
                int type = g_condType[g_tab][i];
                int minValue = 0;
                int maxValue = 0;
                int hasRange = type > 0 && RangeFor(type, g_condLevel[g_tab][i], &minValue, &maxValue);
                int focused = g_editValueRow == i;
                int placeholder = 0;
                int over = 0;
                COLORREF rowFill = type > 0 ? g_skin.bg_row_set : g_skin.bg_row_empty;
                COLORREF rowBorder = type > 0 ? g_skin.border_gold : g_skin.border_dim;
                sprintf(num, "%d", i + 1);
                range[0] = 0;
                DrawPanel(dc, rr, rowFill, rowBorder);
                if (focused)
                {
                    sprintf(value, "%s|", g_valueDraft);
                    if (!g_valueDraft[0]) placeholder = 0;
                    if (g_valueDraft[0] && hasRange)
                    {
                        int typed = atoi(g_valueDraft);
                        over = typed < minValue || typed > maxValue;
                    }
                }
                else if (type <= 0 || g_condValue[g_tab][i] < 0)
                {
                    strcpy(value, "任意");
                    placeholder = 1;
                }
                else sprintf(value, ">=%d", g_condValue[g_tab][i]);
                if (hasRange) sprintf(range, over ? "超出 %d–%d" : "%d–%d", minValue, maxValue);
                SetTextColor(dc, type > 0 ? g_skin.text_main : g_skin.text_hint);
                DrawUtf8(dc, num, &numRc, DT_CENTER | DT_VCENTER | DT_SINGLELINE);
                DrawButton(dc, levelRc, CondLevelText(g_condLevel[g_tab][i]), RGB(40, 36, 30));
                if (type > 0) DrawCp(dc, 950, PoolName(type), &drop, DT_LEFT | DT_VCENTER | DT_SINGLELINE);
                else DrawUtf8(dc, "選擇盾效", &drop, DT_LEFT | DT_VCENTER | DT_SINGLELINE);
                DrawValueField(dc, val, value, focused, g_hoverValue == i, placeholder);
                SetTextColor(dc, over ? g_skin.danger_hover : g_skin.text_hint);
                if (range[0]) DrawUtf8(dc, range, &rangeRc, DT_LEFT | DT_VCENTER | DT_SINGLELINE);
                DrawButton(dc, del, "X", g_hoverClear == i ? g_skin.danger_hover : RGB(56, 36, 36));
            }
            if (filled <= 0) sprintf(match, "要中 0 / 0");
            else if (g_editMatch) sprintf(match, "要中 %s| / %d", g_matchDraft[0] ? g_matchDraft : "", filled);
            else sprintf(match, "要中 %d / %d", shownK, filled);
            /* 編輯中加金框與游標，避免「要中 4 / 4」點進去後畫面看起來完全沒變。 */
            if (g_editMatch && filled > 0)
            {
                RECT matchRc = MatchRect();
                DrawPanel(dc, matchRc, RGB(48, 44, 36), g_skin.border_gold);
                SetTextColor(dc, g_skin.text_main);
                DrawUtf8(dc, match, &matchRc, DT_CENTER | DT_VCENTER | DT_SINGLELINE);
            }
            else
                DrawButton(dc, MatchRect(), match, filled > 0 ? RGB(48, 44, 36) : RGB(36, 36, 36));
            DrawButton(dc, ClearPageRect(), "清空本頁", RGB(56, 40, 36));
            DrawPicker(dc);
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
            SetTextColor(dc, g_skin.border_gold);
            DrawUtf8(dc, status, &st, DT_LEFT | DT_VCENTER | DT_SINGLELINE);
            SetTextColor(dc, g_skin.text_main);
            DrawUtf8(dc, scrolls, &sc, DT_LEFT | DT_VCENTER | DT_SINGLELINE);
            DrawUtf8(dc, "以下為這件裝備目前的盾效，編號對應鎖定目標。", &hint, DT_LEFT | DT_VCENTER | DT_SINGLELINE);
            for (i = 0; i < g_count; i++)
            {
                char line[200];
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
                {
                    char shellName[96];
                    char formatted[160];
                    int type;
                    Big5ToUtf8(g_names[i], shellName, sizeof(shellName));
                    type = NsShellTypeForName(shellName);
                    NsFormatShellLine(NsItemType(NsBagVnum(g_selectedSlot)) == 1, g_levels[i], type,
                        shellName, g_values[i], formatted, sizeof(formatted));
                    sprintf(line, "%d.  %s", i + 1, formatted);
                    DrawButton(dc, rr, "", fill);
                    SetTextColor(dc, g_locked == i + 1 ? RGB(140, 230, 160) : NsShellLineColor(g_levels[i], shellName));
                    if (mark[0]) DrawUtf8(dc, mark, &markRc, DT_LEFT | DT_VCENTER | DT_SINGLELINE);
                    DrawUtf8(dc, line, &textRc, DT_LEFT | DT_VCENTER | DT_SINGLELINE);
                }
                continue;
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
        if (!IsResultMode())
        {
            {
                RECT label = MaxScrollLabelRect();
                RECT box = MaxScrollRect();
                char shown[16];
                SetTextColor(dc, g_skin.text_hint);
                DrawUtf8(dc, "最多符咒", &label, DT_LEFT | DT_VCENTER | DT_SINGLELINE);
                DrawPanel(dc, box, RGB(0x1A, 0x16, 0x12), g_editMaxScrolls ? g_skin.border_gold : g_skin.border_dim);
                if (g_editMaxScrolls) sprintf(shown, "%s|", g_maxScrollDraft);
                else if (g_maxScrolls > 0) sprintf(shown, "%d", g_maxScrolls);
                else shown[0] = 0;
                SetTextColor(dc, g_skin.text_main);
                DrawUtf8(dc, shown, &box, DT_CENTER | DT_VCENTER | DT_SINGLELINE);
            }
            DrawButton(dc, StartRect(), IsStoppedMode() && (strcmp(g_stopReason, "MaxAttempts") == 0 || strcmp(g_stopReason, "MaxScrolls") == 0) ? "繼續沖" : "開始強化",
                (g_canStart && !g_gearStale) ? RGB(120, 84, 28) : RGB(48, 48, 48));
            if (g_pickHint[0] || g_gearStale)
            {
                RECT hint = HintRect();
                SetTextColor(dc, g_skin.danger_hover);
                DrawUtf8(dc, g_gearStale ? "裝備已移動，請重新選裝" : g_pickHint, &hint, DT_LEFT | DT_VCENTER | DT_SINGLELINE);
            }
            else if (!g_canStart && g_blockReason[0] && strcmp(g_blockReason, "-") != 0)
            {
                RECT hint = HintRect();
                SetTextColor(dc, g_skin.danger_hover);
                DrawServerText(dc, g_blockReason, &hint, DT_LEFT | DT_VCENTER | DT_SINGLELINE);
            }
            DrawButton(dc, CancelRect(), "取消", RGB(64, 40, 40));
        }
        DrawStatus(dc);
        NsDrawGearInfo(dc);
        DrawGearMenu(dc);
        DrawResult(dc);
        if (dc == memDc)
        {
            BitBlt(windowDc, 0, 0, client.right, client.bottom, memDc, 0, 0, SRCCOPY);
            SelectObject(memDc, oldBmp);
        }
        if (memBmp) DeleteObject(memBmp);
        if (memDc) DeleteDC(memDc);
}
