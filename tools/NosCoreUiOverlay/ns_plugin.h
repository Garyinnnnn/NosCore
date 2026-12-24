#pragma once

#define WIN32_LEAN_AND_MEAN
#include <winsock2.h>
#include <windows.h>
#include <stdio.h>
#include <string.h>
#include <stdlib.h>
#include "ui_template_spec.h"

#define WM_NSUI (WM_APP + 41)
#define WM_NSGEAR (WM_APP + 42)
#define WM_NSWHEEL (WM_APP + 43)
#define MAX_ROWS 10
#define MAX_GEAR 64
#define WORLD_PORT 1337
#define WIN_LEFT 700
#define WIN_PANEL 292
#define WIN_W (WIN_LEFT + WIN_PANEL)
#define WIN_H 600
#define FIT_SCALE_MIN_PERMILLE 750
#define TAB_SHIELD 5
#define TAB_RARELOCK 6
#define TAB_COUNT 7

typedef int (WINAPI *RecvFn)(SOCKET, char *, int, int);
typedef int (WINAPI *SendFn)(SOCKET, const char *, int, int);
typedef int (WINAPI *WsaRecvFn)(SOCKET, LPWSABUF, DWORD, LPDWORD, LPDWORD, LPWSAOVERLAPPED, LPWSAOVERLAPPED_COMPLETION_ROUTINE);

typedef struct OverlayModel
{
    char mode[16];
    char gear[96];
    int locked;
    int rare;
    int count;
    int lockScrolls;
    int unlockScrolls;
    int levels[MAX_ROWS];
    int values[MAX_ROWS];
    char names[MAX_ROWS][96];
    int rareLock;
    int targetRare;
    int match[5];
    int condLevel[5][MAX_ROWS];
    int condType[5][MAX_ROWS];
    int condValue[5][MAX_ROWS];
    int poolCount;
    int poolType[64];
    char poolName[64][96];
    int rangeCount;
    int rangeType[160];
    int rangeLevel[160];
    int rangeMin[160];
    int rangeMax[160];
    char hitKind[8];
    int hitPage[5];
    int hitSlot[MAX_ROWS];
    char stopReason[32];
    int attempts;
    int goldSpent;
    char consumed[160];
    int totalAttempts;
    int gearCount;
    int gearSlot[MAX_GEAR];
    int gearRare[MAX_GEAR];
    int gearShells[MAX_GEAR];
    char gearNames[MAX_GEAR][96];
    int canStart;
    char blockReason[96];
    int selectedSlot;
    int segmentScrolls;
    int totalScrolls;
} OverlayModel;

extern OverlayModel g_model;
extern CRITICAL_SECTION g_lock;
extern SOCKET g_world;
extern int g_sessionId;
extern int g_sessionKnown;
extern unsigned short g_keepAlive;
extern int g_injected;
extern int g_helloSent;
extern int g_inGame;
extern unsigned char g_rx[16384];
extern int g_rxLen;
extern int g_loggedPackets;
extern RecvFn g_recv;
extern SendFn g_send;
extern WsaRecvFn g_wsaRecv;
extern HWND g_game;
extern HWND g_overlay;
extern HWND g_hud;
extern HWND g_hudTip;
extern HFONT g_font;
extern char g_logPath[MAX_PATH];
extern char g_iniPath[MAX_PATH];
extern int g_tab;
extern int g_pick;
extern int g_editRow;
extern int g_poolOffset;
extern int g_pickerFilter;
extern int g_pickerHover;
extern int g_hoverClear;
extern int g_hoverValue;
extern int g_targetMenu;
extern int g_editMatch;
extern char g_matchDraft[8];
extern int g_editValueRow;
extern char g_valueDraft[8];
extern int g_editMaxScrolls;
extern char g_maxScrollDraft[8];
extern int g_maxScrolls;
extern BYTE g_keyWas[256];
extern int g_editFresh;
extern int g_dragging;
extern int g_dragDx;
extern int g_dragDy;
extern int g_gearMenu;
extern int g_gearOffset;
extern int g_hasOffset;
extern int g_offX;
extern int g_offY;
extern volatile int g_bagPick;
extern int g_bagPage;
extern int g_gearHover;
extern int g_gearStale;
extern char g_pickHint[96];
extern int g_infoCollapsed;
extern int g_infoUserOpen;
extern int g_fitLogicalW;
extern int g_fitFormW;
extern int g_fitFormH;
extern int g_fitClientW;
extern int g_fitClientH;
extern volatile int g_autoRunning;
extern volatile int g_escNotice;

