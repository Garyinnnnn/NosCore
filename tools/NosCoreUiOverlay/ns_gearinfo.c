#include "ns_plugin.h"

#define MAX_CARD 5000
#define MAX_BCARD 160
#define INFO_LINES 48

static char *g_cardBlob;
static int g_cardAt[MAX_CARD];
static char g_bcardList[MAX_BCARD][6][2][160];
static int g_bcardLoaded;
static int g_silentVnum;
static DWORD g_silentTick;
static int g_infoScroll;
static int g_infoShownSlot = -2;
static int g_infoLineCount;
static char g_infoLine[INFO_LINES][180];
static COLORREF g_infoColor[INFO_LINES];

static void DataPath(char *out, const char *leaf)
{
    char dir[MAX_PATH];
    char *slash;
    strncpy(dir, g_logPath, MAX_PATH - 1);
    dir[MAX_PATH - 1] = 0;
    slash = strrchr(dir, '\\');
    if (slash) *slash = 0;
    sprintf(out, "%s\\noscore_ui_data\\%s", dir, leaf);
}

static int KeyIndex(const char *key)
{
    if (!key || strncmp(key, "zts", 3) != 0) return -1;
    return atoi(key + 3);
}

static void LoadCardNames(void)
{
    char path[MAX_PATH];
    char line[512];
    FILE *f;
    int maxKey = 0;
    int blob = 0;
    int vnum = -1;
    char *nameByKey;
    int nameKeys = 0;
    char *keyBlob;
    DataPath(path, "lang\\_code_uk_Card.txt");
    f = fopen(path, "rb");
    if (!f) return;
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
    nameKeys = maxKey + 1;
    nameByKey = (char *)calloc((size_t)nameKeys, sizeof(int));
    keyBlob = (char *)malloc((size_t)blob + 1);
    if (!nameByKey || !keyBlob)
    {
        free(nameByKey);
        free(keyBlob);
        fclose(f);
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
        if (key <= 0 || key >= nameKeys) continue;
        text = tab + 1;
        n = (int)strlen(text);
        while (n > 0 && (text[n - 1] == '\n' || text[n - 1] == '\r')) text[--n] = 0;
        memcpy(keyBlob + blob, text, (size_t)n + 1);
        ((int *)nameByKey)[key] = blob + 1;
        blob += n + 1;
    }
    fclose(f);

    DataPath(path, "gtd\\Card.dat");
    f = fopen(path, "rb");
    if (!f)
    {
        free(nameByKey);
        free(keyBlob);
        return;
    }
    blob = 0;
    while (fgets(line, sizeof(line), f))
    {
        char *p = line;
        while (*p == '\t' || *p == ' ') p++;
        if (strncmp(p, "VNUM", 4) == 0)
        {
            char *a = strchr(p, '\t');
            vnum = a ? atoi(a + 1) : -1;
        }
        else if (vnum > 0 && vnum < MAX_CARD && strncmp(p, "NAME", 4) == 0)
        {
            char *a = strchr(p, '\t');
            int key = a ? KeyIndex(a + 1) : -1;
            int at = (key > 0 && key < nameKeys) ? ((int *)nameByKey)[key] : 0;
            if (at > 0) blob += (int)strlen(keyBlob + at - 1) + 1;
        }
    }
    g_cardBlob = (char *)malloc((size_t)blob + 1);
    if (!g_cardBlob)
    {
        fclose(f);
        free(nameByKey);
        free(keyBlob);
        return;
    }
    rewind(f);
    vnum = -1;
    blob = 0;
    memset(g_cardAt, 0, sizeof(g_cardAt));
    while (fgets(line, sizeof(line), f))
    {
        char *p = line;
        while (*p == '\t' || *p == ' ') p++;
        if (strncmp(p, "VNUM", 4) == 0)
        {
            char *a = strchr(p, '\t');
            vnum = a ? atoi(a + 1) : -1;
        }
        else if (vnum > 0 && vnum < MAX_CARD && strncmp(p, "NAME", 4) == 0)
        {
            char *a = strchr(p, '\t');
            int key = a ? KeyIndex(a + 1) : -1;
            int at = (key > 0 && key < nameKeys) ? ((int *)nameByKey)[key] : 0;
            const char *text = at > 0 ? keyBlob + at - 1 : NULL;
            int n;
            if (!text) continue;
            n = (int)strlen(text);
            memcpy(g_cardBlob + blob, text, (size_t)n + 1);
            g_cardAt[vnum] = blob + 1;
            blob += n + 1;
        }
    }
    fclose(f);
    free(nameByKey);
    free(keyBlob);
}

