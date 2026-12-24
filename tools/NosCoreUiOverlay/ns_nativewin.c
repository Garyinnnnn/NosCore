#include "ns_plugin.h"

/* 輔助強化改掛遊戲原生表單。繪製走客戶端 TLBSCanvasTextureEX，不呼叫 d3d9。 */
#define VA_FORM_CLASS 0x49EBAC
#define VA_FORM_CTOR 0x4A6EB0
#define VA_FORM_VMT 0x49EBF8
#define VA_FORM_SHOW 0x4A1150
#define VA_FORM_DRAG 0x4A660C
#define VA_BRING_FRONT 0x47CDAC
#define VA_SET_BOUNDS 0x47C888
#define VA_SET_VISIBLE 0x47CA1C
#define VA_ABS_POS 0x47C974
#define VA_BOTTOM_SLOT 0x790ACC
#define VA_BOTTOM_PTR 0x920124
#define VA_BOTTOM_VMT 0x5ABACC
#define VA_CANVAS_CLASS 0x47D064
#define VA_CANVAS_CTOR 0x47D9A8
#define VA_CANVAS_DRAW 0x47E354
#define VA_SCANLINE 0x42C0CC
#define VA_SET_PIXELFORMAT 0x42CF0C
#define VA_RELEASE_TEX 0x4071D4
#define VA_CREATE_TEX 0x47D510
#define VA_DEVICE_SLOT 0x791ABC
#define VA_CANVAS_TSS_FLAG 0x78EC88
#define VA_TIP_SLOT 0x791AB4
#define VA_TIP_SHOW 0x67B498
#define VA_TIP_HIDE 0x67B48C
#define VA_ACTIVE_FORM 0x78362C
#define VA_INFO_MGR 0x78FCF8

typedef struct NativeRect
{
    short left;
    short top;
    short right;
    short bottom;
} NativeRect;

static void *g_form;
static void *g_canvas;
static void *g_vmtCopy;
static void *g_oldPaint;
static void *g_oldDown;
static void *g_oldMove;
static void *g_oldUp;
static int g_wantShow;
static int g_loggedPlace;
static int g_canvasFailed;
static int g_canvasTries;
static int g_loggedDraw;
static int g_tipHooked;
static unsigned char g_tipStolen[8];
static void *g_tipTramp;
static int g_drag;
static int g_dragMouseX;
static int g_dragMouseY;
static int g_dragLeft;
static int g_dragTop;
static int g_dragScreenX;
static int g_dragScreenY;
static int g_loggedClick;
static int g_loggedDrag;
static const char *g_mousePath = "?";
static int g_loggedPlaceForm;
static int g_panelHeld;
static DWORD g_infoHideUntil;
static HDC g_memDc;
static HBITMAP g_memBmp;
static void *g_bits;
static int g_pitch;

static RECT GearPickRectNative(void);
static RECT BagPickRectNative(void);
static void *BottomUi(void);
static void *WidgetParent(void *widget);
static void WidgetLocal(void *widget, RECT *rc);
static void WidgetAbs(void *widget, RECT *rc);
static void SetBounds(void *widget, int left, int top, int right, int bottom);
static void HideFormCaption(void);
static void ClampFormPlace(void);
static void HandlePanelMouse(UINT msg, int cx, int cy, int clientX, int clientY);
static void PollPanelDrag(void);
static void EndPanelDrag(void);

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

__declspec(naked) static unsigned DelphiAbsPos(void *widget)
{
    __asm {
        mov eax, [esp+4]
        mov edx, VA_ABS_POS
        call edx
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

/* 畫布預設 pf8bit，列距不夠寫 BGRA。改成 pf32bit 之後 ScanLine 才是 4 bytes。 */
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

/* 畫布建構 0x47D1C8 會把寬高收到 2 的冪：992×560 實際是 1024×1024。
   上傳 0x47D664 用點陣圖真實高度，不是我們請求的 WIN_H。
   快取最後一列若仍用 560，登入建立紋理時會在 0x4031AD 讀出緩衝區。 */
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
    if (bytes < (SIZE_T)width * 4) return 0;
    return Readable(lo, bytes);
}

/* 只改點陣圖格式不夠。上傳仍用建立時的 8 位元快取和舊紋理，畫面會維持空白。
   客戶端上傳用 signed 列距：來源 = 最後一列 + (高度-1-列) * (ScanLine0 - ScanLine1)。
   列距若取絕對值，由上而下的點陣圖會讀出緩衝區。 */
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
    if (last + (height - 1) * pitch != row0)
    {
        Log("assist canvas cache mismatch");
        return 0;
    }
    if (!CanvasSpanReadable(row0, last, pitch, width))
    {
        Log("assist canvas span unreadable");
        return 0;
    }
    *(void **)((char *)canvas + 8) = last;
    *(int *)((char *)canvas + 0x0C) = pitch;
    ReleaseTex((char *)canvas + 0x10);
    CreateTex(canvas);
    *((unsigned char *)canvas + 0x24) = 1;
    return *(void **)((char *)canvas + 0x10) != NULL;
}

/* ScanLine 可能換緩衝。上傳前重寫 +8/+0xC，否則 dirty 上傳會讀到舊列。 */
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

/* 0x47E1A4 在旗標不是 2 時會把 COLOROP 重設成 SELECTARG2。
   先把旗標設成 2，CanvasDraw 才不會蓋掉 MODULATE。 */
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

