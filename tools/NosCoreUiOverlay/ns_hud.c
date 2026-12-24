#include "ns_plugin.h"
#include "assist_btn_pixels.h"

/* 原生底部按鈕係 TEWRollOverButtonWidget，尺寸 30×30。
   新按鈕跟藍色圖示同一列，放喺左欄；若該格已被彩炮佔用，就再上一列。 */
#define HUD_BTN 30
#define HUD_TIP_W 92
#define HUD_TIP_H 22
#define HUD_TIMER 0x4E53
#define HUD_SHEET_W 96
#define HUD_SHEET_H 32

#define VA_BOTTOM_SLOT 0x790ACC
#define VA_BOTTOM_PTR 0x920124
#define VA_BOTTOM_VMT 0x5ABACC
#define VA_EVENT_PTR 0x920098
#define VA_ROLL_CLASS 0x738BF4
#define VA_ROLL_CTOR 0x7708A4
#define VA_SET_BOUNDS 0x47C888
#define VA_SET_VISIBLE 0x47CA1C
#define VA_BRING_FRONT 0x47CDAC
#define VA_SET_MODE 0x4A4DB0
#define VA_SET_STATES 0x4A5384
#define VA_SET_IMAGE 0x4A4D5C
#define VA_DRAW_DESC 0x49F6A0
#define VA_ATLAS_SLOT 0x791ABC
#define VA_ROLL_VMT 0x738C40
#define VA_SET_TEXSIZE 0x4A1480
#define VA_CANVAS_CLASS 0x47D064
#define VA_CANVAS_CTOR 0x47D9A8
#define VA_CANVAS_DRAW 0x47E354
#define VA_SCANLINE 0x42C0CC
#define VA_SET_PIXELFORMAT 0x42CF0C
#define VA_RELEASE_TEX 0x4071D4
#define VA_CREATE_TEX 0x47D510
#define VA_DEVICE_SLOT 0x791ABC
#define VA_CANVAS_TSS_FLAG 0x78EC88

static void *g_btn;
static void *g_desc[3];
static HWND g_hooked;
static WNDPROC g_oldProc;
static int g_hookedDraw;
static int g_tipOn;
static unsigned char g_drawStolen[7];
static void *g_drawTramp;
static void *g_ourTex;
static void *g_savedTex;
static void *g_atlasHost;
static int g_d3dOff = -1;
static int g_iconReady;
static int g_imagesReady;
static int g_loggedPlace;
static void *g_iconCanvas;
static void *g_btnVmt;
static void *g_oldBtnPaint;
static int g_iconState = -1;
static int g_iconFailed;
static int g_iconTries;
static unsigned g_btnTexSize;
static int g_loggedIconTex;

static void DrawDetour(void);

static int Readable(const void *p, SIZE_T n)
{
    MEMORY_BASIC_INFORMATION info;
    const unsigned char *cur = (const unsigned char *)p;
    const unsigned char *end = cur + n;
    if (!p || n == 0) return 0;
    while (cur < end)
    {
        if (!VirtualQuery(cur, &info, sizeof(info))) return 0;
        if (info.State != MEM_COMMIT) return 0;
        if (info.Protect & (PAGE_NOACCESS | PAGE_GUARD)) return 0;
        cur = (const unsigned char *)info.BaseAddress + info.RegionSize;
    }
    return 1;
}

static int Executable(const void *p)
{
    MEMORY_BASIC_INFORMATION info;
    DWORD prot;
    if (!p || !VirtualQuery(p, &info, sizeof(info))) return 0;
    if (info.State != MEM_COMMIT) return 0;
    prot = info.Protect & 0xFF;
    return prot == PAGE_EXECUTE || prot == PAGE_EXECUTE_READ
        || prot == PAGE_EXECUTE_READWRITE || prot == PAGE_EXECUTE_WRITECOPY;
}

__declspec(naked) static void *DelphiNew(void *fn, void *cls, void *owner)
{
    __asm {
        push ebp
        mov ebp, esp
        mov eax, [ebp+12]
        mov edx, 1
        mov ecx, [ebp+16]
        call dword ptr [ebp+8]
        pop ebp
        ret
    }
}

__declspec(naked) static unsigned DelphiAbsPos(void *widget)
{
    __asm {
        mov eax, [esp+4]
        mov edx, 0x47C974
        call edx
        ret
    }
}

__declspec(naked) static void DelphiSelf(void *fn, void *self)
{
    __asm {
        mov eax, [esp+8]
        call dword ptr [esp+4]
        ret
    }
}

__declspec(naked) static void DelphiSelfEdx(void *fn, void *self, int edxVal)
{
    __asm {
        mov eax, [esp+8]
        mov edx, [esp+12]
        call dword ptr [esp+4]
        ret
    }
}

__declspec(naked) static void DelphiImage(void *fn, void *self, int state, void *desc)
{
    __asm {
        mov eax, [esp+8]
        mov edx, [esp+12]
        mov ecx, [esp+16]
        call dword ptr [esp+4]
        ret
    }
}

static void *BottomUi(void)
{
    void **slot;
    void *widget;
    if (Readable((void *)VA_BOTTOM_SLOT, 4))
    {
        slot = *(void ***)VA_BOTTOM_SLOT;
        if (Readable(slot, 4))
        {
            widget = *slot;
            if (Readable(widget, 0xD0) && *(unsigned *)widget == VA_BOTTOM_VMT)
                return widget;
        }
    }
    if (Readable((void *)VA_BOTTOM_PTR, 4))
    {
        widget = *(void **)VA_BOTTOM_PTR;
        if (Readable(widget, 0xD0) && *(unsigned *)widget == VA_BOTTOM_VMT)
            return widget;
    }
    return NULL;
}

static int WidgetVisible(void *widget)
{
    return widget && Readable(widget, 0x1A) && *((unsigned char *)widget + 0x18);
}

typedef struct NativeRect
{
    short left;
    short top;
    short right;
    short bottom;
} NativeRect;

static void WidgetRect(void *widget, RECT *rc)
{
    rc->left = *(short *)((char *)widget + 0x10);
    rc->top = *(short *)((char *)widget + 0x12);
    rc->right = *(short *)((char *)widget + 0x14);
    rc->bottom = *(short *)((char *)widget + 0x16);
}

