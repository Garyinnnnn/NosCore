#include "ns_plugin.h"

#define MAX_VNUM 40000
#define BAG_SLOTS 256
#define ICON_CACHE 48

static char *g_nameByKey;
static int g_nameKeys;
static char *g_nameBlob;
/* 物品表改放到堆積。靜態 .data 會把 DLL 映像撐到數 MB，掛鉤裝好前客戶端可能已送出世界服握手包。 */
static int *g_itemIcon;
static int *g_itemNameAt;
static int *g_itemType;
static int *g_itemHeroic;
static int *g_itemLevel;
static int *g_itemClass;
static int *g_itemPrice;
static int *g_itemData;
static int *g_itemBuff;
static int *g_itemBuffCount;
static int g_bagVnum[BAG_SLOTS];
static int g_bagUpgrade[BAG_SLOTS];
static int g_bagRare[BAG_SLOTS];
static int g_shellCount[BAG_SLOTS];
static int g_shellLevel[BAG_SLOTS][8];
static int g_shellType[BAG_SLOTS][8];
static int g_shellValue[BAG_SLOTS][8];
static int g_inspectSlot = -1;
static int g_loaded;
static int g_infoSlot = -1;
static int g_infoVnum;
static int g_infoRare;
static int g_infoUpgrade;
static int g_infoLevel;
static int g_infoArmor;
static int g_infoShellRarity;
static int g_infoStat[5];