static void HideFormCaption(void)
{
    void *cap;
    if (!g_form || !Readable(g_form, 0xB4)) return;
    cap = *(void **)((char *)g_form + 0xB0);
    if (!Readable(cap, 0x1A)) return;
    /* caption 隱藏後 +0x19 仍可命中，標題列點擊會被吃掉。 */
    *((unsigned char *)cap + 0x19) = 0;
    if (*((unsigned char *)cap + 0x18))
        DelphiSelfEdx((void *)VA_SET_VISIBLE, cap, 0);
    SetBounds(cap, 0, 0, 0, 0);
}

static void DarkenFormFill(void)
{
    if (!g_form || !Readable(g_form, 0x91)) return;
    /* mode 1 會先走 mode 0 設裁剪，再用 +0x89 填滿。改成深色，避免左上露出 F0F0F0 白底。 */
    *((unsigned char *)g_form + 0x88) = 1;
    *(unsigned *)((char *)g_form + 0x89) = 0xFF101316;
    *(unsigned *)((char *)g_form + 0x8D) = 0xFF101316;
}

static int ParentSpan(int *widthOut, int *heightOut)
{
    RECT client;
    /* 以遊戲 ClientRect 為準，視窗化與切換解析度才會立刻重算。 */
    if (g_game && GetClientRect(g_game, &client))
    {
        *widthOut = client.right - client.left;
        *heightOut = client.bottom - client.top;
        return *widthOut > 0 && *heightOut > 0;
    }
    return 0;
}

static int ButtonTopLocal(void *btn)
{
    RECT abs;
    void *parent;
    RECT parentAbs;
    if (!btn || !Readable(btn, 0x18)) return 0;
    WidgetAbs(btn, &abs);
    parent = g_form ? WidgetParent(g_form) : NULL;
    if (parent)
    {
        WidgetAbs(parent, &parentAbs);
        abs.top -= parentAbs.top;
    }
    if (abs.top < 80) return 0;
    return abs.top;
}

static int ToolbarTop(void)
{
    void *bottom;
    int top;
    int nTop;
    int gearTop;
    bottom = BottomUi();
    if (!bottom || !Readable(bottom, 0xC4)) return 0;
    nTop = ButtonTopLocal(*(void **)((char *)bottom + 0xC0));
    gearTop = ButtonTopLocal(*(void **)((char *)bottom + 0xB8));
    top = 0;
    if (nTop > 0) top = nTop;
    if (gearTop > 0 && (top == 0 || gearTop < top)) top = gearTop;
    return top;
}

int NsInfoCollapsed(void)
{
    return g_infoCollapsed;
}

int NsInfoCanToggle(void)
{
    return g_fitClientW > 0 && (g_fitClientW <= 1024 || g_fitClientH <= 768);
}

void NsInfoToggle(void)
{
    if (!NsInfoCanToggle()) return;
    g_infoUserOpen = g_infoCollapsed ? 1 : 0;
    g_infoCollapsed = g_infoUserOpen ? 0 : 1;
    ClampFormPlace();
}

int NsLogicalW(void)
{
    return g_fitLogicalW > 0 ? g_fitLogicalW : WIN_W;
}

void NsFitMapPoint(int px, int py, int formW, int formH, int *cx, int *cy)
{
    int logicalW = NsLogicalW();
    int logicalH = WIN_H;
    if (formW < 1) formW = 1;
    if (formH < 1) formH = 1;
    *cx = px * logicalW / formW;
    *cy = py * logicalH / formH;
    if (*cx < 0) *cx = 0;
    if (*cy < 0) *cy = 0;
    if (*cx >= logicalW) *cx = logicalW - 1;
    if (*cy >= logicalH) *cy = logicalH - 1;
}

static void ClampFormPlace(void)
{
    RECT local;
    int left;
    int top;
    int parentW;
    int parentH;
    int maxBottom;
    int toolbar;
    int logicalW;
    int availW;
    int availH;
    int scaleW;
    int scaleH;
    int scale;
    int formW;
    int formH;
    int smallClient;
    if (!g_form || !Readable(g_form, 0x18)) return;
    WidgetLocal(g_form, &local);
    left = local.left;
    top = local.top;
    parentW = WIN_W;
    parentH = WIN_H;
    ParentSpan(&parentW, &parentH);
    g_fitClientW = parentW;
    g_fitClientH = parentH;
    maxBottom = parentH;
    toolbar = ToolbarTop();
    /* 底部快捷列與右下角鐵砧以上才是安全區。 */
    if (toolbar > 80 && toolbar - 8 < maxBottom) maxBottom = toolbar - 8;
    else if (parentH > 72) maxBottom = parentH - 72;
    smallClient = parentW <= 1024 || parentH <= 768;
    if (!smallClient) g_infoUserOpen = 0;
    g_infoCollapsed = smallClient && !g_infoUserOpen;
    logicalW = g_infoCollapsed ? WIN_LEFT : WIN_W;
    availW = parentW - 8;
    availH = maxBottom - 4;
    if (availW < 1) availW = 1;
    if (availH < 1) availH = 1;
    scaleW = availW * 1000 / logicalW;
    scaleH = availH * 1000 / WIN_H;
    scale = scaleW < scaleH ? scaleW : scaleH;
    if (scale > 1000) scale = 1000;
    if (scale < FIT_SCALE_MIN_PERMILLE) scale = FIT_SCALE_MIN_PERMILLE;
    /* 保底解析度仍要讓出快捷列；若下限仍放不下，再降到剛好塞進安全區。 */
    formW = logicalW * scale / 1000;
    formH = WIN_H * scale / 1000;
    if (formW > availW || formH > availH)
    {
        scaleW = availW * 1000 / logicalW;
        scaleH = availH * 1000 / WIN_H;
        scale = scaleW < scaleH ? scaleW : scaleH;
        if (scale < 1) scale = 1;
        formW = logicalW * scale / 1000;
        formH = WIN_H * scale / 1000;
    }
    if (formW < 1) formW = 1;
    if (formH < 1) formH = 1;
    g_fitLogicalW = logicalW;
    g_fitFormW = formW;
    g_fitFormH = formH;
    if (left + formW > parentW) left = parentW - formW;
    if (top + formH > maxBottom) top = maxBottom - formH;
    if (left < 0) left = 0;
    if (top < 0) top = 0;
    if (left == local.left && top == local.top
        && local.right - local.left == formW && local.bottom - local.top == formH)
        return;
    SetBounds(g_form, left, top, left + formW, top + formH);
}

