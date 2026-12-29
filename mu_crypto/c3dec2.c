/* c3dec2.c — C3 body 内层的更多 DES/DESX 变体 */
#include <stdio.h>
#include <string.h>
#include <stdint.h>
#include "mu_crypto.h"

static const uint8_t K[8]  = {0x65,0xf4,0xac,0x3f,0x71,0xf2,0x7b,0xce};
static const uint8_t W1[8] = {0x0c,0xb0,0x66,0xcc,0xef,0x92,0x8c,0x5c};

static int hex2bin(const char* s, uint8_t* out, int cap) {
    int n = 0, hi = -1;
    for (; *s && n < cap; s++) {
        int c = *s, v;
        if (c >= '0' && c <= '9') v = c - '0';
        else if (c >= 'a' && c <= 'f') v = c - 'a' + 10;
        else if (c >= 'A' && c <= 'F') v = c - 'A' + 10;
        else continue;
        if (hi < 0) hi = v; else { out[n++] = (uint8_t)((hi << 4) | v); hi = -1; }
    }
    return n;
}

static void show(const char* tag, const uint8_t* b, int n) {
    int i;
    printf("  %-34s ", tag);
    for (i = 0; i < n; i++) printf("%02X ", b[i]);
    printf(" |");
    for (i = 0; i < n; i++) putchar((b[i] >= 32 && b[i] < 127) ? b[i] : '.');
    printf("|\n");
}

int main(int argc, char** argv) {
    uint8_t in[2048], out[2048], blk[8];
    int n, i, off;
    uint8_t skK[16][6], skW[16][6];

    if (argc < 2) { printf("usage: c3dec2 <body-hex>\n"); return 2; }
    n = hex2bin(argv[1], in, sizeof(in));
    printf("body len=%d  %%8=%d\n", n, n % 8);
    if (n % 8) { printf("not multiple of 8\n"); return 1; }
    show("raw body", in, n);

    mu_des_key_schedule(K, skK, 1);    /* decrypt schedule of K */
    mu_des_key_schedule(W1, skW, 1);   /* decrypt schedule of W1 */

    /* A: 标准 DESX（已在 c3dec 试过，保留对照） P = DES_D(C) ^ W1 */
    for (off = 0; off + 8 <= n; off += 8) {
        for (i = 0; i < 8; i++) blk[i] = in[off+i];
        mu_des_block(skK, blk, out + off);
        for (i = 0; i < 8; i++) out[off+i] ^= W1[i];
    }
    show("A DES_D_K(C) ^ W1", out, n);

    /* B: P = DES_D_K(C ^ W1)  （白化在输入侧，无输出白化） */
    for (off = 0; off + 8 <= n; off += 8) {
        for (i = 0; i < 8; i++) blk[i] = (uint8_t)(in[off+i] ^ W1[i]);
        mu_des_block(skK, blk, out + off);
    }
    show("B DES_D_K(C ^ W1)", out, n);

    /* C: P = DES_D_K(C)  （纯 DES，无白化） */
    for (off = 0; off + 8 <= n; off += 8) {
        for (i = 0; i < 8; i++) blk[i] = in[off+i];
        mu_des_block(skK, blk, out + off);
    }
    show("C DES_D_K(C)", out, n);

    /* D: 用 W1 当 DES 密钥，P = DES_D_W1(C) */
    for (off = 0; off + 8 <= n; off += 8) {
        for (i = 0; i < 8; i++) blk[i] = in[off+i];
        mu_des_block(skW, blk, out + off);
    }
    show("D DES_D_W1(C)", out, n);

    /* E: P = DES_D_K(C ^ K) ^ W1 （K 做输入白化） */
    for (off = 0; off + 8 <= n; off += 8) {
        for (i = 0; i < 8; i++) blk[i] = (uint8_t)(in[off+i] ^ K[i]);
        mu_des_block(skK, blk, out + off);
        for (i = 0; i < 8; i++) out[off+i] ^= W1[i];
    }
    show("E DES_D_K(C^K) ^ W1", out, n);

    /* F: P = DES_D_K(C ^ W1) ^ K */
    for (off = 0; off + 8 <= n; off += 8) {
        for (i = 0; i < 8; i++) blk[i] = (uint8_t)(in[off+i] ^ W1[i]);
        mu_des_block(skK, blk, out + off);
        for (i = 0; i < 8; i++) out[off+i] ^= K[i];
    }
    show("F DES_D_K(C^W1) ^ K", out, n);
    return 0;
}