/* 0x47c974 回傳絕對座標：低 16 位係 X，高 16 位係 Y。 */
static void WidgetAbsRect(void *widget, RECT *rc)
{
    unsigned packed;
    int x;
    int y;
    WidgetRect(widget, rc);
    packed = DelphiAbsPos(widget);
    x = (short)(packed & 0xFFFF);
    y = (short)(packed >> 16);
    rc->right = x + (rc->right - rc->left);
    rc->bottom = y + (rc->bottom - rc->top);
    rc->left = x;
    rc->top = y;
}

static void *WidgetParent(void *widget)
{
    void *parent;
    if (!Readable(widget, 0x0C)) return NULL;
    parent = *(void **)((char *)widget + 8);
    if (!Readable(parent, 0x24)) return NULL;
    return parent;
}

static void SetNativeBounds(void *widget, int left, int top, int right, int bottom)
{
    NativeRect rc;
    rc.left = (short)left;
    rc.top = (short)top;
    rc.right = (short)right;
    rc.bottom = (short)bottom;
    DelphiSelfEdx((void *)VA_SET_BOUNDS, widget, (int)(INT_PTR)&rc);
}

static void *BlueIcon(void)
{
    void *eventUi;
    void *icon;
    if (!Readable((void *)VA_EVENT_PTR, 4)) return NULL;
    eventUi = *(void **)VA_EVENT_PTR;
    if (!Readable(eventUi, 0x2C)) return NULL;
    icon = *(void **)((char *)eventUi + 0x24);
    if (!WidgetVisible(icon)) return NULL;
    return icon;
}

static void HudOpenOrFocus(void)
{
    if (!g_inGame) return;
    if (NsNativeWinVisible())
    {
        /* 已開啟就要求原生表單置頂，下一幀由遊戲執行緒處理。 */
        NsNativeWinFocus();
        return;
    }
    SendUi("open", 0);
}

/* 原生點擊回呼：EAX 係擁有者，EDX 係按鈕。 */
static void __declspec(naked) OnNativeClick(void)
{
    __asm {
        push edx
        call HudOpenOrFocus
        pop edx
        ret
    }
}

static void PlaceTip(int show)
{
    RECT btn;
    POINT origin;
    int x;
    int y;
    if (!g_hudTip) return;
    if (!show || !g_btn || !g_game || !IsWindow(g_game))
    {
        if (g_tipOn) ShowWindow(g_hudTip, SW_HIDE);
        g_tipOn = 0;
        return;
    }
    /* 提示是 HWND_TOPMOST。前台若是另一個客戶端，不要蓋住對方視窗。 */
    {
        HWND fg = GetForegroundWindow();
        DWORD fgPid = 0;
        if (fg) GetWindowThreadProcessId(fg, &fgPid);
        if (fgPid != GetCurrentProcessId())
        {
            if (g_tipOn) ShowWindow(g_hudTip, SW_HIDE);
            g_tipOn = 0;
            return;
        }
    }
    WidgetAbsRect(g_btn, &btn);
    origin.x = 0;
    origin.y = 0;
    ClientToScreen(g_game, &origin);
    x = origin.x + btn.left + HUD_BTN / 2 - HUD_TIP_W / 2;
    y = origin.y + btn.top - HUD_TIP_H - 4;
    SetWindowPos(g_hudTip, HWND_TOPMOST, x, y, HUD_TIP_W, HUD_TIP_H, SWP_NOACTIVATE | SWP_SHOWWINDOW);
    g_tipOn = 1;
}

static void __declspec(naked) OnNativeEnter(void)
{
    __asm {
        push 1
        call PlaceTip
        add esp, 4
        ret
    }
}

static void __declspec(naked) OnNativeLeave(void)
{
    __asm {
        push 0
        call PlaceTip
        add esp, 4
        ret
    }
}

static void FillIcon(unsigned *px, int pitchPx, int state)
{
    int x;
    int y;
    unsigned border = state == 1 ? 0xFFE6D7A2 : (state == 2 ? 0xFF8A7A48 : 0xFFC8C2B4);
    unsigned fill = state == 2 ? 0xFF101010 : 0xFF1A1A1A;
    unsigned text = state == 1 ? 0xFFFFF2C8 : 0xFFE8D48A;
    HDC screen = GetDC(NULL);
    HDC dc = CreateCompatibleDC(screen);
    HBITMAP bmp = CreateCompatibleBitmap(screen, HUD_BTN, HUD_BTN);
    HBITMAP old = (HBITMAP)SelectObject(dc, bmp);
    HFONT font = CreateFontW(18, 0, 0, 0, FW_BOLD, 0, 0, 0, DEFAULT_CHARSET, 0, 0, 0, 0, L"Microsoft JhengHei");
    HFONT oldFont = (HFONT)SelectObject(dc, font);
    RECT rc = { 2, 1, HUD_BTN - 2, HUD_BTN - 1 };
    HBRUSH brush = CreateSolidBrush(RGB(fill & 0xFF, (fill >> 8) & 0xFF, (fill >> 16) & 0xFF));
    RECT full = { 0, 0, HUD_BTN, HUD_BTN };
    FillRect(dc, &full, brush);
    DeleteObject(brush);
    {
        HPEN pen = CreatePen(PS_SOLID, 1, RGB(border & 0xFF, (border >> 8) & 0xFF, (border >> 16) & 0xFF));
        HPEN oldPen = (HPEN)SelectObject(dc, pen);
        HBRUSH oldBrush = (HBRUSH)SelectObject(dc, GetStockObject(NULL_BRUSH));
        Rectangle(dc, 0, 0, HUD_BTN, HUD_BTN);
        Rectangle(dc, 1, 1, HUD_BTN - 1, HUD_BTN - 1);
        SelectObject(dc, oldBrush);
        SelectObject(dc, oldPen);
        DeleteObject(pen);
    }
    SetBkMode(dc, TRANSPARENT);
    SetTextColor(dc, RGB(text & 0xFF, (text >> 8) & 0xFF, (text >> 16) & 0xFF));
    DrawTextW(dc, L"輔", 1, &rc, DT_CENTER | DT_VCENTER | DT_SINGLELINE);
    for (y = 0; y < HUD_BTN; y++)
    {
        for (x = 0; x < HUD_BTN; x++)
        {
            COLORREF c = GetPixel(dc, x, y);
            px[y * pitchPx + state * 32 + x] = 0xFF000000 | (GetRValue(c) << 16) | (GetGValue(c) << 8) | GetBValue(c);
        }
    }
    SelectObject(dc, oldFont);
    DeleteObject(font);
    SelectObject(dc, old);
    DeleteObject(bmp);
    DeleteDC(dc);
    ReleaseDC(NULL, screen);
}

