#include "ns_plugin.h"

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
    FILE *f = fopen(g_logPath, "a");
    if (!f) return;
    fprintf(f, "%s\n", msg);
    fclose(f);
}
