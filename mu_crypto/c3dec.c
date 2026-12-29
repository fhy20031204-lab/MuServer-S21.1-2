/* c3dec.c — 用 mu_crypto 的 DESX 解 C3/C4 帧，多假设并排输出 */
#include <stdio.h>
#include <string.h>
#include <stdlib.h>
#include <stdint.h>
#include "mu_crypto.h"

static int hex2bin(const char* s, uint8_t* out, int cap) {
    int n = 0, hi = -1;
    for (; *s && n < cap; s++) {
        int c = *s;
        int v;
        if (c >= '0' && c <= '9') v = c - '0';
        else if (c >= 'a' && c <= 'f') v = c - 'a' + 10;
        else if (c >= 'A' && c <= 'F') v = c - 'A' + 10;
        else { continue; }
        if (hi < 0) hi = v;
        else { out[n++] = (uint8_t)((hi << 4) | v); hi = -1; }
    }
    return n;
}

static void dump(const char* tag, const uint8_t* b, int n) {
    int i;
    printf("  %-28s ", tag);
    for (i = 0; i < n; i++) printf("%02X ", b[i]);
    printf(" |");
    for (i = 0; i < n; i++) putchar((b[i] >= 32 && b[i] < 127) ? b[i] : '.');
    printf("|\n");
}

int main(int argc, char** argv) {
    uint8_t frame[2048];
    int flen, hdr, body, i;
    uint8_t work[2048];

    if (argc < 2) { printf("usage: c3dec <hex frame>\n"); return 2; }
    flen = hex2bin(argv[1], frame, sizeof(frame));
    if (flen < 6) { printf("frame too short (%d)\n", flen); return 2; }

    hdr = (frame[0] == 0xC2 || frame[0] == 0xC4) ? 3 : 2;
    printf("frame: type=%02X len_bytes_hdr=%d total=%d\n", frame[0], hdr, flen);
    dump("raw", frame, flen);

    body = flen - (hdr + 1);          /* 去掉 头 + head 后的密文长度 */
    printf("cipher len (from offset %d) = %d   %%8 = %d\n", hdr + 1, body, body % 8);

    /* 变体 A：从 hdr+1 开始，DESX 解密 */
    if (body > 0 && body % 8 == 0) {
        memcpy(work, frame + hdr + 1, body);
        if (mu_desx_transform(work, work, body, 1) > 0) {
            dump("A DESX-dec", work, body);
            int pad = work[body - 1];
            if (pad >= 0 && pad < body)
                dump("A strip-pad(tail)", work, body - pad - 1);
        }
        /* 变体 B：DESX 加密方向 */
        memcpy(work, frame + hdr + 1, body);
        if (mu_desx_transform(work, work, body, 0) > 0) dump("B DESX-enc", work, body);
        /* 变体 C：先 XOR32 再 DESX */
        memcpy(work, frame + hdr + 1, body);
        mu_xor32_decrypt(work, body, MU_XOR32_DEFAULT_KEY);
        if (mu_desx_transform(work, work, body, 1) > 0) dump("C xor32->DESX-dec", work, body);
        /* 变体 D：先 DESX 再 XOR32 */
        memcpy(work, frame + hdr + 1, body);
        if (mu_desx_transform(work, work, body, 1) > 0) {
            mu_xor32_decrypt(work, body, MU_XOR32_DEFAULT_KEY);
            dump("D DESX-dec->xor32", work, body);
        }
    } else {
        printf("  (cipher len not multiple of 8 -> 该边界不是 DESX)\n");
    }

    /* 变体 E：整帧从 offset hdr 起（含 head） */
    {
        int b2 = flen - hdr;
        if (b2 > 0 && b2 % 8 == 0) {
            memcpy(work, frame + hdr, b2);
            if (mu_desx_transform(work, work, b2, 1) > 0) dump("E from-head", work, b2);
        } else {
            printf("  E offset=%d len=%d %%8=%d (skip)\n", hdr, b2, b2 % 8);
        }
    }

    /* 变体 F：整帧 DESX（从 0）*/
    if (flen % 8 == 0) {
        memcpy(work, frame, flen);
        if (mu_desx_transform(work, work, flen, 1) > 0) dump("F whole-frame", work, flen);
    }

    /* 变体 G：SimpleModulus 解包（万一这条线用的是 SM） */
    {
        sm_ctx_t sm;
        uint8_t out[2048]; int outlen = 0;
        sm_init_server_decrypt(&sm);
        if (mu_decrypt_packet(frame, flen, out, &outlen, MU_DIR_CLIENT_TO_SERVER, MU_XOR32_DEFAULT_KEY, &sm) > 0)
            dump("G SimpleModulus", out, outlen);
        else
            printf("  G SimpleModulus: 解包失败\n");
    }
    return 0;
}