static int InD3d9(const void *p)
{
    HMODULE d3d = GetModuleHandleA("d3d9.dll");
    MEMORY_BASIC_INFORMATION info;
    if (!d3d || !p || !VirtualQuery(p, &info, sizeof(info))) return 0;
    return info.AllocationBase == d3d;
}

static int ComLooksValid(void *obj, int slots)
{
    void **vt;
    void *inner;
    int i;
    if (!Readable(obj, 0x20)) return 0;
    vt = *(void ***)obj;
    if (!InD3d9(vt) || !Readable(vt, (SIZE_T)slots * 4)) return 0;
    for (i = 0; i < 3; i++)
        if (!Executable(vt[i])) return 0;
    /* d3d9 GetType 會讀 [this] 再讀 +0x18；內層指標係空就會讀 0x18 而即刻崩潰。 */
    inner = *(void **)obj;
    if (!inner || !Readable(inner, 0x1C)) return 0;
    return 1;
}

static void *ProbeTexture(void *host, int *offOut)
{
    int off;
    if (!Readable(host, 0x80)) return NULL;
    for (off = 4; off <= 0x70; off += 4)
    {
        void *tex = *(void **)((char *)host + off);
        DWORD type;
        void **vt;
        if (!ComLooksValid(tex, 22)) continue;
        vt = *(void ***)tex;
        if (!Executable(vt[10])) continue;
        type = ((DWORD (__stdcall *)(void *))vt[10])(tex);
        if (type == 3)
        {
            *offOut = off;
            return tex;
        }
    }
    return NULL;
}

static void *AtlasD3dTexture(void)
{
    void **texVar;
    void *lbs;
    void *tex;
    int off;
    if (g_atlasHost && g_d3dOff >= 0 && Readable(g_atlasHost, (SIZE_T)g_d3dOff + 4))
    {
        tex = *(void **)((char *)g_atlasHost + g_d3dOff);
        return ComLooksValid(tex, 22) ? tex : NULL;
    }
    if (!Readable((void *)VA_ATLAS_SLOT, 4)) return NULL;
    texVar = *(void ***)VA_ATLAS_SLOT;
    if (!Readable(texVar, 4)) return NULL;
    lbs = *texVar;
    tex = ProbeTexture(lbs, &off);
    if (tex)
    {
        g_atlasHost = lbs;
        g_d3dOff = off;
        return tex;
    }
    return NULL;
}

static int EnsureIconTexture(void)
{
    void *atlas;
    void *device = NULL;
    void **vt;
    void **devVt;
    unsigned *pixels;
    int state;
    int y;
    HRESULT hr;
    struct { INT pitch; void *bits; } locked;
    if (g_iconReady && g_ourTex) return 1;
    atlas = AtlasD3dTexture();
    if (!atlas) return 0;
    vt = *(void ***)atlas;
    hr = ((HRESULT (__stdcall *)(void *, void **))vt[3])(atlas, &device);
    if (hr < 0 || !ComLooksValid(device, 24)) return 0;
    devVt = *(void ***)device;
    hr = ((HRESULT (__stdcall *)(void *, UINT, UINT, UINT, DWORD, DWORD, DWORD, void **, HANDLE *))devVt[23])(
        device, HUD_SHEET_W, HUD_SHEET_H, 1, 0, 21, 1, &g_ourTex, NULL);
    ((ULONG (__stdcall *)(void *))devVt[2])(device);
    if (hr < 0 || !g_ourTex) return 0;
    vt = *(void ***)g_ourTex;
    hr = ((HRESULT (__stdcall *)(void *, UINT, void *, RECT *, DWORD))vt[19])(g_ourTex, 0, &locked, NULL, 0);
    if (hr < 0) return 0;
    pixels = (unsigned *)locked.bits;
    for (state = 0; state < 3; state++)
        FillIcon(pixels, locked.pitch / 4, state);
    for (y = 0; y < HUD_SHEET_H; y++)
    {
        unsigned *row = (unsigned *)((char *)locked.bits + y * locked.pitch);
        int x;
        for (x = HUD_BTN; x < 32; x++) row[x] = 0;
        for (x = 32 + HUD_BTN; x < 64; x++) row[x] = 0;
        for (x = 64 + HUD_BTN; x < HUD_SHEET_W; x++) row[x] = 0;
    }
    ((HRESULT (__stdcall *)(void *, UINT))vt[20])(g_ourTex, 0);
    g_iconReady = 1;
    Log("native assist icon ready");
    return 1;
}

static int InstallDrawHook(void)
{
    DWORD old;
    DWORD rel;
    BYTE *tramp;
    BYTE *target = (BYTE *)VA_DRAW_DESC;
    if (g_hookedDraw) return 1;
    if (!VirtualProtect(target, 8, PAGE_EXECUTE_READWRITE, &old)) return 0;
    memcpy(g_drawStolen, target, 7);
    tramp = (BYTE *)VirtualAlloc(NULL, 32, MEM_COMMIT | MEM_RESERVE, PAGE_EXECUTE_READWRITE);
    if (!tramp)
    {
        VirtualProtect(target, 8, old, &old);
        return 0;
    }
    memcpy(tramp, g_drawStolen, 7);
    tramp[7] = 0xE9;
    rel = (DWORD)(target + 7 - (tramp + 12));
    memcpy(tramp + 8, &rel, 4);
    target[0] = 0xE9;
    rel = (DWORD)((BYTE *)DrawDetour - (target + 5));
    memcpy(target + 1, &rel, 4);
    target[5] = 0x90;
    target[6] = 0x90;
    VirtualProtect(target, 8, old, &old);
    FlushInstructionCache(GetCurrentProcess(), target, 8);
    g_drawTramp = tramp;
    g_hookedDraw = 1;
    return 1;
}

static int DescIsOurs(void *desc)
{
    unsigned char *arr;
    unsigned short count;
    if (!g_btn || !g_iconReady || !desc || !Readable(g_btn, 0x60)) return 0;
    arr = *(unsigned char **)((char *)g_btn + 0x59);
    count = *(unsigned short *)((char *)g_btn + 0x4F);
    if (!arr || count == 0 || count > 9) return 0;
    return (unsigned char *)desc >= arr && (unsigned char *)desc < arr + count * 8;
}

static void *AtlasTextureField(void)
{
    if (!g_atlasHost || g_d3dOff < 0) return NULL;
    if (!Readable(g_atlasHost, (SIZE_T)g_d3dOff + 4)) return NULL;
    return (char *)g_atlasHost + g_d3dOff;
}