#define g_mode g_model.mode
#define g_gear g_model.gear
#define g_locked g_model.locked
#define g_rare g_model.rare
#define g_count g_model.count
#define g_lockScrolls g_model.lockScrolls
#define g_unlockScrolls g_model.unlockScrolls
#define g_levels g_model.levels
#define g_values g_model.values
#define g_names g_model.names
#define g_rareLock g_model.rareLock
#define g_targetRare g_model.targetRare
#define g_match g_model.match
#define g_condLevel g_model.condLevel
#define g_condType g_model.condType
#define g_condValue g_model.condValue
#define g_poolCount g_model.poolCount
#define g_poolType g_model.poolType
#define g_poolName g_model.poolName
#define g_rangeCount g_model.rangeCount
#define g_rangeType g_model.rangeType
#define g_rangeLevel g_model.rangeLevel
#define g_rangeMin g_model.rangeMin
#define g_rangeMax g_model.rangeMax
#define g_hitKind g_model.hitKind
#define g_hitPage g_model.hitPage
#define g_hitSlot g_model.hitSlot
#define g_stopReason g_model.stopReason
#define g_attempts g_model.attempts
#define g_goldSpent g_model.goldSpent
#define g_consumed g_model.consumed
#define g_totalAttempts g_model.totalAttempts
#define g_gearCount g_model.gearCount
#define g_gearSlot g_model.gearSlot
#define g_gearRare g_model.gearRare
#define g_gearShells g_model.gearShells
#define g_gearNames g_model.gearNames
#define g_canStart g_model.canStart
#define g_blockReason g_model.blockReason
#define g_selectedSlot g_model.selectedSlot
#define g_segmentScrolls g_model.segmentScrolls
#define g_totalScrolls g_model.totalScrolls

void NsLogInit(HINSTANCE inst);
void Log(const char *msg);
void LoadOffset(void);
void SaveOffset(void);

void DecodeServerPacket(const unsigned char *src, int len, char *out, int outCap);
unsigned short NextKeep(unsigned short last);
unsigned short AdvanceKeep(unsigned short last, int steps);
int DecodeClientPackets(const unsigned char *src, int len, int sessionId, char packets[][512], int maxPackets);
int EncryptClientPacket(const char *plain, int sessionId, unsigned char *out, int outCap);
void DecryptPrivateOnly(const unsigned char *src, int len, char *out, int outCap);

void NsSessionInit(void);
int IsWorld(SOCKET s);
void NoteWorldSocket(SOCKET s);
void RememberSessionFromFirstPacket(const unsigned char *src, int len);
int RewriteClientSend(const unsigned char *src, int len, unsigned char *out, int outCap);
void RememberKeepAlive(const unsigned char *src, int len);
void SendUiText(const char *command);

void SendUi(const char *action, int line);
void SendUiMaxScrolls(const char *action);
int NsAssistRunning(void);
void NsAssistRequestCancel(void);
void NsAssistPollEsc(void);
void SendUiPick(int slot);
void SendUiPage(const char *action, int line, int page);
void SendCondition(int page, int row);
void ParseNsui(const char *text);
const char *PoolName(int type);

void ObserveServerBytes(const char *buf, int len);
DWORD WINAPI HookThread(LPVOID unused);

void NsGameWndRefresh(void);
HWND NsGameWnd(void);
void NsHudCreate(HINSTANCE inst);
int NsHudIsChrome(HWND hwnd);

void DrawCp(HDC dc, UINT cp, const char *text, RECT *rc, UINT format);
void DrawUtf8(HDC dc, const char *text, RECT *rc, UINT format);
void DrawServerText(HDC dc, const char *text, RECT *rc, UINT format);
void NsItemsLoad(void);
void NsItemsObserve(const char *packet);
const char *NsItemName(int vnum);
int NsBagVnum(int slot);
int NsBagUpgrade(int slot);
int NsBagRare(int slot);
int NsItemType(int vnum);
int NsItemHeroic(int vnum);
int NsItemNeedLevel(int vnum);
int NsItemClass(int vnum);
int NsItemPrice(int vnum);
void NsItemWeaponBase(int vnum, int *dmgMin, int *dmgMax, int *hit, int *critChance, int *critDamage);
void NsItemArmorBase(int vnum, int *closeDef, int *distDef, int *magicDef, int *dodge);
int NsItemBuffCount(int vnum);
int NsItemBuffField(int vnum, int index, int field);
void NsItemBuffLine(int vnum, int index, char *out, int cap);
int NsGearInfoReady(int slot);
void NsGearInfoStats(int slot, int *rare, int *upgrade, int *level, int *shellRarity,
    int *a, int *b, int *c, int *d, int *e);
