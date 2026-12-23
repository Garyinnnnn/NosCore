#include "ns_plugin.h"

int g_hasOffset;
int g_offX;
int g_offY;

void LoadOffset(void)
{
    g_offX = GetPrivateProfileIntA("overlay", "offx", 160, g_iniPath);
    g_offY = GetPrivateProfileIntA("overlay", "offy", 90, g_iniPath);
    g_hasOffset = GetPrivateProfileIntA("overlay", "saved", 0, g_iniPath);
}

void SaveOffset(void)
{
    char buf[16];
    sprintf(buf, "%d", g_offX);
    WritePrivateProfileStringA("overlay", "offx", buf, g_iniPath);
    sprintf(buf, "%d", g_offY);
    WritePrivateProfileStringA("overlay", "offy", buf, g_iniPath);
    WritePrivateProfileStringA("overlay", "saved", "1", g_iniPath);
    g_hasOffset = 1;
}