static const char *CardName(int vnum)
{
    if (!g_cardBlob || vnum <= 0 || vnum >= MAX_CARD || g_cardAt[vnum] <= 0) return NULL;
    return g_cardBlob + g_cardAt[vnum] - 1;
}

static void LoadBCards(void)
{
    char path[MAX_PATH];
    char line[512];
    FILE *f;
    int vnum = -1;
    char *langBlob = NULL;
    int *langAt = NULL;
    int langKeys = 0;
    int blob = 0;
    int maxKey = 0;
    DataPath(path, "lang\\_code_uk_BCard.txt");
    f = fopen(path, "rb");
    if (f)
    {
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
        langKeys = maxKey + 1;
        langAt = (int *)calloc((size_t)langKeys, sizeof(int));
        langBlob = (char *)malloc((size_t)blob + 1);
        if (langAt && langBlob)
        {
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
                if (key <= 0 || key >= langKeys) continue;
                text = tab + 1;
                n = (int)strlen(text);
                while (n > 0 && (text[n - 1] == '\n' || text[n - 1] == '\r')) text[--n] = 0;
                memcpy(langBlob + blob, text, (size_t)n + 1);
                langAt[key] = blob + 1;
                blob += n + 1;
            }
        }
        fclose(f);
    }
    DataPath(path, "gtd\\BCard.dat");
    f = fopen(path, "rb");
    if (!f)
    {
        free(langAt);
        free(langBlob);
        return;
    }
    memset(g_bcardList, 0, sizeof(g_bcardList));
    while (fgets(line, sizeof(line), f))
    {
        char *p = line;
        int group;
        int side;
        char *a;
        int key;
        const char *text;
        while (*p == '\t' || *p == ' ') p++;
        if (strncmp(p, "VNUM", 4) == 0)
        {
            a = strchr(p, '\t');
            vnum = a ? atoi(a + 1) : -1;
            continue;
        }
        if (vnum <= 0 || vnum >= MAX_BCARD) continue;
        if (sscanf(p, "LIST%d-%d", &group, &side) != 2) continue;
        if (group < 1 || group > 5 || side < 1 || side > 2) continue;
        a = strchr(p, '\t');
        if (!a) continue;
        key = KeyIndex(a + 1);
        text = (langAt && key > 0 && key < langKeys && langAt[key] > 0) ? langBlob + langAt[key] - 1 : NULL;
        if (!text) continue;
        strncpy(g_bcardList[vnum][group][side - 1], text, sizeof(g_bcardList[0][0][0]) - 1);
    }
    fclose(f);
    free(langAt);
    free(langBlob);
    g_bcardLoaded = 1;
}

static void EnsureTables(void)
{
    if (g_bcardLoaded) return;
    LoadCardNames();
    LoadBCards();
}

static void ReplaceOnce(char *text, int cap, const char *value)
{
    char *at = strstr(text, "%s");
    char tail[200];
    int head;
    if (!at || !value) return;
    head = (int)(at - text);
    strncpy(tail, at + 2, sizeof(tail) - 1);
    tail[sizeof(tail) - 1] = 0;
    _snprintf(text + head, cap - head, "%s%s", value, tail);
    text[cap - 1] = 0;
}

void NsItemBuffLine(int vnum, int index, char *out, int cap)
{
    int type;
    int first;
    int second;
    int subSrc;
    int subtype;
    int group;
    int side;
    int value1;
    int value2;
    char a[32];
    char b[80];
    const char *card;
    out[0] = 0;
    EnsureTables();
    if (cap <= 1) return;
    type = NsItemBuffField(vnum, index, 0);
    first = NsItemBuffField(vnum, index, 1);
    second = NsItemBuffField(vnum, index, 2);
    subSrc = NsItemBuffField(vnum, index, 3);
    if (type <= 0 || type >= MAX_BCARD) return;
    subtype = ((subSrc + 1) * 10) + 1 + (first < 0 ? 1 : 0);
    group = subtype / 10;
    side = subtype % 10;
    if (group < 1 || group > 5 || side < 1 || side > 2) return;
    if (!g_bcardList[type][group][side - 1][0]) return;
    /* 情報窗的固有特效沿用 BCard 句型；數值依 Item.dat 的四倍編碼還原。 */
    value1 = first >> 2;
    if (value1 < 0) value1 = -value1;
    value2 = second / 4;
    sprintf(a, "%d", value1);
    card = (type == 25) ? CardName(value2) : NULL;
    if (card) strncpy(b, card, sizeof(b) - 1);
    else sprintf(b, "%d", value2);
    b[sizeof(b) - 1] = 0;
    strncpy(out, g_bcardList[type][group][side - 1], cap - 1);
    out[cap - 1] = 0;
    ReplaceOnce(out, cap, a);
    ReplaceOnce(out, cap, b);
}