static void BeginAtlasSwap(void)
{
    void **field = (void **)AtlasTextureField();
    g_savedTex = NULL;
    if (!field || !g_ourTex) return;
    g_savedTex = *field;
    *field = g_ourTex;
}

static void EndAtlasSwap(void)
{
    void **field = (void **)AtlasTextureField();
    if (!field || !g_savedTex) return;
    *field = g_savedTex;
    g_savedTex = NULL;
}

__declspec(naked) static void DrawDetour(void)
{
    __asm {
        push edx
        push eax
        push edx
        call DescIsOurs
        add esp, 4
        test eax, eax
        pop eax
        pop edx
        jz not_ours
        push edx
        push eax
        call BeginAtlasSwap
        pop eax
        pop edx
        call dword ptr [g_drawTramp]
        push eax
        call EndAtlasSwap
        pop eax
        ret
    not_ours:
        jmp dword ptr [g_drawTramp]
    }
}

__declspec(naked) static void *CanvasNew(void *fn, void *cls, int width, int height)
{
    __asm {
        push ebp
        mov ebp, esp
        push dword ptr [ebp+20]
        mov eax, [ebp+12]
        mov edx, 1
        mov ecx, [ebp+16]
        call dword ptr [ebp+8]
        pop ebp
        ret
    }
}

__declspec(naked) static void *ScanLine(void *bmp, int row)
{
    __asm {
        mov eax, [esp+4]
        mov edx, [esp+8]
        mov ecx, VA_SCANLINE
        call ecx
        ret
    }
}

__declspec(naked) static void CanvasDraw(void *canvas)
{
    __asm {
        mov eax, [esp+4]
        mov edx, 0xFFFFFFFF
        mov ecx, VA_CANVAS_DRAW
        call ecx
        ret
    }
}

/* 圖示畫布同樣是 pf8bit，30px 列距只有 32，寫不進 BGRA。 */
__declspec(naked) static void SetBitmap32(void *bmp)
{
    __asm {
        mov eax, [esp+4]
        mov edx, 7
        mov ecx, VA_SET_PIXELFORMAT
        call ecx
        ret
    }
}

__declspec(naked) static void ReleaseTex(void *slot)
{
    __asm {
        mov eax, [esp+4]
        mov ecx, VA_RELEASE_TEX
        call ecx
        ret
    }
}

__declspec(naked) static void CreateTex(void *canvas)
{
    __asm {
        mov eax, [esp+4]
        mov ecx, VA_CREATE_TEX
        call ecx
        ret
    }
}

/* 畫布建構會把 30×30 收成 32×32。上傳用真實高度，快取最後一列必須對上 32 而不是 30。 */
static int CanvasBitmapSize(void *canvas, void **bmpOut, int *widthOut, int *heightOut)
{
    void *bmp;
    void *inner;
    int width;
    int height;
    if (!Readable(canvas, 0x2C)) return 0;
    bmp = *(void **)((char *)canvas + 4);
    if (!Readable(bmp, 0x30)) return 0;
    inner = *(void **)((char *)bmp + 0x28);
    if (!Readable(inner, 0x24)) return 0;
    width = *(int *)((char *)inner + 0x1C);
    height = *(int *)((char *)inner + 0x20);
    if (height < 0) height = -height;
    if (width < 2 || height < 2 || width > 2048 || height > 2048) return 0;
    if (bmpOut) *bmpOut = bmp;
    if (widthOut) *widthOut = width;
    if (heightOut) *heightOut = height;
    return 1;
}

static int CanvasSpanReadable(unsigned char *row0, unsigned char *last, int pitch, int width)
{
    unsigned char *lo;
    unsigned char *hi;
    int absPitch;
    SIZE_T bytes;
    if (!row0 || !last || pitch == 0 || width < 1) return 0;
    absPitch = pitch < 0 ? -pitch : pitch;
    if (absPitch < width * 4) return 0;
    lo = row0 < last ? row0 : last;
    hi = row0 < last ? last : row0;
    bytes = (SIZE_T)(hi - lo) + (SIZE_T)absPitch;
    return Readable(lo, bytes);
}

/* 格式改完要重寫掃描快取並重建紋理，否則上傳仍走舊的 8 位元緩衝。
   列距必須跟客戶端一樣保留正負號，否則上傳會從錯誤位址搬像素。 */
static int PrepareCanvas32(void *canvas)
{
    void *bmp;
    unsigned char *row0;
    unsigned char *row1;
    unsigned char *last;
    int pitch;
    int width;
    int height;
    if (!CanvasBitmapSize(canvas, &bmp, &width, &height)) return 0;
    SetBitmap32(bmp);
    if (!CanvasBitmapSize(canvas, &bmp, &width, &height)) return 0;
    *((unsigned char *)canvas + 0x14) = 4;
    row0 = (unsigned char *)ScanLine(bmp, 0);
    row1 = (unsigned char *)ScanLine(bmp, 1);
    last = (unsigned char *)ScanLine(bmp, height - 1);
    if (!row0 || !row1 || !last) return 0;
    pitch = (int)(row0 - row1);
    if (pitch == 0) return 0;
    if (last + (height - 1) * pitch != row0) return 0;
    if (!CanvasSpanReadable(row0, last, pitch, width)) return 0;
    *(void **)((char *)canvas + 8) = last;
    *(int *)((char *)canvas + 0x0C) = pitch;
    ReleaseTex((char *)canvas + 0x10);
    CreateTex(canvas);
    *((unsigned char *)canvas + 0x24) = 1;
    return *(void **)((char *)canvas + 0x10) != NULL;
}

static int RefreshCanvasCache(void *canvas)
{
    void *bmp;
    unsigned char *row0;
    unsigned char *row1;
    unsigned char *last;
    int pitch;
    int width;
    int height;
    if (!CanvasBitmapSize(canvas, &bmp, &width, &height)) return 0;
    row0 = (unsigned char *)ScanLine(bmp, 0);
    row1 = (unsigned char *)ScanLine(bmp, 1);
    last = (unsigned char *)ScanLine(bmp, height - 1);
    if (!row0 || !row1 || !last) return 0;
    pitch = (int)(row0 - row1);
    if (pitch == 0) return 0;
    if (last + (height - 1) * pitch != row0) return 0;
    if (!CanvasSpanReadable(row0, last, pitch, width)) return 0;
    *(void **)((char *)canvas + 8) = last;
    *(int *)((char *)canvas + 0x0C) = pitch;
    return 1;
}

