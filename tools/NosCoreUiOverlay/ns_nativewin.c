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
#define VA_TIP_SLOT 0x791AB4
#define VA_TIP_SHOW 0x67B498
#define VA_TIP_HIDE 0x67B48C

#define MIN_W 520
#define MIN_H 300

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
static int g_tipHooked;
static unsigned char g_tipStolen[8];
static void *g_tipTramp;
static int g_drag;
static int g_dragDx;
static int g_dragDy;
static HDC g_memDc;
static HBITMAP g_memBmp;
static void *g_bits;
static int g_pitch;

static RECT GearPickRectNative(void);
static RECT BagPickRectNative(void);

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

/* 只改點陣圖格式不夠。上傳仍用建立時的 8 位元快取和舊紋理，畫面會維持空白。
   客戶端上傳用 signed 列距：來源 = 最後一列 + (高度-1-列) * (ScanLine0 - ScanLine1)。
   列距若取絕對值，由上而下的點陣圖會讀出緩衝區，992×560 視窗會在 0x4031AD 閃退。 */
static int PrepareCanvas32(void *canvas, int height)
{
    void *bmp;
    unsigned char *row0;
    unsigned char *row1;
    unsigned char *last;
    int pitch;
    if (!Readable(canvas, 0x2C) || height < 2) return 0;
    bmp = *(void **)((char *)canvas + 4);
    if (!Readable(bmp, 0x30)) return 0;
    SetBitmap32(bmp);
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
    *(void **)((char *)canvas + 8) = last;
    *(int *)((char *)canvas + 0x0C) = pitch;
    ReleaseTex((char *)canvas + 0x10);
    CreateTex(canvas);
    *((unsigned char *)canvas + 0x24) = 1;
    return *(void **)((char *)canvas + 0x10) != NULL;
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
    if (g_canvas && Readable(g_canvas, 0x2C)) return 1;
    if (g_canvasFailed) return 0;
    if (!Readable((void *)VA_CANVAS_CLASS, 4)) return 0;
    cls = *(void **)VA_CANVAS_CLASS;
    if (!cls) return 0;
    Log("assist canvas begin");
    g_canvas = CanvasNew((void *)VA_CANVAS_CTOR, cls, WIN_W, WIN_H);
    if (!Readable(g_canvas, 0x2C))
    {
        g_canvas = NULL;
        g_canvasFailed = 1;
        Log("assist canvas alloc failed");
        return 0;
    }
    {
        void *bmp = *(void **)((char *)g_canvas + 4);
        if (!Readable(bmp, 0x30))
        {
            g_canvas = NULL;
            g_canvasFailed = 1;
            Log("assist canvas bitmap missing");
            return 0;
        }
        if (!PrepareCanvas32(g_canvas, WIN_H))
        {
            Log("assist canvas texture failed");
            g_canvas = NULL;
            g_canvasFailed = 1;
            return 0;
        }
    }
    {
        char line[72];
        sprintf(line, "assist canvas created pitch %d", *(int *)((char *)g_canvas + 0x0C));
        Log(line);
    }
    return 1;
}

static int CopySurfaceToCanvas(void)
{
    void *bmp;
    int y;
    int pitch;
    unsigned char *row0;
    unsigned char *row1;
    if (!g_canvas || !g_bits) return 0;
    bmp = *(void **)((char *)g_canvas + 4);
    if (!Readable(bmp, 0x30)) return 0;
    row0 = (unsigned char *)ScanLine(bmp, 0);
    row1 = (unsigned char *)ScanLine(bmp, 1);
    if (!row0 || !row1) return 0;
    pitch = (int)(row1 - row0);
    if (pitch < 0) pitch = -pitch;
    if (pitch < WIN_W * 4)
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
    for (y = 0; y < WIN_H; y++)
    {
        unsigned char *dst = (unsigned char *)ScanLine(bmp, y);
        unsigned char *src = (unsigned char *)g_bits + y * g_pitch;
        int x;
        if (!dst) return 0;
        if (pitch >= WIN_W * 4)
            memcpy(dst, src, (size_t)WIN_W * 4);
        else if (pitch >= WIN_W * 2)
        {
            for (x = 0; x < WIN_W; x++)
            {
                unsigned b = src[x * 4 + 0];
                unsigned g = src[x * 4 + 1];
                unsigned r = src[x * 4 + 2];
                unsigned short px = (unsigned short)(((r >> 3) << 11) | ((g >> 2) << 5) | (b >> 3));
                dst[x * 2] = (unsigned char)(px & 0xFF);
                dst[x * 2 + 1] = (unsigned char)(px >> 8);
            }
        }
        else return 0;
    }
    *((unsigned char *)g_canvas + 0x24) = 1;
    return 1;
}

