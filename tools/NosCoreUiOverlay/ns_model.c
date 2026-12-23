#include "ns_plugin.h"

OverlayModel g_model;
HWND g_overlay;
HWND g_hud;
HWND g_hudTip;
HFONT g_font;
int g_tab;
int g_pick;
int g_editRow;
int g_poolOffset;
int g_pickerFilter;
int g_pickerHover = -1;
int g_hoverClear = -1;
int g_hoverValue = -1;
int g_targetMenu;
int g_editMatch;
char g_matchDraft[8];
int g_editValueRow;
char g_valueDraft[8];
BYTE g_keyWas[256];
int g_editFresh;
int g_dragging;
int g_dragDx;
int g_dragDy;
int g_gearMenu;
int g_gearOffset;