static void *GameDevice(void)
{
    void **slot;
    void *dev;
    if (!Readable((void *)VA_DEVICE_SLOT, 4)) return NULL;
    slot = *(void ***)VA_DEVICE_SLOT;
    if (!Readable(slot, 4)) return NULL;
    dev = *slot;
    if (!Readable(dev, 4)) return NULL;
    return dev;
}

static int SetCanvasStage(void *dev, unsigned type, unsigned value)
{
    void **vt;
    HRESULT (__stdcall *setTss)(void *, unsigned, unsigned, unsigned);
    if (!dev || !Readable(dev, 4)) return 0;
    vt = *(void ***)dev;
    if (!Readable(vt, 0x110)) return 0;
    setTss = (HRESULT (__stdcall *)(void *, unsigned, unsigned, unsigned))vt[0x10C / 4];
    if (!setTss) return 0;
    setTss(dev, 0, type, value);
    return 1;
}

static unsigned char *CanvasTssFlag(void)
{
    unsigned char *flag;
    if (!Readable((void *)VA_CANVAS_TSS_FLAG, 4)) return NULL;
    flag = *(unsigned char **)VA_CANVAS_TSS_FLAG;
    if (!Readable(flag, 1)) return NULL;
    return flag;
}

/* 先鎖住 0x47E1A4 旗標，再改 MODULATE，避免 CanvasDraw 重設成白色 TFACTOR。 */
static void BeginCanvasRgb(void)
{
    void *dev = GameDevice();
    unsigned char *flag = CanvasTssFlag();
    if (flag) *flag = 2;
    if (!dev) return;
    SetCanvasStage(dev, 2, 2);
    SetCanvasStage(dev, 3, 3);
    SetCanvasStage(dev, 1, 4);
    SetCanvasStage(dev, 5, 2);
    SetCanvasStage(dev, 6, 3);
    SetCanvasStage(dev, 4, 4);
}

static void EndCanvasRgb(void)
{
    void *dev = GameDevice();
    unsigned char *flag = CanvasTssFlag();
    if (dev)
    {
        SetCanvasStage(dev, 2, 2);
        SetCanvasStage(dev, 3, 3);
        SetCanvasStage(dev, 1, 3);
        SetCanvasStage(dev, 5, 2);
        SetCanvasStage(dev, 6, 3);
        SetCanvasStage(dev, 4, 4);
    }
    if (flag) *flag = 2;
}

/* 把按鈕圖集尺寸清零，mode 0 就唔再畫原本齒輪。 */
__declspec(naked) static void ClearButtonImage(void *btn)
{
    __asm {
        mov eax, [esp+4]
        xor edx, edx
        mov ecx, VA_SET_TEXSIZE
        call ecx
        ret
    }
}

static int EnsureIconCanvas(void)
{
    void *cls;
    int bmpW;
    int bmpH;
    if (g_iconCanvas && Readable(g_iconCanvas, 0x2C) && *(void **)((char *)g_iconCanvas + 0x10)) return 1;
    if (g_iconFailed) return 0;
    if (!Readable((void *)VA_CANVAS_CLASS, 4)) return 0;
    cls = *(void **)VA_CANVAS_CLASS;
    if (!cls) return 0;
    g_iconCanvas = CanvasNew((void *)VA_CANVAS_CTOR, cls, HUD_BTN, HUD_BTN);
    if (!Readable(g_iconCanvas, 0x2C))
    {
        g_iconCanvas = NULL;
        Log("native assist icon canvas failed");
        return 0;
    }
    {
        void *bmp = NULL;
        if (!CanvasBitmapSize(g_iconCanvas, &bmp, &bmpW, &bmpH) || bmpW < HUD_BTN || bmpH < HUD_BTN)
        {
            g_iconCanvas = NULL;
            Log("native assist icon bitmap missing");
            return 0;
        }
        if (!PrepareCanvas32(g_iconCanvas))
        {
            g_iconCanvas = NULL;
            Log("native assist icon texture failed");
            return 0;
        }
    }
    g_iconState = -1;
    g_iconTries = 0;
    Log("native assist icon canvas ready");
    return 1;
}

static int UploadIconState(int state)
{
    void *bmp;
    unsigned char *row0;
    unsigned char *row1;
    int pitch;
    int y;
    int x;
    int bmpW;
    int bmpH;
    if (state < 0 || state > 2) state = 0;
    if (!EnsureIconCanvas()) return 0;
    if (g_iconState == state) return 1;
    if (!CanvasBitmapSize(g_iconCanvas, &bmp, &bmpW, &bmpH)) return 0;
    if (bmpW < HUD_BTN || bmpH < HUD_BTN) return 0;
    row0 = (unsigned char *)ScanLine(bmp, 0);
    row1 = (unsigned char *)ScanLine(bmp, 1);
    if (!row0 || !row1) return 0;
    pitch = (int)(row1 - row0);
    if (pitch < 0) pitch = -pitch;
    if (g_iconState < 0)
    {
        char line[80];
        sprintf(line, "native assist icon pitch %d bmp %dx%d", pitch, bmpW, bmpH);
        Log(line);
    }
    if (pitch < bmpW * 4) return 0;
    for (y = 0; y < bmpH; y++)
    {
        unsigned char *dst = (unsigned char *)ScanLine(bmp, y);
        unsigned *out;
        if (!dst || !Readable(dst, (SIZE_T)pitch)) return 0;
        out = (unsigned *)dst;
        if (y < HUD_BTN)
        {
            const unsigned char *src = g_assistBtnBgra[state] + y * HUD_BTN * 4;
            memcpy(dst, src, HUD_BTN * 4);
            for (x = HUD_BTN; x < bmpW; x++) out[x] = 0;
        }
        else
        {
            for (x = 0; x < bmpW; x++) out[x] = 0;
        }
        for (x = bmpW; x < pitch / 4; x++) out[x] = 0;
    }
    if (!RefreshCanvasCache(g_iconCanvas)) return 0;
    *((unsigned char *)g_iconCanvas + 0x24) = 1;
    g_iconState = state;
    return 1;
}