static void DrawCanvasOnForm(void)
{
    RECT abs;
    RECT local;
    int formW;
    int formH;
    short oldW;
    short oldH;
    float oldSx;
    float oldSy;
    /* 畫布在計時器建立。繪製期間再建紋理會在上傳時閃退。 */
    if (!g_form || !g_wantShow) return;
    if (!g_canvas || !EnsureSurface()) return;
    EnterCriticalSection(&g_lock);
    NsAssistRender(g_memDc);
    LeaveCriticalSection(&g_lock);
    if (!CopySurfaceToCanvas()) return;
    WidgetAbs(g_form, &abs);
    WidgetLocal(g_form, &local);
    formW = local.right - local.left;
    formH = local.bottom - local.top;
    if (formW < MIN_W) formW = MIN_W;
    if (formH < MIN_H) formH = MIN_H;
    *(short *)((char *)g_canvas + 0x28) = (short)abs.left;
    *(short *)((char *)g_canvas + 0x2A) = (short)abs.top;
    oldW = *(short *)((char *)g_canvas + 0x18);
    oldH = *(short *)((char *)g_canvas + 0x1A);
    oldSx = *(float *)((char *)g_canvas + 0x1C);
    oldSy = *(float *)((char *)g_canvas + 0x20);
    /* 表單放大時把顯示尺寸拉到表單大小，UV 仍只取面板內容。 */
    if (formW != WIN_W || formH != WIN_H)
    {
        *(short *)((char *)g_canvas + 0x18) = (short)formW;
        *(short *)((char *)g_canvas + 0x1A) = (short)formH;
        *(float *)((char *)g_canvas + 0x1C) = oldSx * ((float)WIN_W / (float)formW);
        *(float *)((char *)g_canvas + 0x20) = oldSy * ((float)WIN_H / (float)formH);
    }
    CanvasDraw(g_canvas);
    *(short *)((char *)g_canvas + 0x18) = oldW;
    *(short *)((char *)g_canvas + 0x1A) = oldH;
    *(float *)((char *)g_canvas + 0x1C) = oldSx;
    *(float *)((char *)g_canvas + 0x20) = oldSy;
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
    g_canvasFailed = 1;
    g_canvas = NULL;
    return EXCEPTION_EXECUTE_HANDLER;
}

static void FormPaint(void *self)
{
    CallOrigPaint(self);
    if (self != g_form) return;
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
    *outX = x * WIN_W / w;
    *outY = y * WIN_H / h;
    return 1;
}

static void PostMouse(UINT msg, int x, int y)
{
    if (!g_overlay) return;
    PostMessage(g_overlay, msg, (msg == WM_MOUSEMOVE) ? 0 : MK_LBUTTON, MAKELPARAM(x, y));
}