static int ContainsPvp(const char *name)
{
    return name && (strstr(name, "PVP") || strstr(name, "PvP") || strstr(name, "pvp"));
}

COLORREF NsShellLineColor(int level, const char *name)
{
    /* 原生情報窗沒有匯出上色函式。這裡依畫面規則：C/B 黃、A/S 綠、PvP 紫粉。 */
    if (level >= 9 || ContainsPvp(name)) return RGB(232, 112, 196);
    if (level == 1 || level == 2) return RGB(240, 208, 64);
    if (level == 3 || level == 4) return RGB(72, 208, 88);
    return g_skin.text_main;
}

static const char *ShellGrade(int level)
{
    switch (level)
    {
    case 1: case 9: return "C";
    case 2: case 10: return "B";
    case 3: case 11: return "A";
    case 4: case 12: return "S";
    default: return "?";
    }
}

static int WeaponPercent(int type)
{
    if (type == 1 || (type >= 18 && type <= 22) || (type >= 24 && type <= 30) || type == 48) return 0;
    return type >= 2 && type <= 47;
}

static int ArmorPercent(int type)
{
    return type >= 4;
}

int NsShellTypeForName(const char *name)
{
    int i;
    char utf[96];
    if (!name || !name[0]) return 0;
    for (i = 0; i < g_poolCount; i++)
    {
        wchar_t wide[96];
        MultiByteToWideChar(950, 0, g_poolName[i], -1, wide, 96);
        WideCharToMultiByte(CP_UTF8, 0, wide, -1, utf, sizeof(utf), NULL, NULL);
        if (strcmp(utf, name) == 0 || strcmp(g_poolName[i], name) == 0) return g_poolType[i];
    }
    return 0;
}

void NsFormatShellLine(int armor, int level, int type, const char *name, int value, char *out, int cap)
{
    int percent;
    const char *label = name && name[0] ? name : "盾效";
    if (!out || cap <= 0) return;
    percent = armor ? ArmorPercent(type) : WeaponPercent(type);
    if (type <= 0)
    {
        percent = ContainsPvp(label) || strstr(label, "機率") || strstr(label, "暈厥")
            || strstr(label, "出血") || strstr(label, "冰凍") || strstr(label, "抵抗")
            || strstr(label, "迴避") || strstr(label, "消耗");
        if (strstr(label, "攻擊力增加") && !ContainsPvp(label) && !strstr(label, "%")) percent = 0;
    }
    if (strstr(label, "%")) percent = 0;
    /* 對齊情報窗：等級-名稱 ： 數值，百分比效果補上 %。 */
    _snprintf(out, cap, "%s-%s ： %d%s", ShellGrade(level), label, value, percent ? "%" : "");
    out[cap - 1] = 0;
}

static COLORREF RareColor(int rare)
{
    if (rare >= 8) return RGB(255, 140, 40);
    if (rare == 7) return RGB(255, 176, 72);
    if (rare >= 5) return RGB(196, 128, 255);
    if (rare >= 3) return RGB(96, 176, 255);
    if (rare >= 1) return RGB(120, 210, 120);
    if (rare < 0) return RGB(180, 180, 180);
    return g_skin.text_main;
}

static const char *RareTitle(int rare)
{
    switch (rare)
    {
    case -2: case -1: return "損壞的";
    case 1: return "優良的";
    case 2: return "高級的";
    case 3: return "稀有的";
    case 4: return "古董的";
    case 5: return "傳說的";
    case 6: return "神秘的";
    case 7: return "傳說級";
    case 8: return "神話級";
    default: return "";
    }
}

