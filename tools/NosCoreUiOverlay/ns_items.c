#include "ns_plugin.h"

#define MAX_VNUM 40000
#define BAG_SLOTS 256
#define ICON_CACHE 48

static char *g_nameByKey;
static int g_nameKeys;
static char *g_nameBlob;
static int g_itemIcon[MAX_VNUM];
static int g_itemNameAt[MAX_VNUM];
static int g_bagVnum[BAG_SLOTS];
static int g_bagUpgrade[BAG_SLOTS];
static int g_loaded;

typedef struct IconCache
{
    int icon;
    HBITMAP bmp;
} IconCache;

static IconCache g_icons[ICON_CACHE];
static int g_iconCount;

static void DataPath(char *out, int cap, const char *leaf)
{
    char dir[MAX_PATH];
    char *slash;
    strncpy(dir, g_logPath, MAX_PATH - 1);
    dir[MAX_PATH - 1] = 0;
    slash = strrchr(dir, '\\');
    if (slash) *slash = 0;
    sprintf(out, "%s\\noscore_ui_data\\%s", dir, leaf);
    (void)cap;
}

static int KeyIndex(const char *key)
{
    int i;
    if (!key || strncmp(key, "zts", 3) != 0) return -1;
    i = atoi(key + 3);
    if (i <= 0 || i >= 100000) return -1;
    if (g_nameKeys && i >= g_nameKeys) return -1;
    return i;
}

static void LoadNames(void)
{
    char path[MAX_PATH];
    FILE *f;
    char line[512];
    int maxKey = 0;
    int blob = 0;
    DataPath(path, sizeof(path), "lang\\_code_uk_Item.txt");
    f = fopen(path, "rb");
    if (!f)
    {
        Log("item names missing");
        return;
    }
    while (fgets(line, sizeof(line), f))
    {
        char *tab = strchr(line, '\t');
        int key;
        if (!tab) continue;
        *tab = 0;
        key = KeyIndex(line);
        if (key > maxKey) maxKey = key;
        blob += (int)strlen(tab + 1) + 1;
    }
    g_nameKeys = maxKey + 1;
    g_nameByKey = (char *)calloc((size_t)g_nameKeys, sizeof(char *));
    /* Store offsets in the pointer slots until the blob is filled. */
    g_nameBlob = (char *)malloc((size_t)blob + 1);
    if (!g_nameByKey || !g_nameBlob)
    {
        fclose(f);
        Log("item names alloc failed");
        return;
    }
    rewind(f);
    blob = 0;
    while (fgets(line, sizeof(line), f))
    {
        char *tab = strchr(line, '\t');
        char *text;
        int key;
        int n;
        if (!tab) continue;
        *tab = 0;
        key = KeyIndex(line);
        if (key < 0) continue;
        text = tab + 1;
        n = (int)strlen(text);
        while (n > 0 && (text[n - 1] == '\n' || text[n - 1] == '\r')) text[--n] = 0;
        memcpy(g_nameBlob + blob, text, (size_t)n + 1);
        ((int *)g_nameByKey)[key] = blob + 1;
        blob += n + 1;
    }
    fclose(f);
}

static const char *NameForKey(int key)
{
    int at;
    if (!g_nameByKey || !g_nameBlob || key <= 0 || key >= g_nameKeys) return NULL;
    at = ((int *)g_nameByKey)[key];
    if (at <= 0) return NULL;
    return g_nameBlob + at - 1;
}

static void LoadItems(void)
{
    char path[MAX_PATH];
    FILE *f;
    char line[512];
    int vnum = -1;
    int key = -1;
    DataPath(path, sizeof(path), "gtd\\Item.dat");
    f = fopen(path, "rb");
    if (!f)
    {
        Log("Item.dat missing");
        return;
    }
    memset(g_itemIcon, 0xFF, sizeof(g_itemIcon));
    memset(g_itemNameAt, 0, sizeof(g_itemNameAt));
    while (fgets(line, sizeof(line), f))
    {
        char *p = line;
        while (*p == '\t' || *p == ' ') p++;
        if (strncmp(p, "VNUM", 4) == 0)
        {
            char *a = strchr(p, '\t');
            vnum = a ? atoi(a + 1) : -1;
            key = -1;
        }
        else if (vnum > 0 && vnum < MAX_VNUM && strncmp(p, "NAME", 4) == 0)
        {
            char *a = strchr(p, '\t');
            if (a) key = KeyIndex(a + 1);
            if (key > 0) g_itemNameAt[vnum] = key;
        }
        else if (vnum > 0 && vnum < MAX_VNUM && strncmp(p, "INDEX", 5) == 0)
        {
            /* INDEX fields: type, subtype, pocket, class, icon, flags. */
            int field = 0;
            char *cur = p;
            while (*cur && field < 6)
            {
                char *tab = strchr(cur, '\t');
                if (!tab) break;
                cur = tab + 1;
                field++;
            }
            if (field >= 6) g_itemIcon[vnum] = atoi(cur);
            if (key > 0) g_itemNameAt[vnum] = key;
        }
    }
    fclose(f);
}

void NsItemsLoad(void)
{
    int i;
    if (g_loaded) return;
    g_loaded = 1;
    for (i = 0; i < BAG_SLOTS; i++) g_bagVnum[i] = 0;
    LoadNames();
    LoadItems();
    Log(g_nameBlob ? "item table loaded" : "item table missing");
}

const char *NsItemName(int vnum)
{
    int key;
    if (vnum <= 0 || vnum >= MAX_VNUM) return NULL;
    key = g_itemNameAt[vnum];
    return NameForKey(key);
}