static void FormMouse(void *self, UINT msg, int x, int y)
{
    int cx;
    int cy;
    RECT local;
    if (!MapMouse(self, x, y, &cx, &cy)) return;
    WidgetLocal(self, &local);
    if (msg == WM_LBUTTONDOWN)
    {
        /* 標題列拖曳由表單自己處理；這裡只把內容點擊交給原本面板邏輯。 */
        if (cy >= 32 || Hit(CloseRect(), cx, cy))
            PostMouse(WM_LBUTTONDOWN, cx, cy);
        else if (!Hit(GearPickRectNative(), cx, cy) && !Hit(BagPickRectNative(), cx, cy))
        {
            g_drag = 1;
            g_dragDx = x;
            g_dragDy = y;
        }
        else
            PostMouse(WM_LBUTTONDOWN, cx, cy);
        DelphiSelf((void *)VA_BRING_FRONT, self);
        return;
    }
    if (msg == WM_MOUSEMOVE)
    {
        if (g_drag)
        {
            int left = local.left + (x - g_dragDx);
            int top = local.top + (y - g_dragDy);
            int w = local.right - local.left;
            int h = local.bottom - local.top;
            SetBounds(self, left, top, left + w, top + h);
            return;
        }
        PostMouse(WM_MOUSEMOVE, cx, cy);
        return;
    }
    if (msg == WM_LBUTTONUP)
    {
        if (g_drag)
        {
            RECT abs;
            g_drag = 0;
            WidgetAbs(self, &abs);
            if (g_game)
            {
                RECT game;
                GetWindowRect(g_game, &game);
                g_offX = abs.left;
                g_offY = abs.top;
                SaveOffset();
            }
        }
        PostMouse(WM_LBUTTONUP, cx, cy);
        if ((local.right - local.left) < MIN_W || (local.bottom - local.top) < MIN_H)
        {
            int w = local.right - local.left;
            int h = local.bottom - local.top;
            if (w < MIN_W) w = MIN_W;
            if (h < MIN_H) h = MIN_H;
            SetBounds(self, local.left, local.top, local.left + w, local.top + h);
        }
    }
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
    CallOrigMouse(g_oldDown, self, buttons, x, y);
    if (self == g_form && g_wantShow) FormMouse(self, WM_LBUTTONDOWN, x, y);
}

static void MouseMoveCore(void *self, int buttons, int x, int y)
{
    CallOrigMouse(g_oldMove, self, buttons, x, y);
    if (self == g_form && g_wantShow) FormMouse(self, WM_MOUSEMOVE, x, y);
}

static void MouseUpCore(void *self, int buttons, int x, int y)
{
    CallOrigMouse(g_oldUp, self, buttons, x, y);
    if (self == g_form && g_wantShow) FormMouse(self, WM_LBUTTONUP, x, y);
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
    void *parent;
    RECT parentAbs;
    int left;
    int top;
    if (g_form && Readable(g_form, 0x20)) return 1;
    bottom = BottomUi();
    if (!bottom) return 0;
    owner = WidgetParent(bottom);
    if (!owner || !Readable((void *)VA_FORM_CLASS, 4)) return 0;
    cls = *(void **)VA_FORM_CLASS;
    if (!cls) return 0;
    g_form = DelphiNew((void *)VA_FORM_CTOR, cls, owner);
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
    parent = owner;
    WidgetAbs(parent, &parentAbs);
    left = g_hasOffset ? g_offX : 160;
    top = g_hasOffset ? g_offY : 90;
    if (left < 0) left = 0;
    if (top < 0) top = 0;
    SetBounds(g_form, left, top, left + WIN_W, top + WIN_H);
    DelphiSelfEdx((void *)VA_FORM_DRAG, g_form, 1);
    *((unsigned char *)g_form + 0xB6) = 8;
    *((unsigned char *)g_form + 0xC8) = 0xFF;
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

void NsNativeWinTick(void)
{
    NsServerTipHide();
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
            EnsureCanvas();
        }
        __except (DrawFaultFilter(GetExceptionInformation()))
        {
        }
    }
    if (g_wantShow)
    {
        if (!*((unsigned char *)g_form + 0x18))
            DelphiSelf((void *)VA_FORM_SHOW, g_form);
        else
            DelphiSelf((void *)VA_BRING_FRONT, g_form);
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
    cx = (pt.x - abs.left) * WIN_W / w;
    cy = (pt.y - abs.top) * WIN_H / h;
    PostMessage(g_overlay, WM_NSWHEEL, (WPARAM)cx, (LPARAM)delta);
    (void)cy;
}