static void ClassText(int mask, char *out, int cap)
{
    out[0] = 0;
    if (mask & 1) strcat(out, out[0] ? "/" : ""), strcat(out, "冒險者");
    if (mask & 2) strcat(out, out[0] ? "/" : ""), strcat(out, "劍士");
    if (mask & 4) strcat(out, out[0] ? "/" : ""), strcat(out, "弓手");
    if (mask & 8) strcat(out, out[0] ? "/" : ""), strcat(out, "魔導士");
    if (mask & 16) strcat(out, out[0] ? "/" : ""), strcat(out, "武道家");
    if (!out[0]) strncpy(out, "全職業", cap - 1);
    out[cap - 1] = 0;
    (void)cap;
}

static void AddLine(const char *text, COLORREF color)
{
    if (g_infoLineCount >= INFO_LINES || !text) return;
    strncpy(g_infoLine[g_infoLineCount], text, sizeof(g_infoLine[0]) - 1);
    g_infoLine[g_infoLineCount][sizeof(g_infoLine[0]) - 1] = 0;
    g_infoColor[g_infoLineCount] = color;
    g_infoLineCount++;
}

static void Big5ToUtf8(const char *src, char *out, int cap)
{
    wchar_t wide[192];
    out[0] = 0;
    if (!src) return;
    MultiByteToWideChar(950, 0, src, -1, wide, 192);
    WideCharToMultiByte(CP_UTF8, 0, wide, -1, out, cap, NULL, NULL);
    out[cap - 1] = 0;
}

static void BuildLines(void)
{
    int slot = g_selectedSlot;
    int vnum;
    int rare;
    int upgrade;
    int armor;
    int i;
    char line[180];
    char name[96];
    g_infoLineCount = 0;
    if (slot < 0 || NsBagVnum(slot) <= 0)
    {
        AddLine("請先選擇裝備", g_skin.text_hint);
        return;
    }
    vnum = NsBagVnum(slot);
    rare = NsBagRare(slot);
    upgrade = NsBagUpgrade(slot);
    armor = NsItemType(vnum) == 1;
    if (NsItemName(vnum)) Big5ToUtf8(NsItemName(vnum), name, sizeof(name));
    else sprintf(name, "#%d", vnum);
    if (RareTitle(rare)[0]) sprintf(line, "%s %s", RareTitle(rare), name);
    else strncpy(line, name, sizeof(line) - 1);
    line[sizeof(line) - 1] = 0;
    AddLine(line, RareColor(rare));
    ClassText(NsItemClass(vnum), name, sizeof(name));
    sprintf(line, "%s 專用", name);
    AddLine(line, RGB(240, 208, 64));
    {
        int level = NsItemNeedLevel(vnum);
        if (NsGearInfoReady(slot))
            NsGearInfoStats(slot, NULL, NULL, &level, NULL, NULL, NULL, NULL, NULL, NULL);
        sprintf(line, NsItemHeroic(vnum) ? "必要AwLevel：%dLv" : "必要等級：%d", level);
        AddLine(line, g_skin.text_main);
    }
    sprintf(line, "稀有等級：%d", rare);
    AddLine(line, RareColor(rare));
    if (upgrade > 0)
    {
        sprintf(line, "強化：+%d", upgrade);
        AddLine(line, g_skin.text_main);
    }
    if (NsGearInfoReady(slot))
    {
        int a = 0, b = 0, c = 0, d = 0, e = 0, shellRarity = 0;
        NsGearInfoStats(slot, NULL, NULL, NULL, &shellRarity, &a, &b, &c, &d, &e);
        if (armor)
        {
            sprintf(line, "近距離防禦力：%d", a);
            AddLine(line, g_skin.text_main);
            sprintf(line, "遠距離防禦力：%d", b);
            AddLine(line, g_skin.text_main);
            sprintf(line, "魔法防禦力：%d", c);
            AddLine(line, g_skin.text_main);
            sprintf(line, "迴避：%d", d);
            AddLine(line, g_skin.text_main);
        }
        else
        {
            sprintf(line, "傷害：%d~%d", a, b);
            AddLine(line, g_skin.text_main);
            sprintf(line, "命中：%d", c);
            AddLine(line, g_skin.text_main);
            sprintf(line, "%d%%以機率 %d%%致命打擊", d, e);
            AddLine(line, g_skin.text_main);
        }
        sprintf(line, "置入的選項等級：%d", shellRarity);
        AddLine(line, g_skin.text_main);
    }
    else
    {
        int a, b, c, d, e;
        if (armor)
        {
            NsItemArmorBase(vnum, &a, &b, &c, &d);
            sprintf(line, "近距離防禦力：%d", a);
            AddLine(line, g_skin.text_hint);
            sprintf(line, "遠距離防禦力：%d", b);
            AddLine(line, g_skin.text_hint);
            sprintf(line, "魔法防禦力：%d", c);
            AddLine(line, g_skin.text_hint);
            sprintf(line, "迴避：%d", d);
            AddLine(line, g_skin.text_hint);
        }
        else
        {
            NsItemWeaponBase(vnum, &a, &b, &c, &d, &e);
            sprintf(line, "傷害：%d~%d", a, b);
            AddLine(line, g_skin.text_hint);
            sprintf(line, "命中：%d", c);
            AddLine(line, g_skin.text_hint);
            sprintf(line, "%d%%以機率 %d%%致命打擊", d, e);
            AddLine(line, g_skin.text_hint);
        }
        AddLine("置入的選項等級：讀取中", g_skin.text_hint);
    }
    sprintf(line, "價格：%d", NsItemPrice(vnum));
    AddLine(line, RGB(232, 112, 196));
    AddLine("", g_skin.text_main);
    if (slot == g_selectedSlot && g_count > 0)
    {
        for (i = 0; i < g_count; i++)
        {
            char shellName[96];
            int type;
            Big5ToUtf8(g_names[i], shellName, sizeof(shellName));
            type = NsShellTypeForName(shellName);
            if (type <= 0) type = NsShellTypeForName(g_names[i]);
            NsFormatShellLine(armor, g_levels[i], type, shellName, g_values[i], line, sizeof(line));
            AddLine(line, NsShellLineColor(g_levels[i], shellName));
        }
    }
    for (i = 0; i < NsItemBuffCount(vnum); i++)
    {
        char utf[180];
        /* BCard 與卡片名稱是 CP950，情報窗用 UTF-8 繪製，不轉碼就會變成亂碼。 */
        NsItemBuffLine(vnum, i, line, sizeof(line));
        if (!line[0]) continue;
        Big5ToUtf8(line, utf, sizeof(utf));
        if (utf[0]) AddLine(utf, RGB(255, 156, 64));
    }
}