static int DrawAssistIcon(void *btn)
{
    int state;
    int bmpW;
    int bmpH;
    void *tex;
    if (!btn || btn != g_btn || !Readable(btn, 0x56)) return 0;
    if (!g_iconCanvas || !Readable(g_iconCanvas, 0x2C)) return 0;
    tex = *(void **)((char *)g_iconCanvas + 0x10);
    if (!tex) return 0;
    state = *(unsigned short *)((char *)btn + 0x4D);
    if (!UploadIconState(state)) return 0;
    /* 按鈕 paint 原點已在按鈕左上。寫絕對座標會把鐵砧畫出畫面。 */
    *(short *)((char *)g_iconCanvas + 0x28) = 0;
    *(short *)((char *)g_iconCanvas + 0x2A) = 0;
    /* 只畫 30×30。底層 bmp 是 32×32，UV 用 1/32，不要把整張 POT 拉滿按鈕。 */
    *(short *)((char *)g_iconCanvas + 0x18) = (short)HUD_BTN;
    *(short *)((char *)g_iconCanvas + 0x1A) = (short)HUD_BTN;
    if (CanvasBitmapSize(g_iconCanvas, NULL, &bmpW, &bmpH) && bmpW > 0 && bmpH > 0)
    {
        *(float *)((char *)g_iconCanvas + 0x1C) = 1.0f / (float)bmpW;
        *(float *)((char *)g_iconCanvas + 0x20) = 1.0f / (float)bmpH;
    }
    BeginCanvasRgb();
    CanvasDraw(g_iconCanvas);
    EndCanvasRgb();
    if (!g_loggedIconTex)
    {
        char line[80];
        sprintf(line, "native assist icon tex %p", tex);
        Log(line);
        g_loggedIconTex = 1;
    }
    return 1;
}

static int IconFaultFilter(EXCEPTION_POINTERS *info)
{
    char line[96];
    unsigned code = 0;
    void *addr = NULL;
    if (info && info->ExceptionRecord)
    {
        code = info->ExceptionRecord->ExceptionCode;
        addr = info->ExceptionRecord->ExceptionAddress;
    }
    sprintf(line, "assist icon exception %08X at %p", code, addr);
    Log(line);
    g_iconCanvas = NULL;
    g_iconReady = 0;
    g_iconTries++;
    if (g_iconTries >= 8) g_iconFailed = 1;
    return EXCEPTION_EXECUTE_HANDLER;
}

static void RestoreButtonImage(void *btn)
{
    unsigned size = g_btnTexSize;
    if (!btn || !Readable(btn, 0x59)) return;
    if (!size) size = (unsigned)HUD_BTN | ((unsigned)HUD_BTN << 16);
    DelphiSelfEdx((void *)VA_SET_TEXSIZE, btn, (int)size);
}

static void PaintAssistButton(void *self)
{
    int drawn = 0;
    /* 畫布成功才跳過原生 paint。失敗就恢復 +0x55，避免按鈕整粒消失。 */
    if (self == g_btn && g_iconReady)
    {
        __try
        {
            drawn = DrawAssistIcon(self);
        }
        __except (IconFaultFilter(GetExceptionInformation()))
        {
            drawn = 0;
        }
        if (drawn) return;
        RestoreButtonImage(self);
    }
    if (g_oldBtnPaint) DelphiSelf(g_oldBtnPaint, self);
    if (self == g_btn && !g_iconReady)
    {
        __try
        {
            DrawAssistIcon(self);
        }
        __except (IconFaultFilter(GetExceptionInformation()))
        {
        }
    }
}

__declspec(naked) static void ButtonPaintDetour(void)
{
    __asm {
        push eax
        call PaintAssistButton
        add esp, 4
        ret
    }
}

static int HookButtonPaint(void *btn)
{
    void **vmt;
    DWORD old;
    if (g_btnVmt) return 1;
    if (!Readable(btn, 4)) return 0;
    vmt = *(void ***)btn;
    if (!Readable(vmt, 8) || (unsigned)(INT_PTR)vmt != VA_ROLL_VMT) return 0;
    /* 只改呢粒掣自己的 VMT，唔改原生齒輪同 N。 */
    g_btnVmt = VirtualAlloc(NULL, 0x100, MEM_COMMIT | MEM_RESERVE, PAGE_READWRITE);
    if (!g_btnVmt) return 0;
    memcpy(g_btnVmt, (char *)vmt - 0x80, 0x100);
    g_oldBtnPaint = vmt[0];
    ((void **)((char *)g_btnVmt + 0x80))[0] = (void *)ButtonPaintDetour;
    if (!VirtualProtect(btn, 4, PAGE_READWRITE, &old)) return 0;
    *(void **)btn = (char *)g_btnVmt + 0x80;
    VirtualProtect(btn, 4, old, &old);
    return 1;
}

static int ApplyAssistIcon(void *btn)
{
    if (!btn || !EnsureIconCanvas() || !HookButtonPaint(btn)) return 0;
    /* 像素未寫入前保留原生框，避免按鈕變成空白。 */
    if (!UploadIconState(0)) return 0;
    if (Readable(btn, 0x59)) g_btnTexSize = *(unsigned *)((char *)btn + 0x55);
    ClearButtonImage(btn);
    if (!g_iconReady)
    {
        g_iconReady = 1;
        Log("native assist anvil icon applied");
    }
    return 1;
}

static int CopyNativeImages(void *btn, void *bottom)
{
    static const int fields[] = { 0xB8, 0xC0, 0xC4, 0xC8 };
    int i;
    int state;
    for (i = 0; i < 4; i++)
    {
        void *src = *(void **)((char *)bottom + fields[i]);
        short *arr;
        unsigned short count;
        if (!Readable(src, 0x60)) continue;
        count = *(unsigned short *)((char *)src + 0x4F);
        arr = *(short **)((char *)src + 0x59);
        if (count < 3 || !Readable(arr, 24)) continue;
        DelphiSelfEdx((void *)VA_SET_STATES, btn, 3);
        for (state = 0; state < 3; state++)
            DelphiImage((void *)VA_SET_IMAGE, btn, state, arr + state * 4);
        Log("native assist copied toolbar icon");
        return 1;
    }
    return 0;
}

static int ApplyNativeImages(void *btn, void *bottom)
{
    if (g_imagesReady) return 1;
    /* 唔好再探測或呼叫 d3d9。上次 GetType 讀到未完成物件的 +0x14，直接閃退。 */
    if (!bottom || !CopyNativeImages(btn, bottom)) return 0;
    /* 畫布未就緒就先留原生框，避免空白掣；成功就改畫鐵砧。 */
    if (!ApplyAssistIcon(btn))
        Log("native assist anvil icon pending");
    g_imagesReady = 1;
    return 1;
}

