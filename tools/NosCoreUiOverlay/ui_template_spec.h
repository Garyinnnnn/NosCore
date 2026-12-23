#pragma once
#include <windows.h>

/* Skin / page widgets only. Packet parsing and socket hooks stay out of this header. */

typedef struct {
    int id;
    const char *name;
    const char *grade;
    int is_pvp;
    int min_val;
    int max_val;
} NsShellCatalogItem;

typedef struct {
    int shell_id;
    int has_min_val;
    int min_val;
} NsPageRuleRow;

typedef struct {
    NsPageRuleRow rows[10];
    int match_target_k;
    int selected_count_n;
} NsAutoPageState;

typedef struct {
    COLORREF bg_panel;
    COLORREF bg_row_empty;
    COLORREF bg_row_set;
    COLORREF border_gold;
    COLORREF border_dim;
    COLORREF text_main;
    COLORREF text_hint;
    COLORREF danger_hover;
} NsSkinPalette;

static const NsSkinPalette g_skin = {
    RGB(0x16, 0x13, 0x10),
    RGB(0x1E, 0x1A, 0x16),
    RGB(0x29, 0x22, 0x19),
    RGB(0xD4, 0xAF, 0x37),
    RGB(0x34, 0x2B, 0x22),
    RGB(0xF3, 0xE9, 0xD2),
    RGB(0x9E, 0x91, 0x7A),
    RGB(0xD9, 0x53, 0x4F)
};

static inline RECT NsCalcDropdownRect(RECT anchor, RECT client, int menu_w, int menu_h, int bottom_bar_h)
{
    RECT r;
    int x = anchor.left;
    if (x + menu_w > client.right - 8) x = client.right - 8 - menu_w;
    if (x < client.left + 8) x = client.left + 8;

    int below_y = anchor.bottom + 2;
    int above_y = anchor.top - menu_h - 2;
    int max_bottom = client.bottom - bottom_bar_h - 6;

    int y = (below_y + menu_h <= max_bottom) ? below_y : above_y;
    if (y < client.top + 68) y = client.top + 68;

    r.left = x;
    r.top = y;
    r.right = x + menu_w;
    r.bottom = y + menu_h;
    return r;
}

/* Empty input is handled by the caller and stays -1 on the wire. */
static inline int NsClampRuleValue(int raw, int min_v, int max_v)
{
    if (max_v >= min_v && min_v > 0)
    {
        if (raw < min_v) return min_v;
        if (raw > max_v) return max_v;
    }
    return raw;
}