void NsGearInfoNoteSelection(void)
{
    if (g_infoShownSlot != g_selectedSlot)
    {
        g_infoShownSlot = g_selectedSlot;
        g_infoScroll = 0;
    }
}

void NsGearInfoOnEInfo(int vnum)
{
    /* 先留著靜默標記，等接收端把這包 e_info 從客戶端緩衝拿掉。 */
    (void)vnum;
}

void NsGearInfoInvalidate(void)
{
    g_silentVnum = 0;
    g_silentTick = 0;
    NsGearInfoForget();
}

void NsGearInfoEnsure(void)
{
    int slot = g_selectedSlot;
    int vnum;
    char command[32];
    DWORD now;
    NsGearInfoNoteSelection();
    if (slot < 0 || g_bagPick || !g_inGame) return;
    vnum = NsBagVnum(slot);
    if (vnum <= 0) return;
    if (NsGearInfoReady(slot))
    {
        int rare = 0;
        int upgrade = 0;
        NsGearInfoStats(slot, &rare, &upgrade, NULL, NULL, NULL, NULL, NULL, NULL, NULL);
        if (rare == NsBagRare(slot) && upgrade == NsBagUpgrade(slot) && (g_rare < 0 || rare == g_rare))
            return;
    }
    now = GetTickCount();
    if (g_silentVnum == vnum && now - g_silentTick < 1500) return;
    /* 只向伺服器要情報，回包由接收端吃掉，避免原生情報窗跳出來。 */
    NsItemsNoteInspect(1, slot);
    g_silentVnum = vnum;
    g_silentTick = now;
    /* 回包到達前先關掉殘留情報窗，右方數值仍由接收觀察更新。 */
    NsNativeInfoDismiss();
    sprintf(command, "eqinfo 1 %d", slot);
    SendUiText(command);
}