int NsBagVnum(int slot)
{
    if (slot < 0 || slot >= BAG_SLOTS) return 0;
    return g_bagVnum[slot];
}

int NsBagUpgrade(int slot)
{
    if (slot < 0 || slot >= BAG_SLOTS) return 0;
    return g_bagUpgrade[slot];
}

static void RememberItem(int slot, int vnum, int upgrade)
{
    if (slot < 0 || slot >= BAG_SLOTS) return;
    if (vnum <= 0)
    {
        g_bagVnum[slot] = 0;
        g_bagUpgrade[slot] = 0;
        return;
    }
    g_bagVnum[slot] = vnum;
    g_bagUpgrade[slot] = upgrade > 0 ? upgrade : 0;
}

void NsItemsObserve(const char *packet)
{
    char buf[12288];
    char *ctx = NULL;
    char *tok;
    int pocket;
    if (!packet) return;
    strncpy(buf, packet, sizeof(buf) - 1);
    buf[sizeof(buf) - 1] = 0;
    tok = strtok_s(buf, " ", &ctx);
    if (!tok) return;
    tok = strtok_s(NULL, " ", &ctx);
    if (!tok) return;
    pocket = atoi(tok);
    if (pocket != 0) return;
    /* Equipment ivn may carry one spacer token before the dotted item. */
    tok = strtok_s(NULL, " ", &ctx);
    if (tok && !strchr(tok, '.')) tok = strtok_s(NULL, " ", &ctx);
    while (tok)
    {
        int slot = -1, vnum = 0, rare = 0, upgrade = 0;
        if (sscanf(tok, "%d.%d.%d.%d", &slot, &vnum, &rare, &upgrade) >= 2)
            RememberItem(slot, vnum, upgrade);
        tok = strtok_s(NULL, " ", &ctx);
    }
}

static HBITMAP LoadIconBitmap(int icon)
{
    char path[MAX_PATH];
    char leaf[64];
    FILE *f;
    unsigned char *raw;
    long size;
    BITMAPINFO info;
    void *bits = NULL;
    HBITMAP bmp;
    HDC dc;
    int x, y;
    sprintf(leaf, "nsip\\%d.bin", icon);
    DataPath(path, sizeof(path), leaf);
    f = fopen(path, "rb");
    if (!f) return NULL;
    fseek(f, 0, SEEK_END);
    size = ftell(f);
    fseek(f, 0, SEEK_SET);
    if (size < 13 + 32 * 32 * 2)
    {
        fclose(f);
        return NULL;
    }
    raw = (unsigned char *)malloc((size_t)size);
    if (!raw || fread(raw, 1, (size_t)size, f) != (size_t)size)
    {
        free(raw);
        fclose(f);
        return NULL;
    }
    fclose(f);
    memset(&info, 0, sizeof(info));
    info.bmiHeader.biSize = sizeof(BITMAPINFOHEADER);
    info.bmiHeader.biWidth = 32;
    info.bmiHeader.biHeight = -32;
    info.bmiHeader.biPlanes = 1;
    info.bmiHeader.biBitCount = 32;
    info.bmiHeader.biCompression = BI_RGB;
    dc = GetDC(NULL);
    bmp = CreateDIBSection(dc, &info, DIB_RGB_COLORS, &bits, NULL, 0);
    ReleaseDC(NULL, dc);
    if (!bmp || !bits)
    {
        free(raw);
        return NULL;
    }
    for (y = 0; y < 32; y++)
    {
        for (x = 0; x < 32; x++)
        {
            unsigned char *px = raw + 13 + (y * 32 + x) * 2;
            unsigned short word = (unsigned short)(px[0] | (px[1] << 8));
            int a = ((word >> 12) & 0xF) * 17;
            int r = ((word >> 8) & 0xF) * 17;
            int g = ((word >> 4) & 0xF) * 17;
            int b = (word & 0xF) * 17;
            unsigned char *dst = (unsigned char *)bits + (y * 32 + x) * 4;
            dst[0] = (unsigned char)((b * a) / 255);
            dst[1] = (unsigned char)((g * a) / 255);
            dst[2] = (unsigned char)((r * a) / 255);
            dst[3] = (unsigned char)a;
        }
    }
    free(raw);
    return bmp;
}

static HBITMAP IconBitmap(int icon)
{
    int i;
    HBITMAP bmp;
    if (icon < 0) return NULL;
    for (i = 0; i < g_iconCount; i++)
        if (g_icons[i].icon == icon) return g_icons[i].bmp;
    bmp = LoadIconBitmap(icon);
    if (!bmp) return NULL;
    if (g_iconCount < ICON_CACHE)
    {
        g_icons[g_iconCount].icon = icon;
        g_icons[g_iconCount].bmp = bmp;
        g_iconCount++;
    }
    return bmp;
}

void NsDrawItemIcon(HDC dc, int vnum, int x, int y, int size)
{
    int icon;
    HBITMAP bmp;
    HDC mem;
    HGDIOBJ old;
    BLENDFUNCTION blend;
    if (vnum <= 0 || vnum >= MAX_VNUM) return;
    icon = g_itemIcon[vnum];
    bmp = IconBitmap(icon);
    if (!bmp) return;
    mem = CreateCompatibleDC(dc);
    if (!mem) return;
    old = SelectObject(mem, bmp);
    blend.BlendOp = AC_SRC_OVER;
    blend.BlendFlags = 0;
    blend.SourceConstantAlpha = 255;
    blend.AlphaFormat = AC_SRC_ALPHA;
    AlphaBlend(dc, x, y, size, size, mem, 0, 0, 32, 32, blend);
    SelectObject(mem, old);
    DeleteDC(mem);
}
