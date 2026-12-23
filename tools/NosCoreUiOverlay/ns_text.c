#include "ns_plugin.h"

typedef BOOL (WINAPI *TextOutWFn)(HDC, int, int, LPCWSTR, int);
typedef BOOL (WINAPI *ExtTextOutWFn)(HDC, int, int, UINT, const RECT *, LPCWSTR, UINT, const INT *);
typedef int (WINAPI *DrawTextWFn)(HDC, LPCWSTR, int, LPRECT, UINT);
typedef BOOL (WINAPI *TextOutAFn)(HDC, int, int, LPCSTR, int);
typedef BOOL (WINAPI *ExtTextOutAFn)(HDC, int, int, UINT, const RECT *, LPCSTR, UINT, const INT *);

static TextOutWFn g_textOutW;
static ExtTextOutWFn g_extTextOutW;
static DrawTextWFn g_drawTextW;
static TextOutAFn g_textOutA;
static ExtTextOutAFn g_extTextOutA;

static BYTE g_textOutWStolen[16];
static BYTE g_extTextOutWStolen[16];
static BYTE g_drawTextWStolen[16];
static BYTE g_textOutAStolen[16];
static BYTE g_extTextOutAStolen[16];
static void *g_textOutWTramp;
static void *g_extTextOutWTramp;
static void *g_drawTextWTramp;
static void *g_textOutATramp;
static void *g_extTextOutATramp;

static int HookFn(void *target, void *detour, BYTE *stolen, void **trampOut)
{
    DWORD old;
    BYTE *tramp;
    BYTE *src = (BYTE *)target;
    DWORD rel;
    int steal = 5;
    if (!target || !VirtualProtect(target, 16, PAGE_EXECUTE_READWRITE, &old)) return 0;
    /* gdi32!TextOutW is a 6-byte jmp [imm32]. Copying 5 bytes splits that instruction and breaks login drawing. */
    if (src[0] == 0xFF && src[1] == 0x25) steal = 6;
    else if (src[0] != 0xE9 && !(src[0] == 0x8B && src[1] == 0xFF))
    {
        VirtualProtect(target, 16, old, &old);
        return 0;
    }
    memcpy(stolen, src, (size_t)steal);
    tramp = (BYTE *)VirtualAlloc(NULL, 32, MEM_COMMIT | MEM_RESERVE, PAGE_EXECUTE_READWRITE);
    if (!tramp)
    {
        VirtualProtect(target, 16, old, &old);
        return 0;
    }
    if (stolen[0] == 0xE9)
    {
        DWORD oldDest = (DWORD)(src + 5 + *(DWORD *)(stolen + 1));
        tramp[0] = 0xE9;
        rel = oldDest - (DWORD)(tramp + 5);
        memcpy(tramp + 1, &rel, 4);
    }
    else if (stolen[0] == 0xFF && stolen[1] == 0x25)
    {
        /* FF 25 uses an absolute pointer, so the copied jump stays valid from the trampoline. */
        memcpy(tramp, stolen, 6);
    }
    else
    {
        memcpy(tramp, stolen, 5);
        tramp[5] = 0xE9;
        rel = (DWORD)(src + 5 - (tramp + 10));
        memcpy(tramp + 6, &rel, 4);
    }
    src[0] = 0xE9;
    rel = (DWORD)((BYTE *)detour - (src + 5));
    memcpy(src + 1, &rel, 4);
    if (steal == 6) src[5] = 0x90;
    VirtualProtect(target, 16, old, &old);
    FlushInstructionCache(GetCurrentProcess(), target, 16);
    *trampOut = tramp;
    return 1;
}

static int HideServerTipW(LPCWSTR text, int count)
{
    wchar_t buf[96];
    int n = count;
    int i;
    int hasServer = 0;
    int hasVisible = 0;
    if (!text) return 0;
    if (n < 0) n = (int)wcslen(text);
    if (n <= 0 || n >= 96) return 0;
    memcpy(buf, text, (size_t)n * sizeof(wchar_t));
    buf[n] = 0;
    for (i = 0; buf[i]; i++)
    {
        if (wcsncmp(buf + i, L"Server", 6) == 0) hasServer = 1;
        if (wcsncmp(buf + i, L"Visible", 7) == 0) hasVisible = 1;
    }
    /* Native channel tip beside the corner buttons. Keep the buttons themselves. */
    return hasServer && hasVisible;
}

