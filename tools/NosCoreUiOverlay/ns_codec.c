#include "ns_plugin.h"

void DecodeServerPacket(const unsigned char *src, int len, char *out, int outCap)
{
    int i = 0, o = 0;
    while (i < len && o + 1 < outCap)
    {
        int n = src[i++];
        int k;
        if (n <= 0) break;
        for (k = 0; k < n && i < len && o + 1 < outCap; k++, i++)
            out[o++] = (char)(unsigned char)~src[i];
    }
    out[o] = 0;
}

unsigned short NextKeep(unsigned short last)
{
    return last >= 65534 ? 0 : (unsigned short)(last + 1);
}

unsigned short AdvanceKeep(unsigned short last, int steps)
{
    while (steps-- > 0) last = NextKeep(last);
    return last;
}

static void SessionDecrypt(const unsigned char *src, int len, int sessionId, unsigned char *plain)
{
    unsigned char key = (unsigned char)(sessionId & 0xFF);
    unsigned char mode = (unsigned char)(((sessionId >> 6) & 0xFF) & 0x03);
    int i;
    for (i = 0; i < len; i++)
    {
        unsigned char b = src[i];
        switch (mode)
        {
        case 0: b = (unsigned char)(b - (key + 0x40)); break;
        case 1: b = (unsigned char)(b + (key + 0x40)); break;
        case 2: b = (unsigned char)((b - (key + 0x40)) ^ 0xC3); break;
        default: b = (unsigned char)((b + (key + 0x40)) ^ 0xC3); break;
        }
        plain[i] = b;
    }
}

/* Same packed-mode index skip as Utf8WorldDecoder.DecryptPrivate. */
static void DecryptPrivatePiece(const unsigned char *str, int strLen, char *out, int outCap)
{
    static const char alphabet[] = " -.0123456789n";
    int count, o = 0;
    for (count = 0; count < strLen; count++)
    {
        if (str[count] <= 0x7A)
        {
            int n = str[count];
            int i;
            for (i = 0; i < n; i++)
            {
                unsigned char b = 255;
                count++;
                if (count < strLen) b = (unsigned char)(str[count] ^ 0xFF);
                if (o + 1 < outCap) out[o++] = (char)b;
            }
        }
        else
        {
            int n = str[count] & 0x7F;
            int i;
            for (i = 0; i < n; i++)
            {
                unsigned char packed = 0;
                int high, low;
                count++;
                if (count < strLen) packed = str[count];
                high = (packed & 0xF0) >> 4;
                low = packed & 0x0F;
                if (high != 0 && high != 0xF)
                {
                    if (high >= 1 && high <= 14 && o + 1 < outCap) out[o++] = alphabet[high - 1];
                    i++;
                }
                if (low != 0 && low != 0xF)
                {
                    if (low >= 1 && low <= 14 && o + 1 < outCap) out[o++] = alphabet[low - 1];
                }
            }
        }
    }
    out[o] = 0;
}

int DecodeClientPackets(const unsigned char *src, int len, int sessionId, char packets[][512], int maxPackets)
{
    unsigned char plain[2048];
    int i = 0, count = 0;
    if (len <= 0 || len > (int)sizeof(plain)) return -1;
    SessionDecrypt(src, len, sessionId, plain);
    while (i < len && count < maxPackets)
    {
        int start = i;
        while (i < len && plain[i] != 0xFF) i++;
        if (i > start)
        {
            DecryptPrivatePiece(plain + start, i - start, packets[count], 512);
            count++;
        }
        if (i >= len) break;
        i++;
    }
    return count;
}

int EncryptClientPacket(const char *plain, int sessionId, unsigned char *out, int outCap)
{
    unsigned char body[2048];
    int bodyLen = 0;
    int i = 0;
    int plainLen = (int)strlen(plain);
    unsigned char key = (unsigned char)(sessionId & 0xFF);
    unsigned char mode = (unsigned char)(((sessionId >> 6) & 0xFF) & 0x03);
    while (i < plainLen)
    {
        int chunk = plainLen - i;
        int k;
        if (chunk > 0x7A) chunk = 0x7A;
        if (bodyLen + 1 + chunk + 1 >= (int)sizeof(body)) return 0;
        body[bodyLen++] = (unsigned char)chunk;
        for (k = 0; k < chunk; k++)
            body[bodyLen++] = (unsigned char)(plain[i++] ^ 0xFF);
    }
    body[bodyLen++] = 0xFF;
    if (bodyLen > outCap) return 0;
    for (i = 0; i < bodyLen; i++)
    {
        unsigned char b = body[i];
        switch (mode)
        {
        case 0: b = (unsigned char)(b + (key + 0x40)); break;
        case 1: b = (unsigned char)(b - (key + 0x40)); break;
        case 2: b = (unsigned char)(((b ^ 0xC3) + (key + 0x40))); break;
        default: b = (unsigned char)(((b ^ 0xC3) - (key + 0x40))); break;
        }
        out[i] = b;
    }
    return bodyLen;
}

void DecryptPrivateOnly(const unsigned char *src, int len, char *out, int outCap)
{
    static const char alphabet[] = " -.0123456789n";
    int i = 0, o = 0;
    while (i < len && o + 1 < outCap)
    {
        unsigned char c = src[i++];
        int k;
        if (c <= 0x7A)
        {
            for (k = 0; k < c && i < len && o + 1 < outCap; k++)
                out[o++] = (char)(src[i++] ^ 0xFF);
        }
        else
        {
            int count = c & 0x7F;
            for (k = 0; k < count && i < len; k++)
            {
                unsigned char packed = src[i++];
                int high = (packed & 0xF0) >> 4;
                int low = packed & 0x0F;
                if (high != 0 && high != 0xF && o + 1 < outCap) out[o++] = alphabet[high - 1];
                if (low != 0 && low != 0xF && o + 1 < outCap) out[o++] = alphabet[low - 1];
            }
        }
    }
    out[o] = 0;
}
