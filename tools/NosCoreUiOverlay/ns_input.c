#include "ns_plugin.h"

void CommitMatchDraft(void)
{
    int filled = FilledOnTab(g_tab);
    int value;
    if (!g_editMatch) return;
    g_editMatch = 0;
    g_editFresh = 0;
    if (filled <= 0)
    {
        SendUiPage("match", 0, g_tab);
        return;
    }
    if (!g_matchDraft[0])
    {
        /* Empty input keeps the previous K instead of sending a broken packet. */
        return;
    }
    value = atoi(g_matchDraft);
    if (value < 1) value = 1;
    if (value > filled) value = filled;
    SendUiPage("match", value, g_tab);
}

static void GrabKeyboard(HWND hwnd)
{
    DWORD gameThread = 0;
    DWORD ourThread = GetCurrentThreadId();
    (void)hwnd;
    /* 畫面在遊戲原生表單上。焦點留在遊戲主視窗，ESC 與數字才進得了 WndProc／輪詢。 */
    if (g_game)
    {
        gameThread = GetWindowThreadProcessId(g_game, NULL);
        if (gameThread && gameThread != ourThread) AttachThreadInput(ourThread, gameThread, TRUE);
        SetForegroundWindow(g_game);
        SetFocus(g_game);
        if (gameThread && gameThread != ourThread) AttachThreadInput(ourThread, gameThread, FALSE);
        return;
    }
    SetFocus(hwnd);
}

static void SyncKeyState(void)
{
    int vk;
    for (vk = 0; vk < 256; vk++)
        g_keyWas[vk] = (GetAsyncKeyState(vk) & 0x8000) ? 1 : 0;
}

void BeginMatchEdit(HWND hwnd)
{
    int filled = FilledOnTab(g_tab);
    int shown;
    char line[96];
    sprintf(line, "match begin tab=%d filled=%d enabled=%d already=%d", g_tab, filled, filled > 0, g_editMatch);
    Log(line);
    if (filled <= 0) return;
    if (g_editValueRow >= 0) CommitValueDraft();
    if (g_editMatch)
    {
        GrabKeyboard(hwnd);
        return;
    }
    g_editMatch = 1;
    shown = g_match[g_tab] > 0 ? g_match[g_tab] : filled;
    sprintf(g_matchDraft, "%d", shown);
    g_editFresh = 1;
    SyncKeyState();
    GrabKeyboard(hwnd);
}

void CommitValueDraft(void)
{
    int value;
    if (g_editValueRow < 0 || g_tab < 0 || g_tab > 4) return;
    /* Empty min value means any roll, sent as -1. */
    if (!g_valueDraft[0]) value = -1;
    else
    {
        int minValue = 1;
        int maxValue = 1000;
        value = atoi(g_valueDraft);
        if (value < 0) value = -1;
        else
        {
            if (!RangeFor(g_condType[g_tab][g_editValueRow], g_condLevel[g_tab][g_editValueRow], &minValue, &maxValue))
            {
                minValue = 1;
                maxValue = 1000;
            }
            value = NsClampRuleValue(value, minValue, maxValue);
        }
    }
    g_condValue[g_tab][g_editValueRow] = value;
    SendCondition(g_tab, g_editValueRow);
    g_editValueRow = -1;
    g_valueDraft[0] = 0;
    g_editFresh = 0;
}

void BeginValueEdit(HWND hwnd, int row)
{
    if (g_editMatch) CommitMatchDraft();
    if (g_editValueRow == row)
    {
        GrabKeyboard(hwnd);
        return;
    }
    if (g_editValueRow >= 0) CommitValueDraft();
    g_editValueRow = row;
    if (g_condValue[g_tab][row] >= 0) sprintf(g_valueDraft, "%d", g_condValue[g_tab][row]);
    else g_valueDraft[0] = 0;
    g_editFresh = 1;
    SyncKeyState();
    GrabKeyboard(hwnd);
}