static int HideServerTipA(LPCSTR text, int count)
{
    char buf[96];
    int n = count;
    if (!text) return 0;
    if (n < 0) n = (int)strlen(text);
    if (n <= 0 || n >= 96) return 0;
    memcpy(buf, text, (size_t)n);
    buf[n] = 0;
    return strstr(buf, "Server") && strstr(buf, "Visible");
}

static BOOL WINAPI HookTextOutW(HDC dc, int x, int y, LPCWSTR text, int count)
{
    if (HideServerTipW(text, count)) return TRUE;
    return g_textOutW(dc, x, y, text, count);
}

static BOOL WINAPI HookExtTextOutW(HDC dc, int x, int y, UINT opt, const RECT *rc, LPCWSTR text, UINT count, const INT *dx)
{
    if (HideServerTipW(text, (int)count)) return TRUE;
    return g_extTextOutW(dc, x, y, opt, rc, text, count, dx);
}

static int WINAPI HookDrawTextW(HDC dc, LPCWSTR text, int count, LPRECT rc, UINT format)
{
    if (HideServerTipW(text, count)) return 0;
    return g_drawTextW(dc, text, count, rc, format);
}

static BOOL WINAPI HookTextOutA(HDC dc, int x, int y, LPCSTR text, int count)
{
    if (HideServerTipA(text, count)) return TRUE;
    return g_textOutA(dc, x, y, text, count);
}

static BOOL WINAPI HookExtTextOutA(HDC dc, int x, int y, UINT opt, const RECT *rc, LPCSTR text, UINT count, const INT *dx)
{
    if (HideServerTipA(text, (int)count)) return TRUE;
    return g_extTextOutA(dc, x, y, opt, rc, text, count, dx);
}

void NsTextHookInstall(void)
{
    HMODULE gdi = GetModuleHandleA("gdi32.dll");
    HMODULE user = GetModuleHandleA("user32.dll");
    int ok = 0;
    if (!gdi) gdi = LoadLibraryA("gdi32.dll");
    if (!user) user = LoadLibraryA("user32.dll");
    if (gdi && HookFn(GetProcAddress(gdi, "TextOutW"), (void *)HookTextOutW, g_textOutWStolen, &g_textOutWTramp))
    {
        g_textOutW = (TextOutWFn)g_textOutWTramp;
        ok++;
    }
    if (gdi && HookFn(GetProcAddress(gdi, "ExtTextOutW"), (void *)HookExtTextOutW, g_extTextOutWStolen, &g_extTextOutWTramp))
    {
        g_extTextOutW = (ExtTextOutWFn)g_extTextOutWTramp;
        ok++;
    }
    if (gdi && HookFn(GetProcAddress(gdi, "TextOutA"), (void *)HookTextOutA, g_textOutAStolen, &g_textOutATramp))
    {
        g_textOutA = (TextOutAFn)g_textOutATramp;
        ok++;
    }
    if (gdi && HookFn(GetProcAddress(gdi, "ExtTextOutA"), (void *)HookExtTextOutA, g_extTextOutAStolen, &g_extTextOutATramp))
    {
        g_extTextOutA = (ExtTextOutAFn)g_extTextOutATramp;
        ok++;
    }
    if (user && HookFn(GetProcAddress(user, "DrawTextW"), (void *)HookDrawTextW, g_drawTextWStolen, &g_drawTextWTramp))
    {
        g_drawTextW = (DrawTextWFn)g_drawTextWTramp;
        ok++;
    }
    {
        char line[64];
        sprintf(line, "server tip hook ready %d", ok);
        Log(ok ? line : "server tip hook failed");
    }
    /* 原生 Server Visible 不是 GDI 文字，另外攔提示控件的顯示。 */
    NsServerTipHook();
}