static void *CreateNativeButton(void *bottom)
{
    void *cls;
    void *owner;
    void *btn;
    if (!Readable((void *)VA_ROLL_CLASS, 4)) return NULL;
    cls = *(void **)VA_ROLL_CLASS;
    /* 原生底部掣同底欄共用同一個父控件，唔係掛喺底欄自己下面。 */
    owner = WidgetParent(bottom);
    if (!cls || !owner) return NULL;
    btn = DelphiNew((void *)VA_ROLL_CTOR, cls, owner);
    if (!Readable(btn, 0x10C) || WidgetParent(btn) != owner) return NULL;
    SetNativeBounds(btn, 0, 0, HUD_BTN, HUD_BTN);
    *(unsigned *)((char *)btn + 0x51) = 0x5F000030;
    *(unsigned *)((char *)btn + 0x41) = 0xFFFFFFFF;
    if (!ApplyNativeImages(btn, bottom))
        Log("native assist icon pending");
    *(void **)((char *)btn + 0xBC) = btn;
    *(void **)((char *)btn + 0xB8) = (void *)OnNativeClick;
    *(void **)((char *)btn + 0xEC) = btn;
    *(void **)((char *)btn + 0xE8) = (void *)OnNativeEnter;
    *(void **)((char *)btn + 0xF4) = btn;
    *(void **)((char *)btn + 0xF0) = (void *)OnNativeLeave;
    DelphiSelfEdx((void *)VA_SET_VISIBLE, btn, 0);
    Log("native assist button created");
    return btn;
}

static int RectsOverlap(RECT a, RECT b)
{
    return a.left < b.right && a.right > b.left && a.top < b.bottom && a.bottom > b.top;
}

static int CollectCluster(void *bottom, RECT *out, int cap)
{
    static const int fields[] = { 0xB8, 0xC0, 0xC4, 0xC8 };
    int i;
    int n = 0;
    for (i = 0; i < 4 && n < cap; i++)
    {
        void *btn = *(void **)((char *)bottom + fields[i]);
        RECT rc;
        int w;
        int h;
        if (!WidgetVisible(btn)) continue;
        WidgetAbsRect(btn, &rc);
        w = rc.right - rc.left;
        h = rc.bottom - rc.top;
        if (w < 26 || w > 42 || h < 26 || h > 42) continue;
        out[n++] = rc;
    }
    return n;
}

static int PlaceOccupied(RECT cand, RECT *cluster, int n, RECT *blueRc, int hasBlue)
{
    int i;
    for (i = 0; i < n; i++)
        if (RectsOverlap(cand, cluster[i])) return 1;
    if (hasBlue && RectsOverlap(cand, *blueRc)) return 1;
    return 0;
}

static void PlaceNativeButton(void)
{
    void *bottom = BottomUi();
    void *blue;
    RECT cluster[4];
    RECT blueRc;
    RECT cand;
    RECT nRc;
    RECT gearRc;
    int n;
    int pitch = 32;
    int x;
    int y;
    int guard;
    RECT parentRc;
    void *parent;
    void *nBtn;
    void *gearBtn;
    if (!g_btn || !bottom) return;
    n = CollectCluster(bottom, cluster, 4);
    nBtn = *(void **)((char *)bottom + 0xC0);
    gearBtn = *(void **)((char *)bottom + 0xB8);
    if (n <= 0 && !WidgetVisible(nBtn) && !WidgetVisible(gearBtn))
    {
        DelphiSelfEdx((void *)VA_SET_VISIBLE, g_btn, 0);
        PlaceTip(0);
        return;
    }
    if (WidgetVisible(nBtn) && WidgetVisible(gearBtn))
    {
        WidgetAbsRect(nBtn, &nRc);
        WidgetAbsRect(gearBtn, &gearRc);
        if (gearRc.left > nRc.left) pitch = gearRc.left - nRc.left;
        if (pitch < 28 || pitch > 42) pitch = 32;
    }
    blue = BlueIcon();
    memset(&blueRc, 0, sizeof(blueRc));
    /* 鐵砧固定放在 N 左側，避免跟著藍色圖示跑到 parent 右緣外被裁掉。 */
    if (WidgetVisible(nBtn))
    {
        WidgetAbsRect(nBtn, &nRc);
        x = nRc.left - pitch;
        y = nRc.top + ((nRc.bottom - nRc.top) - HUD_BTN) / 2;
        if (blue) WidgetAbsRect(blue, &blueRc);
    }
    else if (blue)
    {
        WidgetAbsRect(blue, &blueRc);
        x = blueRc.left - pitch;
        y = blueRc.top + ((blueRc.bottom - blueRc.top) - HUD_BTN) / 2;
    }
    else
    {
        DelphiSelfEdx((void *)VA_SET_VISIBLE, g_btn, 0);
        PlaceTip(0);
        return;
    }
    cand.left = x;
    cand.top = y;
    cand.right = x + HUD_BTN;
    cand.bottom = y + HUD_BTN;
    for (guard = 0; guard < 6 && PlaceOccupied(cand, cluster, n, &blueRc, blue != NULL); guard++)
    {
        cand.top -= pitch;
        cand.bottom -= pitch;
    }
    x = cand.left;
    y = cand.top;
    parent = WidgetParent(g_btn);
    if (parent)
    {
        WidgetAbsRect(parent, &parentRc);
        x -= parentRc.left;
        y -= parentRc.top;
    }
    if (parent)
    {
        RECT localParent;
        int pw;
        int ph;
        localParent.left = *(short *)((char *)parent + 0x10);
        localParent.top = *(short *)((char *)parent + 0x12);
        localParent.right = *(short *)((char *)parent + 0x14);
        localParent.bottom = *(short *)((char *)parent + 0x16);
        pw = localParent.right - localParent.left;
        ph = localParent.bottom - localParent.top;
        if (pw > HUD_BTN && x + HUD_BTN > pw) x = pw - HUD_BTN;
        if (ph > HUD_BTN && y + HUD_BTN > ph) y = ph - HUD_BTN;
        if (x < 0) x = 0;
        if (y < 0) y = 0;
    }
    SetNativeBounds(g_btn, x, y, x + HUD_BTN, y + HUD_BTN);
    DelphiSelfEdx((void *)VA_SET_VISIBLE, g_btn, g_inGame ? 1 : 0);
    if (g_inGame) DelphiSelf((void *)VA_BRING_FRONT, g_btn);
    {
        static int lastX = 0x7fffffff;
        static int lastY = 0x7fffffff;
        static int lastVis = -1;
        int vis = WidgetVisible(g_btn) ? 1 : 0;
        int pw = 0;
        int ph = 0;
        if (parent)
        {
            pw = *(short *)((char *)parent + 0x14) - *(short *)((char *)parent + 0x10);
            ph = *(short *)((char *)parent + 0x16) - *(short *)((char *)parent + 0x12);
        }
        if (!g_loggedPlace || x != lastX || y != lastY || vis != lastVis)
        {
            char line[160];
            sprintf(line, "native assist place final %d,%d %dx%d vis %d parent %d,%d %dx%d n %d,%d",
                x, y, HUD_BTN, HUD_BTN, vis,
                parent ? parentRc.left : 0, parent ? parentRc.top : 0, pw, ph,
                WidgetVisible(nBtn) ? nRc.left : -1, WidgetVisible(nBtn) ? nRc.top : -1);
            Log(line);
            g_loggedPlace = 1;
            lastX = x;
            lastY = y;
            lastVis = vis;
        }
    }
}