int NsStripSilentEInfo(char *buf, int len)
{
    char kept[16384];
    int in = 0;
    int out = 0;
    int dropped = 0;
    if (!buf || len <= 0 || g_silentVnum <= 0) return len;
    if (GetTickCount() - g_silentTick > 2500)
    {
        g_silentVnum = 0;
        return len;
    }
    while (in < len)
    {
        int start = in;
        char plain[256];
        int vnum = 0;
        while (in < len && (unsigned char)buf[in] != 0xFF) in++;
        if (in >= len)
        {
            if (out + (len - start) <= (int)sizeof(kept))
            {
                memcpy(kept + out, buf + start, (size_t)(len - start));
                out += len - start;
            }
            break;
        }
        DecodeServerPacket((const unsigned char *)buf + start, in - start, plain, sizeof(plain));
        if (strncmp(plain, "e_info ", 7) == 0 && sscanf(plain, "e_info %*d %d", &vnum) == 1 && vnum == g_silentVnum)
        {
            dropped = 1;
            in++;
            continue;
        }
        if (out + (in - start) + 1 > (int)sizeof(kept)) return len;
        memcpy(kept + out, buf + start, (size_t)(in - start + 1));
        out += in - start + 1;
        in++;
    }
    if (!dropped) return len;
    /* 接收長度 0 會被客戶端當成斷線。整段只有靜默 e_info 時改交一個空分隔，情報窗才不會開。 */
    if (out <= 0)
    {
        buf[0] = (char)0xFF;
        g_silentVnum = 0;
        NsNativeInfoDismiss();
        return 1;
    }
    memcpy(buf, kept, (size_t)out);
    g_silentVnum = 0;
    NsNativeInfoDismiss();
    return out;
}

int NsGearInfoWheel(int x, int delta)
{
    int visible;
    if (NsInfoCollapsed() || x < WIN_LEFT) return 0;
    BuildLines();
    visible = (WIN_H - 168) / 18;
    if (visible < 4) visible = 4;
    if (delta > 0 && g_infoScroll > 0) g_infoScroll--;
    else if (delta < 0 && g_infoScroll + visible < g_infoLineCount) g_infoScroll++;
    if (g_infoScroll < 0) g_infoScroll = 0;
    return 1;
}

void NsDrawGearInfo(HDC dc)
{
    RECT panel = { WIN_LEFT + 4, 34, WIN_W - 8, WIN_H - 8 };
    if (NsInfoCollapsed())
    {
        RECT tab = InfoToggleRect();
        DrawPanel(dc, tab, RGB(0x12, 0x10, 0x0E), g_skin.border_gold);
        SetTextColor(dc, g_skin.border_gold);
        DrawUtf8(dc, "展開", &tab, DT_CENTER | DT_VCENTER | DT_SINGLELINE);
        return;
    }
    RECT title = { panel.left + 8, panel.top + 6, panel.right - 8, panel.top + 28 };
    RECT iconBox = { panel.left + 10, panel.top + 32, panel.left + 46, panel.top + 68 };
    int slot = g_selectedSlot;
    int y;
    int i;
    int visible;
    DrawPanel(dc, panel, RGB(0x12, 0x10, 0x0E), g_skin.border_gold);
    SetTextColor(dc, g_skin.border_gold);
    DrawUtf8(dc, "現時裝備數值", &title, DT_LEFT | DT_VCENTER | DT_SINGLELINE);
    if (NsInfoCanToggle())
        DrawButton(dc, InfoToggleRect(), "收合", RGB(48, 44, 36));
    BuildLines();
    if (slot >= 0 && NsBagVnum(slot) > 0)
    {
        DrawPanel(dc, iconBox, RGB(0x1A, 0x16, 0x12), g_skin.border_dim);
        NsDrawItemIcon(dc, NsBagVnum(slot), iconBox.left + 2, iconBox.top + 2, 32);
    }
    y = panel.top + 34;
    visible = (panel.bottom - 8 - y) / 18;
    if (g_infoScroll > g_infoLineCount - visible) g_infoScroll = g_infoLineCount - visible;
    if (g_infoScroll < 0) g_infoScroll = 0;
    for (i = g_infoScroll; i < g_infoLineCount && y + 18 <= panel.bottom - 6; i++)
    {
        RECT rc = { panel.left + 10, y, panel.right - 8, y + 18 };
        if (g_infoScroll == 0 && i < 2 && slot >= 0 && NsBagVnum(slot) > 0)
            rc.left = panel.left + 52;
        SetTextColor(dc, g_infoColor[i]);
        DrawUtf8(dc, g_infoLine[i], &rc, DT_LEFT | DT_VCENTER | DT_SINGLELINE | DT_END_ELLIPSIS);
        y += 18;
    }
    if (g_infoLineCount > visible)
    {
        RECT hint = { panel.left + 8, panel.bottom - 18, panel.right - 8, panel.bottom - 2 };
        SetTextColor(dc, g_skin.text_hint);
        DrawUtf8(dc, "滾輪捲動", &hint, DT_RIGHT | DT_VCENTER | DT_SINGLELINE);
    }
}