void NsNativeWinRefit(void)
{
    ClampFormPlace();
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

static void *WidgetParent(void *widget)
{
    void *parent;
    if (!Readable(widget, 0x0C)) return NULL;
    parent = *(void **)((char *)widget + 8);
    if (!Readable(parent, 0x24)) return NULL;
    return parent;
}

static void WidgetLocal(void *widget, RECT *rc)
{
    rc->left = *(short *)((char *)widget + 0x10);
    rc->top = *(short *)((char *)widget + 0x12);
    rc->right = *(short *)((char *)widget + 0x14);
    rc->bottom = *(short *)((char *)widget + 0x16);
}

static void WidgetAbs(void *widget, RECT *rc)
{
    unsigned packed;
    int x;
    int y;
    WidgetLocal(widget, rc);
    packed = DelphiAbsPos(widget);
    x = (short)(packed & 0xFFFF);
    y = (short)(packed >> 16);
    rc->right = x + (rc->right - rc->left);
    rc->bottom = y + (rc->bottom - rc->top);
    rc->left = x;
    rc->top = y;
}

static void SetBounds(void *widget, int left, int top, int right, int bottom)
{
    NativeRect rc;
    rc.left = (short)left;
    rc.top = (short)top;
    rc.right = (short)right;
    rc.bottom = (short)bottom;
    DelphiSelfEdx((void *)VA_SET_BOUNDS, widget, (int)(INT_PTR)&rc);
}

static void *TipWidget(void)
{
    void **slot;
    void *tip;
    if (!Readable((void *)VA_TIP_SLOT, 4)) return NULL;
    slot = *(void ***)VA_TIP_SLOT;
    if (!Readable(slot, 4)) return NULL;
    tip = *slot;
    if (!Readable(tip, 0x30)) return NULL;
    return tip;
}

void NsServerTipHide(void)
{
    void *tip = TipWidget();
    if (!tip) return;
    DelphiSelf((void *)VA_TIP_HIDE, tip);
}

void NsNativeInfoHide(void)
{
    void **slot;
    void *mgr;
    void **forms;
    int count;
    int i;
    NsServerTipHide();
    if (!Readable((void *)VA_INFO_MGR, 4)) return;
    slot = *(void ***)VA_INFO_MGR;
    if (!Readable(slot, 4)) return;
    mgr = *slot;
    if (!Readable(mgr, 0x32)) return;
    forms = *(void ***)((char *)mgr + 0x2C);
    if (!forms || !Readable((char *)forms - 4, 4)) return;
    count = *((int *)forms - 1);
    if (count < 0 || count > 16) return;
    if (!Readable(forms, (SIZE_T)count * 4)) return;
    /* 只關原生情報疊窗，不動輔助表單，也不改右側現時裝備數值。 */
    for (i = 0; i < count; i++)
    {
        void *info = forms[i];
        if (!info || info == g_form || !Readable(info, 0x1A)) continue;
        if (*((unsigned char *)info + 0x18))
            DelphiSelfEdx((void *)VA_SET_VISIBLE, info, 0);
    }
}

void NsNativeInfoDismiss(void)
{
    g_infoHideUntil = GetTickCount() + 2500;
    NsNativeInfoHide();
}

static void __declspec(naked) TipShowDetour(void)
{
    __asm {
        push eax
        call TipWidget
        mov edx, eax
        pop eax
        cmp eax, edx
        jne not_tip
        push eax
        call NsServerTipHide
        pop eax
        ret
    not_tip:
        jmp dword ptr [g_tipTramp]
    }
}

void NsServerTipHook(void)
{
    DWORD old;
    DWORD rel;
    BYTE *target = (BYTE *)VA_TIP_SHOW;
    BYTE *tramp;
    if (g_tipHooked) return;
    /* 0x67b498 開頭是完整指令，偷 7 bytes 才不會切斷後面的 call。 */
    if (!VirtualProtect(target, 8, PAGE_EXECUTE_READWRITE, &old)) return;
    memcpy(g_tipStolen, target, 7);
    tramp = (BYTE *)VirtualAlloc(NULL, 32, MEM_COMMIT | MEM_RESERVE, PAGE_EXECUTE_READWRITE);
    if (!tramp)
    {
        VirtualProtect(target, 8, old, &old);
        return;
    }
    memcpy(tramp, g_tipStolen, 7);
    tramp[7] = 0xE9;
    rel = (DWORD)(target + 7 - (tramp + 12));
    memcpy(tramp + 8, &rel, 4);
    target[0] = 0xE9;
    rel = (DWORD)((BYTE *)TipShowDetour - (target + 5));
    memcpy(target + 1, &rel, 4);
    target[5] = 0x90;
    target[6] = 0x90;
    VirtualProtect(target, 8, old, &old);
    FlushInstructionCache(GetCurrentProcess(), target, 8);
    g_tipTramp = tramp;
    g_tipHooked = 1;
    Log("server tip native hook ready");
}

static int EnsureSurface(void)
{
    BITMAPINFO info;
    HDC screen;
    if (g_memDc && g_bits) return 1;
    screen = GetDC(NULL);
    g_memDc = CreateCompatibleDC(screen);
    ReleaseDC(NULL, screen);
    if (!g_memDc) return 0;
    memset(&info, 0, sizeof(info));
    info.bmiHeader.biSize = sizeof(BITMAPINFOHEADER);
    info.bmiHeader.biWidth = WIN_W;
    info.bmiHeader.biHeight = -WIN_H;
    info.bmiHeader.biPlanes = 1;
    info.bmiHeader.biBitCount = 32;
    info.bmiHeader.biCompression = BI_RGB;
    g_memBmp = CreateDIBSection(g_memDc, &info, DIB_RGB_COLORS, &g_bits, NULL, 0);
    if (!g_memBmp || !g_bits) return 0;
    SelectObject(g_memDc, g_memBmp);
    g_pitch = WIN_W * 4;
    return 1;
}

static int EnsureCanvas(void)
{
    void *cls;
    int bmpW;
    int bmpH;
    if (g_canvas && Readable(g_canvas, 0x2C) && *(void **)((char *)g_canvas + 0x10)) return 1;
    if (g_canvasFailed) return 0;
    if (!Readable((void *)VA_CANVAS_CLASS, 4)) return 0;
    cls = *(void **)VA_CANVAS_CLASS;
    if (!cls) return 0;
    Log("assist canvas begin");
    g_canvas = CanvasNew((void *)VA_CANVAS_CTOR, cls, WIN_W, WIN_H);
    if (!Readable(g_canvas, 0x2C))
    {
        g_canvas = NULL;
        Log("assist canvas alloc failed");
        return 0;
    }
    {
        void *bmp = NULL;
        if (!CanvasBitmapSize(g_canvas, &bmp, &bmpW, &bmpH))
        {
            g_canvas = NULL;
            Log("assist canvas bitmap missing");
            return 0;
        }
        if (bmpW < WIN_W || bmpH < WIN_H)
        {
            g_canvas = NULL;
            Log("assist canvas bitmap too small");
            return 0;
        }
        if (!PrepareCanvas32(g_canvas))
        {
            Log("assist canvas texture failed");
            g_canvas = NULL;
            return 0;
        }
    }
    {
        char line[96];
        sprintf(line, "assist canvas created pitch %d bmp %dx%d",
            *(int *)((char *)g_canvas + 0x0C), bmpW, bmpH);
        Log(line);
    }
    g_canvasTries = 0;
    return 1;
}

static void FillCanvasRow(unsigned char *dst, int pitch, int width, unsigned pixel)
{
    int x;
    unsigned *row = (unsigned *)dst;
    int cols = pitch / 4;
    if (cols < width) cols = width;
    for (x = 0; x < cols; x++) row[x] = pixel;
}

static int CopySurfaceToCanvas(void)
{
    void *bmp;
    int y;
    int x;
    int pitch;
    int bmpW;
    int bmpH;
    unsigned char *row0;
    unsigned char *row1;
    if (!g_canvas || !g_bits) return 0;
    if (!CanvasBitmapSize(g_canvas, &bmp, &bmpW, &bmpH)) return 0;
    if (bmpW < WIN_W || bmpH < WIN_H) return 0;
    row0 = (unsigned char *)ScanLine(bmp, 0);
    row1 = (unsigned char *)ScanLine(bmp, 1);
    if (!row0 || !row1) return 0;
    pitch = (int)(row1 - row0);
    if (pitch < 0) pitch = -pitch;
    if (pitch < bmpW * 4)
    {
        static int logged;
        if (!logged)
        {
            char line[72];
            sprintf(line, "assist canvas pitch %d", pitch);
            Log(line);
            logged = 1;
        }
        return 0;
    }
    for (y = 0; y < bmpH; y++)
    {
        unsigned char *dst = (unsigned char *)ScanLine(bmp, y);
        unsigned *out;
        if (!dst || !Readable(dst, (SIZE_T)pitch)) return 0;
        out = (unsigned *)dst;
        if (y < WIN_H)
        {
            unsigned char *src = (unsigned char *)g_bits + y * g_pitch;
            memcpy(dst, src, (size_t)WIN_W * 4);
            /* GDI BitBlt 不寫 alpha。內容 alpha 若維持 0，畫布會整片透明。 */
            for (x = 0; x < WIN_W; x++) out[x] |= 0xFF000000;
            for (x = WIN_W; x < bmpW; x++) out[x] = 0xFF1A1612;
        }
        else
            FillCanvasRow(dst, pitch, bmpW, 0xFF1A1612);
    }
    if (!RefreshCanvasCache(g_canvas)) return 0;
    *((unsigned char *)g_canvas + 0x24) = 1;
    return 1;
}

static void DrawCanvasOnForm(void)
{
    RECT abs;
    int bmpW;
    int bmpH;
    /* 畫布在計時器建立。繪製期間再建紋理會在上傳時閃退。 */
    if (!g_form || !g_wantShow) return;
    if (!g_canvas || !EnsureSurface())
    {
        if (Readable(g_form, 0x1A) && *((unsigned char *)g_form + 0x18))
            DelphiSelfEdx((void *)VA_SET_VISIBLE, g_form, 0);
        return;
    }
    ClampFormPlace();
    HideFormCaption();
    EnterCriticalSection(&g_lock);
    NsAssistRender(g_memDc);
    LeaveCriticalSection(&g_lock);
    if (!CopySurfaceToCanvas()) return;
    WidgetAbs(g_form, &abs);
    /* 表單 paint 已把原點移到表單左上。再寫絕對座標會把畫布再偏一次，左上露出白底。 */
    *(short *)((char *)g_canvas + 0x28) = 0;
    *(short *)((char *)g_canvas + 0x2A) = 0;
    /* 畫布顯示尺寸跟縮放後的表單一致；UV 只取目前可視的邏輯寬度。 */
    {
        int logicalW = NsLogicalW();
        int formW = g_fitFormW > 0 ? g_fitFormW : logicalW;
        int formH = g_fitFormH > 0 ? g_fitFormH : WIN_H;
        *(short *)((char *)g_canvas + 0x18) = (short)formW;
        *(short *)((char *)g_canvas + 0x1A) = (short)formH;
        if (CanvasBitmapSize(g_canvas, NULL, &bmpW, &bmpH) && bmpW > 0 && bmpH > 0 && formW > 0 && formH > 0)
        {
            *(float *)((char *)g_canvas + 0x1C) = (float)logicalW / ((float)formW * (float)bmpW);
            *(float *)((char *)g_canvas + 0x20) = (float)WIN_H / ((float)formH * (float)bmpH);
        }
    }
    BeginCanvasRgb();
    CanvasDraw(g_canvas);
    EndCanvasRgb();
    if (!g_loggedDraw)
    {
        char line[128];
        RECT local;
        void *tex = NULL;
        WidgetLocal(g_form, &local);
        if (Readable(g_canvas, 0x14)) tex = *(void **)((char *)g_canvas + 0x10);
        sprintf(line, "assist canvas drawn tex %p form %p abs %d,%d local %d,%d %dx%d",
            tex, g_form, abs.left, abs.top, local.left, local.top,
            local.right - local.left, local.bottom - local.top);
        Log(line);
        g_loggedDraw = 1;
    }
}

static void CallOrigPaint(void *self)
{
    void *fn = g_oldPaint;
    if (!fn) return;
    __asm {
        mov eax, self
        call fn
    }
}

static int DrawFaultFilter(EXCEPTION_POINTERS *info)
{
    char line[96];
    unsigned code = 0;
    void *addr = NULL;
    if (info && info->ExceptionRecord)
    {
        code = info->ExceptionRecord->ExceptionCode;
        addr = info->ExceptionRecord->ExceptionAddress;
    }
    sprintf(line, "assist draw exception %08X at %p", code, addr);
    Log(line);
    g_canvas = NULL;
    g_canvasTries++;
    /* 登入當下失敗允許重試，避免一次 AV 之後視窗永遠空白。 */
    if (g_canvasTries >= 8) g_canvasFailed = 1;
    return EXCEPTION_EXECUTE_HANDLER;
}

static void FormPaint(void *self)
{
    /* 先藏 caption、改深色填滿，再跑原生 paint 設裁剪。白底若先畫，左上會留 L 形白邊。 */
    if (self == g_form)
    {
        HideFormCaption();
        DarkenFormFill();
    }
    CallOrigPaint(self);
    if (self != g_form) return;
    HideFormCaption();
    __try
    {
        DrawCanvasOnForm();
    }
    __except (DrawFaultFilter(GetExceptionInformation()))
    {
    }
}

static void __declspec(naked) PaintDetour(void)
{
    __asm {
        push eax
        call FormPaint
        add esp, 4
        ret
    }
}

static int MapMouse(void *self, int x, int y, int *outX, int *outY)
{
    RECT local;
    int w;
    int h;
    if (self != g_form) return 0;
    WidgetLocal(self, &local);
    w = local.right - local.left;
    h = local.bottom - local.top;
    if (w < 1) w = 1;
    if (h < 1) h = 1;
    /* 滑鼠若給的是絕對座標，先轉回表單區域。 */
    if (x > w + 8 || y > h + 8 || x < -8 || y < -8)
    {
        RECT abs;
        WidgetAbs(self, &abs);
        x -= abs.left;
        y -= abs.top;
    }
    NsFitMapPoint(x, y, w, h, outX, outY);
    return 1;
}

static void PostMouse(UINT msg, int x, int y)
{
    if (!g_overlay) return;
    PostMessage(g_overlay, msg, (msg == WM_MOUSEMOVE) ? 0 : MK_LBUTTON, MAKELPARAM(x, y));
}

static void EndPanelDrag(void)
{
    RECT now;
    if (!g_drag) return;
    g_drag = 0;
    /* 舊版曾 SetCapture；若殘留擷取，放開以免另一個客戶端收不到滑鼠。 */
    if (g_game && GetCapture() == g_game)
        ReleaseCapture();
    if (!g_form) return;
    WidgetLocal(g_form, &now);
    /* 存父控件區域座標，不可再寫絕對座標，否則下次會把表單放到畫面外。 */
    g_offX = now.left;
    g_offY = now.top;
    SaveOffset();
    ClampFormPlace();
}

static void HandlePanelMouse(UINT msg, int cx, int cy, int clientX, int clientY)
{
    RECT local;
    if (!g_form) return;
    WidgetLocal(g_form, &local);
    if (msg == WM_LBUTTONDOWN || msg == WM_LBUTTONDBLCLK)
    {
        /* 上次放開若沒進到表單，先結束殘留拖曳，避免後續點擊仍在拖窗。 */
        if (g_drag) EndPanelDrag();
        {
            RECT abs;
            RECT match = MatchRect();
            RECT scaled;
            char line[280];
            int logicalW = NsLogicalW();
            int formW;
            int formH;
            int filled = (g_tab >= 0 && g_tab <= 4) ? FilledOnTab(g_tab) : 0;
            int hit;
            WidgetAbs(g_form, &abs);
            formW = abs.right - abs.left;
            formH = abs.bottom - abs.top;
            if (logicalW < 1) logicalW = 1;
            if (formW < 1) formW = 1;
            if (formH < 1) formH = 1;
            scaled.left = match.left * formW / logicalW;
            scaled.top = match.top * formH / WIN_H;
            scaled.right = match.right * formW / logicalW;
            scaled.bottom = match.bottom * formH / WIN_H;
            hit = Hit(match, cx, cy);
            sprintf(line,
                "native assist click path=%s logic %d,%d form %d,%d %dx%d match %d,%d-%d,%d scaled %d,%d-%d,%d filled %d enabled %d hit %d tab %d",
                g_mousePath, cx, cy, abs.left, abs.top, formW, formH,
                match.left, match.top, match.right, match.bottom,
                scaled.left, scaled.top, scaled.right, scaled.bottom,
                filled, filled > 0, hit, g_tab);
            Log(line);
            g_loggedClick = 1;
        }
        /* 標題列拖曳改用客戶區座標，避免區域座標隨表單移動而抵消。 */
        if (cy < 32 && !Hit(CloseRect(), cx, cy)
            && !Hit(GearPickRectNative(), cx, cy) && !Hit(BagPickRectNative(), cx, cy)
            && !(NsInfoCanToggle() && Hit(InfoToggleRect(), cx, cy)))
        {
            g_drag = 1;
            g_dragMouseX = clientX;
            g_dragMouseY = clientY;
            g_dragLeft = local.left;
            g_dragTop = local.top;
            /* 不 SetCapture：擷取是桌面全域的，按住拖曳時另一個遊戲客戶端會點不到。改由計時器跟游標。 */
            {
                POINT pt;
                GetCursorPos(&pt);
                g_dragScreenX = pt.x;
                g_dragScreenY = pt.y;
            }
            if (!g_loggedDrag)
            {
                Log("native assist drag start");
                g_loggedDrag = 1;
            }
        }
        else
            PostMouse(WM_LBUTTONDOWN, cx, cy);
        DelphiSelf((void *)VA_BRING_FRONT, g_form);
        return;
    }
    if (msg == WM_MOUSEMOVE)
    {
        if (g_drag)
        {
            int left;
            int top;
            /* 放開訊息若遺失，左鍵已抬起就結束拖曳，避免表單跟著游標跑。 */
            if (!(GetKeyState(VK_LBUTTON) & 0x8000))
            {
                EndPanelDrag();
                return;
            }
            left = g_dragLeft + (clientX - g_dragMouseX);
            top = g_dragTop + (clientY - g_dragMouseY);
            SetBounds(g_form, left, top, left + g_fitFormW, top + g_fitFormH);
            ClampFormPlace();
            return;
        }
        PostMouse(WM_MOUSEMOVE, cx, cy);
        return;
    }
    if (msg == WM_LBUTTONUP)
    {
        if (g_drag)
            EndPanelDrag();
        PostMouse(WM_LBUTTONUP, cx, cy);
        ClampFormPlace();
        return;
    }
    if (msg == WM_RBUTTONDOWN)
        PostMouse(WM_RBUTTONDOWN, cx, cy);
}

static void FormMouse(void *self, UINT msg, int x, int y)
{
    int cx;
    int cy;
    RECT abs;
    int clientX;
    int clientY;
    g_mousePath = "vmt";
    if (!MapMouse(self, x, y, &cx, &cy)) return;
    WidgetAbs(self, &abs);
    /* cx／cy 已是邏輯座標；拖曳要用表單上的實際像素。 */
    clientX = abs.left + (g_fitFormW > 0 ? cx * (abs.right - abs.left) / NsLogicalW() : cx);
    clientY = abs.top + (g_fitFormH > 0 ? cy * (abs.bottom - abs.top) / WIN_H : cy);
    HandlePanelMouse(msg, cx, cy, clientX, clientY);
}

/* 這兩個矩形跟 overlay 標題列按鈕一致，避免拖曳時誤觸。 */
RECT GearPickRectNative(void)
{
    RECT rc = { WIN_LEFT - 116, 6, WIN_LEFT - 36, 28 };
    return rc;
}

RECT BagPickRectNative(void)
{
    RECT rc = { WIN_LEFT - 214, 6, WIN_LEFT - 122, 28 };
    return rc;
}

static void CallOrigMouse(void *fn, void *self, int buttons, int x, int y)
{
    if (!fn) return;
    __asm {
        push y
        mov ecx, x
        mov edx, buttons
        mov eax, self
        call fn
    }
}

static void MouseDownCore(void *self, int buttons, int x, int y)
{
    /* 輔助表單自己處理拖曳與點擊，不再走原生縮放，避免邊緣把內容點擊吃掉。 */
    if (self == g_form && g_wantShow)
    {
        FormMouse(self, WM_LBUTTONDOWN, x, y);
        return;
    }
    CallOrigMouse(g_oldDown, self, buttons, x, y);
}

static void MouseMoveCore(void *self, int buttons, int x, int y)
{
    if (self == g_form && g_wantShow)
    {
        FormMouse(self, WM_MOUSEMOVE, x, y);
        return;
    }
    CallOrigMouse(g_oldMove, self, buttons, x, y);
}

static void MouseUpCore(void *self, int buttons, int x, int y)
{
    if (self == g_form && g_wantShow)
    {
        FormMouse(self, WM_LBUTTONUP, x, y);
        return;
    }
    CallOrigMouse(g_oldUp, self, buttons, x, y);
}

static void __declspec(naked) MouseDownDetour(void)
{
    __asm {
        push ebp
        mov ebp, esp
        push dword ptr [ebp+8]
        push ecx
        push edx
        push eax
        call MouseDownCore
        add esp, 16
        pop ebp
        ret 4
    }
}

static void __declspec(naked) MouseMoveDetour(void)
{
    __asm {
        push ebp
        mov ebp, esp
        push dword ptr [ebp+8]
        push ecx
        push edx
        push eax
        call MouseMoveCore
        add esp, 16
        pop ebp
        ret 4
    }
}

static void __declspec(naked) MouseUpDetour(void)
{
    __asm {
        push ebp
        mov ebp, esp
        push dword ptr [ebp+8]
        push ecx
        push edx
        push eax
        call MouseUpCore
        add esp, 16
        pop ebp
        ret 4
    }
}

static int HookFormVmt(void *form)
{
    void **vmt;
    DWORD old;
    if (!Readable(form, 4)) return 0;
    vmt = *(void ***)form;
    if (!Readable(vmt, 0x20) || (unsigned)(INT_PTR)vmt != VA_FORM_VMT) return 0;
    /* Delphi VMT 前面還有類別資訊，多複製一段負偏移，只改我們這份實例。 */
    g_vmtCopy = VirtualAlloc(NULL, 0x100, MEM_COMMIT | MEM_RESERVE, PAGE_READWRITE);
    if (!g_vmtCopy) return 0;
    memcpy(g_vmtCopy, (char *)vmt - 0x80, 0x100);
    g_oldPaint = vmt[0];
    g_oldDown = vmt[1];
    g_oldMove = vmt[4];
    g_oldUp = vmt[5];
    ((void **)((char *)g_vmtCopy + 0x80))[0] = (void *)PaintDetour;
    ((void **)((char *)g_vmtCopy + 0x80))[1] = (void *)MouseDownDetour;
    ((void **)((char *)g_vmtCopy + 0x80))[4] = (void *)MouseMoveDetour;
    ((void **)((char *)g_vmtCopy + 0x80))[5] = (void *)MouseUpDetour;
    if (!VirtualProtect(form, 4, PAGE_READWRITE, &old)) return 0;
    *(void **)form = (char *)g_vmtCopy + 0x80;
    VirtualProtect(form, 4, old, &old);
    return 1;
}

static int CreateForm(void)
{
    void *bottom;
    void *owner;
    void *cls;
    void *prevForm;
    int left;
    int top;
    if (g_form && Readable(g_form, 0x20)) return 1;
    bottom = BottomUi();
    if (!bottom) return 0;
    owner = WidgetParent(bottom);
    if (!owner || !Readable((void *)VA_FORM_CLASS, 4)) return 0;
    cls = *(void **)VA_FORM_CLASS;
    if (!cls) return 0;
    prevForm = NULL;
    if (Readable((void *)VA_ACTIVE_FORM, 4)) prevForm = *(void **)VA_ACTIVE_FORM;
    g_form = DelphiNew((void *)VA_FORM_CTOR, cls, owner);
    /* 建構式會把活動表單全域改成我們這扇，還原以免搶走遊戲原本表單。 */
    if (Readable((void *)VA_ACTIVE_FORM, 4)) *(void **)VA_ACTIVE_FORM = prevForm;
    if (!Readable(g_form, 0xCC) || WidgetParent(g_form) != owner) 
    {
        g_form = NULL;
        return 0;
    }
    if (!HookFormVmt(g_form))
    {
        g_form = NULL;
        return 0;
    }
    left = g_hasOffset ? g_offX : 160;
    top = g_hasOffset ? g_offY : 90;
    /* 舊存檔是絕對座標，負值或過低會把 560 高表單推到底欄。 */
    if (left < 0 || top < 0 || top > 400)
    {
        left = 160;
        top = 90;
    }
    SetBounds(g_form, left, top, left + WIN_W, top + WIN_H);
    ClampFormPlace();
    /* 鎖死尺寸，關掉原生拖曳與縮放，避免 Resize 露出白底。 */
    DelphiSelfEdx((void *)VA_FORM_DRAG, g_form, 0);
    *((unsigned char *)g_form + 0xB6) = 0;
    *((unsigned char *)g_form + 0xC8) = 0;
    *((unsigned char *)g_form + 0x19) = 1;
    DarkenFormFill();
    HideFormCaption();
    ClampFormPlace();
    DelphiSelfEdx((void *)VA_SET_VISIBLE, g_form, 0);
    Log("native assist form created");
    return 1;
}

int NsNativeWinActive(void)
{
    return g_form != NULL;
}

int NsNativeWinVisible(void)
{
    return g_form && g_wantShow && Readable(g_form, 0x1A) && *((unsigned char *)g_form + 0x18);
}

void NsNativeWinRequestShow(int show)
{
    g_wantShow = show ? 1 : 0;
}

void NsNativeWinFocus(void)
{
    g_wantShow = 1;
}

static void PollPanelDrag(void)
{
    POINT pt;
    int left;
    int top;
    if (!g_drag || !g_form) return;
    /* 游標離開本遊戲窗時仍要能結束拖曳，且不可佔用其他行程的滑鼠。 */
    if (!(GetAsyncKeyState(VK_LBUTTON) & 0x8000))
    {
        EndPanelDrag();
        return;
    }
    GetCursorPos(&pt);
    left = g_dragLeft + (pt.x - g_dragScreenX);
    top = g_dragTop + (pt.y - g_dragScreenY);
    SetBounds(g_form, left, top, left + g_fitFormW, top + g_fitFormH);
    ClampFormPlace();
}

void NsNativeWinTick(void)
{
    NsServerTipHide();
    PollPanelDrag();
    if (g_infoHideUntil && (int)(GetTickCount() - g_infoHideUntil) < 0)
        NsNativeInfoHide();
    if (!g_inGame)
    {
        if (g_form) DelphiSelfEdx((void *)VA_SET_VISIBLE, g_form, 0);
        return;
    }
    if (!CreateForm()) return;
    /* 在計時器建立畫布，避免表單繪製中途建立 D3D 紋理。 */
    if (!g_canvas && !g_canvasFailed)
    {
        __try
        {
            if (!EnsureCanvas())
            {
                g_canvasTries++;
                if (g_canvasTries >= 8) g_canvasFailed = 1;
            }
        }
        __except (DrawFaultFilter(GetExceptionInformation()))
        {
        }
    }
    if (g_wantShow)
    {
        /* 畫布未就緒就不要顯示，否則原生表單只剩白底。 */
        if (!g_canvas)
        {
            if (*((unsigned char *)g_form + 0x18))
                DelphiSelfEdx((void *)VA_SET_VISIBLE, g_form, 0);
            return;
        }
        ClampFormPlace();
        HideFormCaption();
        if (!*((unsigned char *)g_form + 0x18))
            DelphiSelf((void *)VA_FORM_SHOW, g_form);
        else
            DelphiSelf((void *)VA_BRING_FRONT, g_form);
        if (!g_loggedPlaceForm)
        {
            RECT local;
            char line[96];
            WidgetLocal(g_form, &local);
            sprintf(line, "native assist form place %d,%d %dx%d",
                local.left, local.top, local.right - local.left, local.bottom - local.top);
            Log(line);
            g_loggedPlaceForm = 1;
        }
    }
    else if (*((unsigned char *)g_form + 0x18))
        DelphiSelfEdx((void *)VA_SET_VISIBLE, g_form, 0);
}

void NsNativeWinWheel(HWND game, int screenX, int screenY, int delta)
{
    RECT abs;
    POINT pt;
    int w;
    int h;
    int cx;
    int cy;
    if (!NsNativeWinVisible() || !g_overlay || !game) return;
    WidgetAbs(g_form, &abs);
    pt.x = screenX;
    pt.y = screenY;
    ScreenToClient(game, &pt);
    if (pt.x < abs.left || pt.y < abs.top || pt.x >= abs.right || pt.y >= abs.bottom) return;
    w = abs.right - abs.left;
    h = abs.bottom - abs.top;
    if (w < 1) w = 1;
    if (h < 1) h = 1;
    NsFitMapPoint(pt.x - abs.left, pt.y - abs.top, w, h, &cx, &cy);
    PostMessage(g_overlay, WM_NSWHEEL, (WPARAM)cx, (LPARAM)delta);
    (void)cy;
}

int NsNativeWinMouse(HWND game, UINT msg, int x, int y)
{
    RECT abs;
    int w;
    int h;
    int cx;
    int cy;
    int inside;
    (void)game;
    if (!NsNativeWinVisible() || !g_form) return 0;
    WidgetAbs(g_form, &abs);
    w = abs.right - abs.left;
    h = abs.bottom - abs.top;
    if (w < 1) w = 1;
    if (h < 1) h = 1;
    inside = x >= abs.left && y >= abs.top && x < abs.right && y < abs.bottom;
    if (msg == WM_LBUTTONDOWN || msg == WM_LBUTTONDBLCLK || msg == WM_RBUTTONDOWN)
    {
        if (!inside) return 0;
        g_panelHeld = 1;
    }
    else if (msg == WM_LBUTTONUP || msg == WM_RBUTTONUP)
    {
        /* 按下已在表單內時，放開即使移出也要吞掉，避免傳到後方裝備格。 */
        if (!g_panelHeld && !g_drag && !inside) return 0;
        g_panelHeld = 0;
    }
    else if (msg == WM_MOUSEMOVE)
    {
        if (!g_drag && !g_panelHeld && !inside) return 0;
    }
    else if (!inside)
        return 0;
    NsFitMapPoint(x - abs.left, y - abs.top, w, h, &cx, &cy);
    g_mousePath = "hud";
    HandlePanelMouse(msg, cx, cy, x, y);
    return 1;
}