static void NativeTick(void)
{
    void *bottom;
    if (!g_game || !IsWindow(g_game) || IsIconic(g_game) || !g_inGame)
    {
        if (g_btn) DelphiSelfEdx((void *)VA_SET_VISIBLE, g_btn, 0);
        PlaceTip(0);
        return;
    }
    bottom = BottomUi();
    if (!bottom) return;
    if (!g_btn) g_btn = CreateNativeButton(bottom);
    if (g_btn && !g_imagesReady && !ApplyNativeImages(g_btn, bottom))
    {
        DelphiSelfEdx((void *)VA_SET_VISIBLE, g_btn, 0);
        return;
    }
    if (g_btn && g_imagesReady && !g_iconReady)
    {
        __try
        {
            if (!ApplyAssistIcon(g_btn))
            {
                g_iconTries++;
                if (g_iconTries >= 8) g_iconFailed = 1;
            }
        }
        __except (IconFaultFilter(GetExceptionInformation()))
        {
        }
    }
    if (g_btn) PlaceNativeButton();
}

static LRESULT CALLBACK GameProc(HWND hwnd, UINT msg, WPARAM wp, LPARAM lp)
{
    if (msg == WM_SIZE)
    {
        /* 解析度或視窗化改變後立刻重算，避免輔助窗蓋住快捷列。 */
        NsNativeWinRefit();
    }
    if (msg == WM_TIMER && wp == HUD_TIMER)
    {
        NativeTick();
        NsNativeWinTick();
        /* 表單每幀置頂後再把鐵砧提前，避免大窗蓋住右下角。 */
        if (g_btn) PlaceNativeButton();
        NsAssistPollEsc();
        return 0;
    }
    /* 自動強化進行中優先取消並吞掉 ESC，避免子視窗漏接或系統選單吃掉。非進行中維持原行為。 */
    if (((msg == WM_KEYDOWN || msg == WM_SYSKEYDOWN || msg == WM_KEYUP || msg == WM_SYSKEYUP)
            && wp == VK_ESCAPE
            || msg == WM_CHAR && wp == 27
            || msg == WM_SYSCOMMAND && (wp & 0xFFF0) == SC_KEYMENU))
    {
        HWND fg = GetForegroundWindow();
        DWORD pid = 0;
        int running = NsAssistRunning();
        char line[140];
        if (fg) GetWindowThreadProcessId(fg, &pid);
        sprintf(line, "esc layer=hud msg=%u running=%d editMatch=%d fgPid=%lu",
            (unsigned)msg, running, g_editMatch, (unsigned long)pid);
        Log(line);
        if (running && (!fg || pid == GetCurrentProcessId()))
        {
            if (msg == WM_KEYDOWN || msg == WM_SYSKEYDOWN || msg == WM_SYSCOMMAND || msg == WM_CHAR)
                NsAssistRequestCancel();
            return 0;
        }
    }
    if (msg == WM_LBUTTONDOWN || msg == WM_LBUTTONDBLCLK || msg == WM_LBUTTONUP
        || msg == WM_MOUSEMOVE || msg == WM_RBUTTONDOWN || msg == WM_RBUTTONUP)
    {
        /* 點選背包時先讓背包格處理，避免輔助表單蓋住裝備欄後選不到。 */
        if (!g_bagPick && NsNativeWinMouse(hwnd, msg, (short)LOWORD(lp), (short)HIWORD(lp)))
            return 0;
    }
    if (msg == WM_MOUSEWHEEL)
        NsNativeWinWheel(hwnd, (short)LOWORD(lp), (short)HIWORD(lp), GET_WHEEL_DELTA_WPARAM(wp));
    if (msg == WM_NCDESTROY)
    {
        WNDPROC old = g_oldProc;
        KillTimer(hwnd, HUD_TIMER);
        g_hooked = NULL;
        g_oldProc = NULL;
        if (old) return CallWindowProc(old, hwnd, msg, wp, lp);
    }
    return CallWindowProc(g_oldProc, hwnd, msg, wp, lp);
}

static void AttachGameWindow(void)
{
    HWND game;
    if (!g_game || !IsWindow(g_game)) NsGameWndRefresh();
    game = g_game;
    if (!game || !IsWindow(game) || game == g_hooked) return;
    g_oldProc = (WNDPROC)SetWindowLongPtr(game, GWLP_WNDPROC, (LONG_PTR)GameProc);
    if (!g_oldProc) return;
    g_hooked = game;
    SetTimer(game, HUD_TIMER, 200, NULL);
    Log("native assist attached");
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
    if (msg == WM_TIMER)
    {
        AttachGameWindow();
        return 0;
    }
    if (msg == WM_MOUSEACTIVATE) return MA_NOACTIVATE;
    return DefWindowProc(hwnd, msg, wp, lp);
}

int NsHudIsChrome(HWND hwnd)
{
    return hwnd && hwnd == g_hudTip;
}

void NsHudCreate(HINSTANCE inst)
{
    WNDCLASSA wc;
    memset(&wc, 0, sizeof(wc));
    wc.lpfnWndProc = HudTipProc;
    wc.hInstance = inst;
    wc.lpszClassName = "NosCoreUiHudTip";
    wc.hCursor = LoadCursor(NULL, IDC_ARROW);
    wc.hbrBackground = (HBRUSH)GetStockObject(NULL_BRUSH);
    RegisterClassA(&wc);
    g_hud = NULL;
    g_hudTip = CreateWindowExA(WS_EX_TOPMOST | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE,
        "NosCoreUiHudTip", "輔助強化", WS_POPUP, 0, 0, HUD_TIP_W, HUD_TIP_H, NULL, NULL, inst, NULL);
    AttachGameWindow();
    SetTimer(g_hudTip, 1, 400, NULL);
}

/* Tip 視窗計時器用嚟重試掛上遊戲主視窗。真正建立按鈕只喺遊戲執行緒做。 */