typedef struct IconCache
{
    int icon;
    int width;
    int height;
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
    char line[1024];
    int vnum = -1;
    int key = -1;
    DataPath(path, sizeof(path), "gtd\\Item.dat");
    f = fopen(path, "rb");
    if (!f)
    {
        Log("Item.dat missing");
        return;
    }
    if (!g_itemIcon || !g_itemNameAt || !g_itemType || !g_itemHeroic || !g_itemLevel
        || !g_itemClass || !g_itemPrice || !g_itemData || !g_itemBuff || !g_itemBuffCount)
    {
        Log("item table alloc missing");
        fclose(f);
        return;
    }
    memset(g_itemIcon, 0xFF, sizeof(int) * MAX_VNUM);
    memset(g_itemNameAt, 0, sizeof(int) * MAX_VNUM);
    memset(g_itemType, 0xFF, sizeof(int) * MAX_VNUM);
    memset(g_itemHeroic, 0, sizeof(int) * MAX_VNUM);
    memset(g_itemLevel, 0, sizeof(int) * MAX_VNUM);
    memset(g_itemClass, 0, sizeof(int) * MAX_VNUM);
    memset(g_itemPrice, 0, sizeof(int) * MAX_VNUM);
    memset(g_itemData, 0, sizeof(int) * MAX_VNUM * 5);
    memset(g_itemBuff, 0, sizeof(int) * MAX_VNUM * 25);
    memset(g_itemBuffCount, 0, sizeof(int) * MAX_VNUM);
    while (fgets(line, sizeof(line), f))
    {
        char *p = line;
        while (*p == '\t' || *p == ' ') p++;
        if (strncmp(p, "VNUM", 4) == 0)
        {
            char *a = strchr(p, '\t');
            char *b;
            vnum = a ? atoi(a + 1) : -1;
            key = -1;
            if (vnum > 0 && vnum < MAX_VNUM && a)
            {
                b = strchr(a + 1, '\t');
                if (b) g_itemPrice[vnum] = atoi(b + 1);
            }
        }
        else if (vnum > 0 && vnum < MAX_VNUM && strncmp(p, "NAME", 4) == 0)
        {
            char *a = strchr(p, '\t');
            if (a) key = KeyIndex(a + 1);
            if (key > 0) g_itemNameAt[vnum] = key;
        }
        else if (vnum > 0 && vnum < MAX_VNUM && strncmp(p, "INDEX", 5) == 0)
        {
            /* INDEX：口袋、類別、部位、裝備類型、圖示。類別 0 武器、1 防具。 */
            char *fields[8];
            int n = 0;
            char *cur = p;
            while (n < 8)
            {
                char *tab = strchr(cur, '\t');
                if (!tab) break;
                cur = tab + 1;
                fields[n++] = cur;
            }
            if (n >= 2) g_itemType[vnum] = atoi(fields[1]);
            if (n >= 5) g_itemIcon[vnum] = atoi(fields[4]);
            if (key > 0) g_itemNameAt[vnum] = key;
        }
        else if (vnum > 0 && vnum < MAX_VNUM && strncmp(p, "TYPE", 4) == 0)
        {
            char *a = strchr(p, '\t');
            char *b = a ? strchr(a + 1, '\t') : NULL;
            if (b) g_itemClass[vnum] = atoi(b + 1);
        }
        else if (vnum > 0 && vnum < MAX_VNUM && strncmp(p, "FLAG", 4) == 0)
        {
            /* FLAG 第 22 欄是英雄裝備，情報窗會改顯示必要 AwLevel。 */
            char *cur = p;
            int field = 0;
            while (field < 21)
            {
                char *tab = strchr(cur, '\t');
                if (!tab) break;
                cur = tab + 1;
                field++;
            }
            if (field >= 21) g_itemHeroic[vnum] = atoi(cur) == 1;
        }
        else if (vnum > 0 && vnum < MAX_VNUM && strncmp(p, "DATA", 4) == 0)
        {
            char *cur = p;
            int field = 0;
            while (field < 6)
            {
                char *tab = strchr(cur, '\t');
                if (!tab) break;
                cur = tab + 1;
                if (field == 0) g_itemLevel[vnum] = atoi(cur);
                else g_itemData[vnum * 5 + field - 1] = atoi(cur);
                field++;
            }
        }
        else if (vnum > 0 && vnum < MAX_VNUM && strncmp(p, "BUFF", 4) == 0)
        {
            char *cur = p;
            int field = 0;
            int values[25];
            int i;
            memset(values, 0, sizeof(values));
            while (field < 25)
            {
                char *tab = strchr(cur, '\t');
                if (!tab) break;
                cur = tab + 1;
                values[field++] = atoi(cur);
            }
            g_itemBuffCount[vnum] = 0;
            for (i = 0; i < 5; i++)
            {
                int type = values[i * 5];
                if (type == 0 || type == 255) continue;
                memcpy(g_itemBuff + (vnum * 25 + g_itemBuffCount[vnum] * 5), values + i * 5, sizeof(int) * 5);
                g_itemBuffCount[vnum]++;
            }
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
    g_itemIcon = (int *)calloc((size_t)MAX_VNUM, sizeof(int));
    g_itemNameAt = (int *)calloc((size_t)MAX_VNUM, sizeof(int));
    g_itemType = (int *)calloc((size_t)MAX_VNUM, sizeof(int));
    g_itemHeroic = (int *)calloc((size_t)MAX_VNUM, sizeof(int));
    g_itemLevel = (int *)calloc((size_t)MAX_VNUM, sizeof(int));
    g_itemClass = (int *)calloc((size_t)MAX_VNUM, sizeof(int));
    g_itemPrice = (int *)calloc((size_t)MAX_VNUM, sizeof(int));
    g_itemData = (int *)calloc((size_t)MAX_VNUM * 5, sizeof(int));
    g_itemBuff = (int *)calloc((size_t)MAX_VNUM * 25, sizeof(int));
    g_itemBuffCount = (int *)calloc((size_t)MAX_VNUM, sizeof(int));
    LoadNames();
    LoadItems();
    Log(g_nameBlob ? "item table loaded" : "item table missing");
}

const char *NsItemName(int vnum)
{
    int key;
    if (!g_itemNameAt || vnum <= 0 || vnum >= MAX_VNUM) return NULL;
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

int NsBagRare(int slot)
{
    if (slot < 0 || slot >= BAG_SLOTS) return 0;
    return g_bagRare[slot];
}

int NsItemType(int vnum)
{
    if (!g_itemType || vnum <= 0 || vnum >= MAX_VNUM) return -1;
    return g_itemType[vnum];
}

int NsItemHeroic(int vnum)
{
    if (!g_itemHeroic || vnum <= 0 || vnum >= MAX_VNUM) return 0;
    return g_itemHeroic[vnum];
}

int NsItemNeedLevel(int vnum)
{
    if (!g_itemLevel || vnum <= 0 || vnum >= MAX_VNUM) return 0;
    return g_itemLevel[vnum];
}

int NsItemClass(int vnum)
{
    if (!g_itemClass || vnum <= 0 || vnum >= MAX_VNUM) return 0;
    return g_itemClass[vnum];
}

int NsItemPrice(int vnum)
{
    if (!g_itemPrice || vnum <= 0 || vnum >= MAX_VNUM) return 0;
    return g_itemPrice[vnum];
}

void NsItemWeaponBase(int vnum, int *dmgMin, int *dmgMax, int *hit, int *critChance, int *critDamage)
{
    if (dmgMin) *dmgMin = 0;
    if (dmgMax) *dmgMax = 0;
    if (hit) *hit = 0;
    if (critChance) *critChance = 0;
    if (critDamage) *critDamage = 0;
    if (!g_itemData || vnum <= 0 || vnum >= MAX_VNUM) return;
    if (dmgMin) *dmgMin = g_itemData[vnum * 5 + 0];
    if (dmgMax) *dmgMax = g_itemData[vnum * 5 + 1];
    if (hit) *hit = g_itemData[vnum * 5 + 2];
    if (critChance) *critChance = g_itemData[vnum * 5 + 3];
    if (critDamage) *critDamage = g_itemData[vnum * 5 + 4];
}

void NsItemArmorBase(int vnum, int *closeDef, int *distDef, int *magicDef, int *dodge)
{
    if (closeDef) *closeDef = 0;
    if (distDef) *distDef = 0;
    if (magicDef) *magicDef = 0;
    if (dodge) *dodge = 0;
    if (!g_itemData || vnum <= 0 || vnum >= MAX_VNUM) return;
    if (closeDef) *closeDef = g_itemData[vnum * 5 + 0];
    if (distDef) *distDef = g_itemData[vnum * 5 + 1];
    if (magicDef) *magicDef = g_itemData[vnum * 5 + 2];
    if (dodge) *dodge = g_itemData[vnum * 5 + 3];
}

int NsItemBuffCount(int vnum)
{
    if (!g_itemBuffCount || vnum <= 0 || vnum >= MAX_VNUM) return 0;
    return g_itemBuffCount[vnum];
}

int NsItemBuffField(int vnum, int index, int field)
{
    if (!g_itemBuff || !g_itemBuffCount || vnum <= 0 || vnum >= MAX_VNUM || index < 0 || index >= g_itemBuffCount[vnum]) return 0;
    if (field < 0 || field > 4) return 0;
    return g_itemBuff[vnum * 25 + index * 5 + field];
}

int NsGearInfoReady(int slot)
{
    return slot >= 0 && slot == g_infoSlot && g_infoVnum > 0 && g_infoVnum == g_bagVnum[slot];
}

void NsGearInfoForget(void)
{
    /* 結果回來後丟掉舊 e_info，避免稀有度沒變時右方仍顯示上一輪的盾效等級與加成。 */
    g_infoSlot = -1;
    g_infoVnum = 0;
}

void NsGearInfoStats(int slot, int *rare, int *upgrade, int *level, int *shellRarity,
    int *a, int *b, int *c, int *d, int *e)
{
    if (!NsGearInfoReady(slot)) return;
    if (rare) *rare = g_infoRare;
    if (upgrade) *upgrade = g_infoUpgrade;
    if (level) *level = g_infoLevel;
    if (shellRarity) *shellRarity = g_infoShellRarity;
    if (a) *a = g_infoStat[0];
    if (b) *b = g_infoStat[1];
    if (c) *c = g_infoStat[2];
    if (d) *d = g_infoStat[3];
    if (e) *e = g_infoStat[4];
}

static void ClearShells(int slot)
{
    if (slot < 0 || slot >= BAG_SLOTS) return;
    g_shellCount[slot] = 0;
    memset(g_shellLevel[slot], 0, sizeof(g_shellLevel[slot]));
    memset(g_shellType[slot], 0, sizeof(g_shellType[slot]));
    memset(g_shellValue[slot], 0, sizeof(g_shellValue[slot]));
}

static void RememberItem(int slot, int vnum, int rare, int upgrade)
{
    if (slot < 0 || slot >= BAG_SLOTS) return;
    if (vnum <= 0)
    {
        g_bagVnum[slot] = 0;
        g_bagUpgrade[slot] = 0;
        g_bagRare[slot] = 0;
        ClearShells(slot);
        return;
    }
    /* 同格換成另一件時清掉舊盾效，避免清單沿用上一件的摘要。 */
    if (g_bagVnum[slot] != vnum) ClearShells(slot);
    g_bagVnum[slot] = vnum;
    g_bagRare[slot] = rare;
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
    if (tok && !strchr(tok, '.') && ctx && strchr(ctx, '.'))
        tok = strtok_s(NULL, " ", &ctx);
    while (tok)
    {
        int slot = -1, vnum = 0, rare = 0, upgrade = 0;
        int parsed = sscanf(tok, "%d.%d.%d.%d", &slot, &vnum, &rare, &upgrade);
        if (parsed >= 2) RememberItem(slot, vnum, rare, upgrade);
        else if (sscanf(tok, "%d", &slot) == 1) RememberItem(slot, 0, 0, 0);
        tok = strtok_s(NULL, " ", &ctx);
    }
    NsGearCheckStale();
    if (g_overlay) PostMessage(g_overlay, WM_NSGEAR, 0, 0);
}

void NsItemsNoteInspect(int pocketType, int slot)
{
    /* eqinfo 1 是裝備欄。e_info 只有物品編號，要靠這次檢視對回格子。 */
    if (pocketType == 1 && slot >= 0 && slot < BAG_SLOTS) g_inspectSlot = slot;
    else g_inspectSlot = -1;
}

static const char *WeaponShort(int type)
{
    static const char *names[] = {
        "", "攻擊", "攻%", "微出血", "出血", "重出血", "暈厥", "冰凍", "重暈厥",
        "植物", "動物", "魔物", "不死", "狼人", "大型", "致命率", "致命傷", "抗中斷",
        "火", "水", "光", "暗", "全屬", "MP減", "殺敵HP", "殺敵MP", "SL攻", "SL防",
        "SL屬", "SL能", "SL全", "金幣", "經驗", "職業經驗", "PVP攻", "PVP防", "PVP火",
        "PVP水", "PVP光", "PVP暗", "PVP全抗", "PVP命中", "PVP增傷", "PVP消魔",
        "PVP火抗", "PVP水抗", "PVP光抗", "PVP暗抗", "殺敵SP"
    };
    if (type < 1 || type > 48) return "盾效";
    return names[type];
}

static const char *ArmorShort(int type)
{
    static const char *names[] = {
        "", "近防", "遠防", "魔防", "全防%", "微出血抗", "出血抗", "全出血抗", "暈厥抗",
        "全暈抗", "亡者抗", "冰凍抗", "黑霧抗", "抽搐抗", "弱化抗", "休克抗", "麻痺抗",
        "負效抗", "休息HP", "自然HP", "休息MP", "自然MP", "防禦回HP", "被致命減",
        "火抗", "水抗", "光抗", "暗抗", "全抗", "面子", "生產減耗", "小遊戲", "裝備恢復",
        "PVP全防", "PVP近避", "PVP遠避", "PVP魔免", "PVP全避", "PVP魔護",
        "PVP火免", "PVP水免", "PVP光免", "PVP暗免"
    };
    if (type < 1 || type > 42) return "盾效";
    return names[type];
}

static const char *WeaponFull(int type)
{
    static const char *names[] = {
        "", "攻擊力增加", "攻擊力增加%", "攻擊時微弱出血", "攻擊時出血", "攻擊時嚴重出血",
        "攻擊時暈厥", "攻擊時冰凍", "攻擊時嚴重暈厥", "植物傷害增加", "動物傷害增加",
        "魔物傷害增加", "不死系傷害增加", "對狼人傷害增加", "大型怪物傷害增加",
        "致命打擊機率增加", "致命打擊傷害增加", "施展魔法不受中斷", "火屬性之力增加",
        "水屬性之力增加", "光屬性之力增加", "暗屬性之力增加", "全體屬性之力增加",
        "MP消耗量減少", "殺死敵方時HP恢復", "殺死敵方時MP恢復", "SL攻擊力狀態增加",
        "SL防禦力狀態增加", "SL屬性狀態增加", "SL能量狀態增加", "SL所有狀態增加",
        "黃金獲得量增加", "EXP獲得量增加", "CXP獲得量增加", "PVP時攻擊力增加",
        "PVP時對方防禦力減少", "PVP時對方火抵抗力減少", "PVP時對方水抵抗力減少",
        "PVP時對方光抵抗力減少", "PVP時對方暗抵抗力減少", "PVP時對方全體抵抗力減少",
        "PVP時一律命中", "PVP時傷害增加", "PVP時對方魔力消滅", "PVP時火抗無作用",
        "PVP時水抗無作用", "PVP時光抗無作用", "PVP時暗抗無作用", "殺死敵方時SP恢復"
    };
    if (type < 1 || type > 48) return "盾效";
    return names[type];
}

static const char *ArmorFull(int type)
{
    static const char *names[] = {
        "", "近距離防禦力增加", "遠距離防禦力增加", "魔法防禦力增加", "全體防禦力增加%",
        "微弱出血機率降低", "出血機率降低", "所有出血機率降低", "暈厥機率降低",
        "所有暈厥機率降低", "亡者之手機率降低", "冰凍機率降低", "黑霧機率降低",
        "抽搐機率降低", "弱化防具機率降低", "休克機率降低", "麻痺毒機率降低",
        "所有負效果機率降低", "休息時HP恢復率增加", "自然HP恢復率增加",
        "休息時MP恢復率增加", "自然MP恢復率增加", "防禦時HP再生", "致命打擊遭受機率減少",
        "火屬性抵抗增加", "水屬性抵抗增加", "光屬性抵抗增加", "暗屬性抵抗增加",
        "全體屬性抵抗增加", "面子減低量減少", "生產點數消耗量減少", "小遊戲生產機率增加",
        "裝備恢復量增加", "PVP時全體防禦力增加", "PVP時近距離攻擊迴避", "PVP時遠距離攻擊迴避",
        "PVP時無視魔法攻擊", "PVP時所有攻擊迴避", "PVP時魔力受到保護", "PVP時不會受到火傷害",
        "PVP時不會受到水傷害", "PVP時不會受到光傷害", "PVP時不會受到暗傷害"
    };
    if (type < 1 || type > 42) return "盾效";
    return names[type];
}

static void Big5ToUtf8(const char *src, char *out, int cap)
{
    wchar_t wide[64];
    out[0] = 0;
    if (!src) return;
    wide[0] = 0;
    MultiByteToWideChar(950, 0, src, -1, wide, 64);
    WideCharToMultiByte(CP_UTF8, 0, wide, -1, out, cap, NULL, NULL);
    out[cap - 1] = 0;
}

static void FormatShells(int slot, int shells, int full, char *out, int cap)
{
    int armor;
    int i;
    int used = 0;
    int limit;
    out[0] = 0;
    /* 選定中的裝備直接用伺服器給的盾效名稱，不必等玩家再右鍵檢視。 */
    if (slot >= 0 && slot == g_selectedSlot && g_count > 0)
    {
        limit = full ? g_count : (g_count > 2 ? 2 : g_count);
        for (i = 0; i < limit; i++)
        {
            char name[80];
            char piece[96];
            Big5ToUtf8(g_names[i], name, sizeof(name));
            if (!full && (int)strlen(name) > 12) name[12] = 0;
            _snprintf(piece, sizeof(piece), "%s%s%d", used ? " " : "", name, g_values[i]);
            piece[sizeof(piece) - 1] = 0;
            if (used + (int)strlen(piece) >= cap - 1) break;
            strcpy(out + used, piece);
            used += (int)strlen(piece);
        }
        if (!full && g_count > 2 && used < cap - 4) strcat(out, " …");
        out[cap - 1] = 0;
        return;
    }
    if (slot < 0 || slot >= BAG_SLOTS || g_shellCount[slot] <= 0)
    {
        _snprintf(out, cap, "盾效 %d", shells);
        out[cap - 1] = 0;
        return;
    }
    armor = NsItemType(g_bagVnum[slot]) == 1;
    limit = full ? g_shellCount[slot] : (g_shellCount[slot] > 2 ? 2 : g_shellCount[slot]);
    for (i = 0; i < limit; i++)
    {
        char piece[48];
        const char *name = full
            ? (armor ? ArmorFull(g_shellType[slot][i]) : WeaponFull(g_shellType[slot][i]))
            : (armor ? ArmorShort(g_shellType[slot][i]) : WeaponShort(g_shellType[slot][i]));
        _snprintf(piece, sizeof(piece), "%s%s%d", used ? " " : "", name, g_shellValue[slot][i]);
        piece[sizeof(piece) - 1] = 0;
        if (used + (int)strlen(piece) >= cap - 1) break;
        strcpy(out + used, piece);
        used += (int)strlen(piece);
    }
    if (!full && g_shellCount[slot] > 2 && used < cap - 4) strcat(out, " …");
    out[cap - 1] = 0;
}

void NsGearShellSummary(int slot, int shells, char *out, int cap)
{
    FormatShells(slot, shells, 0, out, cap);
}

void NsGearShellDetail(int slot, int shells, char *out, int cap)
{
    FormatShells(slot, shells, 1, out, cap);
}

void NsGearSyncSelectedShells(void)
{
    /* 選定列改由 FormatShells 讀 nsui 名稱；這裡只在重畫前確認選定格仍在原位。 */
    NsGearCheckStale();
}

void NsItemsObserveEInfo(const char *packet)
{
    char buf[2048];
    char *tok[64];
    char *cursor;
    int n = 0;
    int type;
    int countAt;
    int count;
    int i;
    int slot;
    int armor;
    if (!packet || strncmp(packet, "e_info ", 7) != 0) return;
    strncpy(buf, packet, sizeof(buf) - 1);
    buf[sizeof(buf) - 1] = 0;
    cursor = buf;
    while (n < 64)
    {
        while (*cursor == ' ') cursor++;
        if (!*cursor) break;
        tok[n++] = cursor;
        while (*cursor && *cursor != ' ') cursor++;
        if (*cursor) *cursor++ = 0;
    }
    if (n < 16) return;
    type = atoi(tok[1]);
    armor = type == 2;
    if (!(type == 0 || type == 1 || type == 2 || type == 5)) return;
    countAt = armor ? 15 : 18;
    if (countAt >= n) return;
    count = atoi(tok[countAt]);
    slot = g_inspectSlot;
    if (slot < 0)
    {
        int vnum = atoi(tok[2]);
        int found = -1;
        int hits = 0;
        for (i = 0; i < BAG_SLOTS; i++)
        {
            if (g_bagVnum[i] == vnum)
            {
                found = i;
                hits++;
            }
        }
        if (hits == 1) slot = found;
    }
    g_inspectSlot = -1;
    if (slot < 0 || slot >= BAG_SLOTS || count < 0) return;
    if (count > 8) count = 8;
    ClearShells(slot);
    for (i = 0; i < count && countAt + 1 + i < n; i++)
    {
        int level = 0, shellType = 0, value = 0;
        if (sscanf(tok[countAt + 1 + i], "%d.%d.%d", &level, &shellType, &value) < 3) continue;
        g_shellLevel[slot][g_shellCount[slot]] = level;
        g_shellType[slot][g_shellCount[slot]] = shellType;
        g_shellValue[slot][g_shellCount[slot]] = value;
        g_shellCount[slot]++;
    }
    /* 情報窗要的是實例加成後的數值，Item.dat 基礎值對不上。 */
    if (n > (armor ? 13 : 16))
    {
        g_infoSlot = slot;
        g_infoVnum = atoi(tok[2]);
        g_infoRare = atoi(tok[3]);
        g_infoUpgrade = atoi(tok[4]);
        g_infoLevel = atoi(tok[6]);
        g_infoArmor = armor;
        if (armor)
        {
            g_infoStat[0] = atoi(tok[7]);
            g_infoStat[1] = atoi(tok[8]);
            g_infoStat[2] = atoi(tok[9]);
            g_infoStat[3] = atoi(tok[10]);
            g_infoStat[4] = 0;
            g_infoShellRarity = atoi(tok[13]);
        }
        else
        {
            g_infoStat[0] = atoi(tok[7]);
            g_infoStat[1] = atoi(tok[8]);
            g_infoStat[2] = atoi(tok[9]);
            g_infoStat[3] = atoi(tok[10]);
            g_infoStat[4] = atoi(tok[11]);
            g_infoShellRarity = atoi(tok[16]);
        }
        NsGearInfoOnEInfo(g_infoVnum);
    }
    if (g_overlay) PostMessage(g_overlay, WM_NSGEAR, 0, 0);
}

static HBITMAP LoadIconBitmap(int icon, int *width, int *height)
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
    int w;
    int h;
    sprintf(leaf, "nsip\\%d.bin", icon);
    DataPath(path, sizeof(path), leaf);
    f = fopen(path, "rb");
    if (!f) return NULL;
    fseek(f, 0, SEEK_END);
    size = ftell(f);
    fseek(f, 0, SEEK_SET);
    if (size < 13)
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
    /* NSip 標頭 13 bytes：寬高在第 2、4 bytes，像素是 16-bit ARGB4444。紅手指這類圖是 36x36，不能固定當 32x32 讀。 */
    w = raw[1] | (raw[2] << 8);
    h = raw[3] | (raw[4] << 8);
    if (w <= 0 || h <= 0 || w > 256 || h > 256 || size < 13 + w * h * 2)
    {
        free(raw);
        return NULL;
    }
    memset(&info, 0, sizeof(info));
    info.bmiHeader.biSize = sizeof(BITMAPINFOHEADER);
    info.bmiHeader.biWidth = w;
    info.bmiHeader.biHeight = -h;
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
    for (y = 0; y < h; y++)
    {
        for (x = 0; x < w; x++)
        {
            unsigned char *px = raw + 13 + (y * w + x) * 2;
            unsigned short word = (unsigned short)(px[0] | (px[1] << 8));
            int a = ((word >> 12) & 0xF) * 17;
            int r = ((word >> 8) & 0xF) * 17;
            int g = ((word >> 4) & 0xF) * 17;
            int b = (word & 0xF) * 17;
            unsigned char *dst = (unsigned char *)bits + (y * w + x) * 4;
            dst[0] = (unsigned char)((b * a) / 255);
            dst[1] = (unsigned char)((g * a) / 255);
            dst[2] = (unsigned char)((r * a) / 255);
            dst[3] = (unsigned char)a;
        }
    }
    free(raw);
    if (width) *width = w;
    if (height) *height = h;
    return bmp;
}

static HBITMAP IconBitmap(int icon, int *width, int *height)
{
    int i;
    int w = 0;
    int h = 0;
    HBITMAP bmp;
    if (icon < 0) return NULL;
    for (i = 0; i < g_iconCount; i++)
    {
        if (g_icons[i].icon == icon)
        {
            if (width) *width = g_icons[i].width;
            if (height) *height = g_icons[i].height;
            return g_icons[i].bmp;
        }
    }
    bmp = LoadIconBitmap(icon, &w, &h);
    if (!bmp) return NULL;
    if (g_iconCount < ICON_CACHE)
    {
        g_icons[g_iconCount].icon = icon;
        g_icons[g_iconCount].width = w;
        g_icons[g_iconCount].height = h;
        g_icons[g_iconCount].bmp = bmp;
        g_iconCount++;
    }
    if (width) *width = w;
    if (height) *height = h;
    return bmp;
}

void NsDrawItemIcon(HDC dc, int vnum, int x, int y, int size)
{
    int icon;
    int width = 0;
    int height = 0;
    HBITMAP bmp;
    HDC mem;
    HGDIOBJ old;
    BLENDFUNCTION blend;
    if (!g_itemIcon || vnum <= 0 || vnum >= MAX_VNUM) return;
    icon = g_itemIcon[vnum];
    bmp = IconBitmap(icon, &width, &height);
    if (!bmp || width <= 0 || height <= 0) return;
    mem = CreateCompatibleDC(dc);
    if (!mem) return;
    old = SelectObject(mem, bmp);
    blend.BlendOp = AC_SRC_OVER;
    blend.BlendFlags = 0;
    blend.SourceConstantAlpha = 255;
    blend.AlphaFormat = AC_SRC_ALPHA;
    AlphaBlend(dc, x, y, size, size, mem, 0, 0, width, height, blend);
    SelectObject(mem, old);
    DeleteDC(mem);
}
