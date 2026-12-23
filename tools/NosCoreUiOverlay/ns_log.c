#include "ns_plugin.h"
#include <share.h>

char g_logPath[MAX_PATH];
char g_iniPath[MAX_PATH];

void NsLogInit(HINSTANCE inst)
{
    char dir[MAX_PATH];
    GetModuleFileNameA(inst, dir, MAX_PATH);
    {
        char *slash = strrchr(dir, '\\');
        if (slash) *slash = 0;
    }
    sprintf(g_logPath, "%s\\noscore_ui.log", dir);
    sprintf(g_iniPath, "%s\\noscore_ui.ini", dir);
}

void Log(const char *msg)
{
    /* 三開客戶端同時寫同一份 log，要共用寫入，否則會丟行。 */
    FILE *f = _fsopen(g_logPath, "a", _SH_DENYNO);
    if (!f) return;
    fprintf(f, "%s\n", msg);
    fclose(f);
}