void CommitActiveEdits(void)
{
    if (g_editMatch) CommitMatchDraft();
    if (g_editValueRow >= 0) CommitValueDraft();
    if (g_editMaxScrolls) CommitMaxScrollDraft();
}

int MaxScrollValue(void)
{
    return g_maxScrolls > 0 ? g_maxScrolls : 0;
}

void CommitMaxScrollDraft(void)
{
    if (!g_editMaxScrolls) return;
    g_editMaxScrolls = 0;
    g_editFresh = 0;
    /* 留空或 0 表示不另外限制符咒數。 */
    g_maxScrolls = g_maxScrollDraft[0] ? atoi(g_maxScrollDraft) : 0;
    if (g_maxScrolls < 0) g_maxScrolls = 0;
}

void BeginMaxScrollEdit(HWND hwnd)
{
    if (g_editMatch) CommitMatchDraft();
    if (g_editValueRow >= 0) CommitValueDraft();
    if (g_editMaxScrolls)
    {
        GrabKeyboard(hwnd);
        return;
    }
    g_editMaxScrolls = 1;
    if (g_maxScrolls > 0) sprintf(g_maxScrollDraft, "%d", g_maxScrolls);
    else g_maxScrollDraft[0] = 0;
    g_editFresh = 1;
    SyncKeyState();
    GrabKeyboard(hwnd);
}

void AppendDigit(char *draft, int cap, char digit)
{
    size_t n;
    if (g_editFresh)
    {
        draft[0] = 0;
        g_editFresh = 0;
    }
    n = strlen(draft);
    if ((int)n + 1 >= cap) return;
    draft[n] = digit;
    draft[n + 1] = 0;
}

void BackspaceDraft(char *draft)
{
    size_t n = strlen(draft);
    if (n > 0) draft[n - 1] = 0;
    g_editFresh = 0;
}

static int KeyPressed(int vk)
{
    SHORT now = GetAsyncKeyState(vk);
    int down = (now & 0x8000) != 0;
    int pressed = (now & 0x0001) || (down && !g_keyWas[vk]);
    g_keyWas[vk] = down ? 1 : 0;
    return pressed;
}

static int EditDigitCap(void)
{
    if (g_editMaxScrolls) return 5;
    return g_editMatch ? 2 : 4;
}

void PollEditKeys(HWND hwnd)
{
    int vk;
    char *draft;
    int cap;
    int changed = 0;
    if (!g_editMatch && g_editValueRow < 0 && !g_editMaxScrolls)
    {
        SyncKeyState();
        return;
    }
    /* Overlay already receives WM_CHAR when it owns focus; polling is the fallback. */
    if (GetFocus() == hwnd)
    {
        SyncKeyState();
        return;
    }
    draft = g_editMaxScrolls ? g_maxScrollDraft : (g_editMatch ? g_matchDraft : g_valueDraft);
    cap = EditDigitCap() + 1;
    if (KeyPressed(VK_RETURN) || KeyPressed(VK_ESCAPE))
    {
        if (g_editMatch)
        {
            char line[96];
            sprintf(line, "match edit commit by key running=%d", NsAssistRunning());
            Log(line);
        }
        CommitActiveEdits();
        InvalidateRect(hwnd, NULL, FALSE);
        return;
    }
    if (KeyPressed(VK_BACK))
    {
        BackspaceDraft(draft);
        changed = 1;
    }
    for (vk = '0'; vk <= '9'; vk++)
        if (KeyPressed(vk) && (g_editFresh || (int)strlen(draft) < EditDigitCap()))
        {
            AppendDigit(draft, cap, (char)vk);
            changed = 1;
        }
    for (vk = VK_NUMPAD0; vk <= VK_NUMPAD9; vk++)
        if (KeyPressed(vk) && (g_editFresh || (int)strlen(draft) < EditDigitCap()))
        {
            AppendDigit(draft, cap, (char)('0' + (vk - VK_NUMPAD0)));
            changed = 1;
        }
    if (changed) InvalidateRect(hwnd, NULL, FALSE);
}