void NsItemsObserveEInfo(const char *packet);
void NsGearInfoEnsure(void);
void NsGearInfoForget(void);
void NsGearInfoInvalidate(void);
void NsGearInfoOnEInfo(int vnum);
int NsStripSilentEInfo(char *buf, int len);
void NsDrawGearInfo(HDC dc);
int NsGearInfoWheel(int x, int delta);
void NsGearInfoNoteSelection(void);
COLORREF NsShellLineColor(int level, const char *name);
void NsFormatShellLine(int armor, int level, int type, const char *name, int value, char *out, int cap);
int NsShellTypeForName(const char *name);
void NsItemsNoteInspect(int pocketType, int slot);
void NsGearShellSummary(int slot, int shells, char *out, int cap);
void NsGearShellDetail(int slot, int shells, char *out, int cap);
void NsGearSyncSelectedShells(void);
void NsDrawItemIcon(HDC dc, int vnum, int x, int y, int size);
void NsBagPickAttach(void);
void NsBagPickToggle(void);
void NsBagPickCancel(void);
int NsSelectGearSlot(int slot);
void NsGearClearSelection(void);
void NsGearRememberSelection(void);
void NsGearCheckStale(void);
int NsGearSelectionStale(void);
void NsGearFocusSlot(int slot);
int NsBagPickFilterSend(const unsigned char *src, int len, unsigned char *out, int outCap, int *pickedSlot);
void NsBagPickObserveClient(const char *plain);
void NsTextHookInstall(void);
void NsAssistRender(HDC dc);
void NsServerTipHook(void);
void NsServerTipHide(void);
void NsNativeInfoHide(void);
void NsNativeInfoDismiss(void);
void NsNativeWinTick(void);
void NsNativeWinRefit(void);
int NsInfoCollapsed(void);
int NsInfoCanToggle(void);
void NsInfoToggle(void);
int NsLogicalW(void);
void NsFitMapPoint(int px, int py, int formW, int formH, int *cx, int *cy);
void NsNativeWinRequestShow(int show);
void NsNativeWinFocus(void);
int NsNativeWinActive(void);
int NsNativeWinVisible(void);
void NsNativeWinWheel(HWND game, int screenX, int screenY, int delta);
int NsNativeWinMouse(HWND game, UINT msg, int x, int y);
void DrawButton(HDC dc, RECT rc, const char *label, COLORREF fill);
void DrawPanel(HDC dc, RECT rc, COLORREF fill, COLORREF border);
void DrawTab(HDC dc, int index, const char *label);
int Hit(RECT rc, int x, int y);
int IsResultMode(void);
int IsStoppedMode(void);
RECT TabRect(int index);
RECT CloseRect(void);
RECT InfoToggleRect(void);
RECT PageHeaderRect(void);
RECT PageRowRect(int index);
RECT PageLevelRect(int index);
RECT PageDropRect(int index);
RECT PageValueRect(int index);
RECT PageRangeRect(int index);
RECT PageClearRect(int index);
void DrawValueField(HDC dc, RECT rc, const char *text, int focused, int hovered, int placeholder);
RECT ShieldRowRect(int index);
RECT ConfirmRect(void);
RECT UnlockRect(void);
RECT StartRect(void);
RECT CancelRect(void);
RECT MaxScrollRect(void);
RECT TargetRect(void);
RECT RareLockRect(void);
RECT TargetOptionRect(int rare);
RECT MatchRect(void);
RECT ClearPageRect(void);
RECT StatusRect(void);
RECT HintRect(void);
RECT MaxScrollLabelRect(void);
RECT PickerMenuRect(void);
RECT PickerItemRect(int visible);
RECT PickerPrevRect(void);
RECT PickerNextRect(void);
RECT PickerAllRect(void);
RECT PickerPvpRect(void);
RECT ResultStopRect(void);
RECT ResultResumeRect(void);
RECT ResultBoxRect(void);
RECT ResultRowRect(int index);
int FilledOnTab(int tab);
int FilteredPoolCount(void);
int FilteredPoolIndex(int visible);
int PickerPageCount(void);
int RangeFor(int type, int level, int *minValue, int *maxValue);
const char *CondLevelText(int level);
const char *LevelText(int level);
int NextLevel(int level);

void CommitMatchDraft(void);
void CommitValueDraft(void);
void CommitActiveEdits(void);
void BeginMatchEdit(HWND hwnd);
void BeginValueEdit(HWND hwnd, int row);
void BeginMaxScrollEdit(HWND hwnd);
void CommitMaxScrollDraft(void);
int MaxScrollValue(void);
void PollEditKeys(HWND hwnd);
void AppendDigit(char *draft, int cap, char digit);
void BackspaceDraft(char *draft);

DWORD WINAPI UiThread(LPVOID unused);
