#include "mu_crypto.h"
#include <stdio.h>
#include <string.h>

static int failures = 0;
static unsigned long rng_state = 0x12345678UL;

static uint32_t rng(void) { /* xorshift32 */
    rng_state ^= rng_state << 13; rng_state ^= rng_state >> 17;
    rng_state ^= rng_state << 5;  return rng_state;
}

static void hexdump(const char *tag, const uint8_t *b, int n) {
    printf("%-10s ", tag);
    for (int i = 0; i < n; i++) printf("%02X ", b[i]);
    printf("\n");
}

static void check(const char *name, int cond) {
    printf("[%s] %s\n", cond ? "PASS" : "FAIL", name);
    if (!cond) failures++;
}

/* Build a C3 packet: type 0xC3, 1-byte size, payload. Returns total length. */
static int build_c3(uint8_t *p, const uint8_t *payload, int plen) {
    int n = 2 + plen;
    p[0] = 0xC3; p[1] = (uint8_t)n;
    memcpy(p + 2, payload, plen);
    return n;
}

int main(void) {
    /* 1) default key matches the statically extracted eMU ChatServer table */
    const uint8_t extracted[32] = {
        0xAB,0x11,0xCD,0xFE,0x18,0x23,0xC5,0xA3,0xCA,0x33,0xC1,0xCC,0x66,0x67,0x21,0xF3,
        0x32,0x12,0x15,0x35,0x29,0xFF,0xFE,0x1D,0x44,0xEF,0xCD,0x41,0x26,0x3C,0x4E,0x4D
    };
    check("xor32 key == eMU extracted", memcmp(MU_XOR32_DEFAULT_KEY, extracted, 32) == 0);

    /* 2) Xor32 round trip on a C1 packet */
    {
        uint8_t p[64];
        int n = 1 + 1 + 20;
        p[0] = 0xC1; p[1] = (uint8_t)n;
        for (int i = 2; i < n; i++) p[i] = (uint8_t)(rng() & 0xFF);
        uint8_t orig[64]; memcpy(orig, p, n);
        mu_xor32_encrypt(p, n, MU_XOR32_DEFAULT_KEY);
        mu_xor32_decrypt(p, n, MU_XOR32_DEFAULT_KEY);
        check("xor32 C1 round-trip", memcmp(orig, p, n) == 0);
    }

    /* 3) SimpleModulus block round trip — matching key pairs.
     *    server_encrypt <-> client_decrypt  (and client_encrypt <-> server_decrypt) */
    {
        int ok = 1;
        sm_ctx_t enc, dec;
        sm_init_server_encrypt(&enc);
        sm_init_client_decrypt(&dec);
        for (int t = 0; t < 5000; t++) {
            uint8_t in[8], out[11], back[8];
            int bs = 1 + (int)(rng() % 8);
            memset(in, 0, 8);
            for (int i = 0; i < bs; i++) in[i] = (uint8_t)(rng() & 0xFF);
            memcpy(enc.input, in, 8);
            sm_encrypt_block(&enc, bs, out);
            int r = sm_decrypt_block(&dec, out, back);
            if (r != bs || memcmp(in, back, bs) != 0) { ok = 0; break; }
        }
        check("simplemondulus block round-trip Senc/Cdec (5000)", ok);

        sm_init_client_encrypt(&enc);
        sm_init_server_decrypt(&dec);
        ok = 1;
        for (int t = 0; t < 5000; t++) {
            uint8_t in[8], out[11], back[8];
            int bs = 1 + (int)(rng() % 8);
            memset(in, 0, 8);
            for (int i = 0; i < bs; i++) in[i] = (uint8_t)(rng() & 0xFF);
            memcpy(enc.input, in, 8);
            sm_encrypt_block(&enc, bs, out);
            int r = sm_decrypt_block(&dec, out, back);
            if (r != bs || memcmp(in, back, bs) != 0) { ok = 0; break; }
        }
        check("simplemondulus block round-trip Cenc/Sdec (5000)", ok);
    }

    /* 4) High-level S->C (server_encrypt + client_decrypt, SimpleModulus only) */
    {
        uint8_t in[256], out[512], back[512]; int out_len, back_len;
        sm_ctx_t enc, dec;
        sm_init_server_encrypt(&enc);
        sm_init_client_decrypt(&dec);
        const char *msg = "Hello from the ChatServer relay!";
        int n = build_c3(in, (const uint8_t *)msg, (int)strlen(msg));
        uint8_t orig[256]; memcpy(orig, in, n);
        mu_encrypt_packet(in, n, out, &out_len, MU_DIR_SERVER_TO_CLIENT, MU_XOR32_DEFAULT_KEY, &enc);
        check("S->C encrypt produced C3", out[0] == 0xC3);
        int dec_len = mu_decrypt_packet(out, out_len, back, &back_len, MU_DIR_SERVER_TO_CLIENT, MU_XOR32_DEFAULT_KEY, &dec);
        check("S->C decrypt length", dec_len == n);
        check("S->C round-trip content", dec_len == n && memcmp(back, orig, n) == 0);
    }

    /* 5) High-level C->S (client_encrypt + server_decrypt, SimpleModulus + Xor32) */
    {
        uint8_t in[256], out[512], back[512]; int out_len, back_len;
        sm_ctx_t enc, dec;
        sm_init_client_encrypt(&enc);
        sm_init_server_decrypt(&dec);
        const char *msg = "Client chat message payload 1234567890";
        int n = build_c3(in, (const uint8_t *)msg, (int)strlen(msg));
        uint8_t orig[256]; memcpy(orig, in, n);
        mu_encrypt_packet(in, n, out, &out_len, MU_DIR_CLIENT_TO_SERVER, MU_XOR32_DEFAULT_KEY, &enc);
        check("C->S encrypt produced C3", out[0] == 0xC3);
        int dec_len = mu_decrypt_packet(out, out_len, back, &back_len, MU_DIR_CLIENT_TO_SERVER, MU_XOR32_DEFAULT_KEY, &dec);
        check("C->S round-trip content", dec_len == n && memcmp(back, orig, n) == 0);
    }

    /* 6) Counter progression across many C->S packets */
    {
        sm_ctx_t enc, dec;
        sm_init_client_encrypt(&enc);
        sm_init_server_decrypt(&dec);
        int ok = 1;
        for (int t = 0; t < 256; t++) {
            uint8_t in[64], out[128], back[128]; int out_len, back_len;
            int plen = 1 + (int)(rng() % 50);
            uint8_t payload[62];
            for (int i = 0; i < plen; i++) payload[i] = (uint8_t)(rng() & 0xFF);
            int n = build_c3(in, payload, plen);
            uint8_t orig[64]; memcpy(orig, in, n);
            mu_encrypt_packet(in, n, out, &out_len, MU_DIR_CLIENT_TO_SERVER, MU_XOR32_DEFAULT_KEY, &enc);
            int dl = mu_decrypt_packet(out, out_len, back, &back_len, MU_DIR_CLIENT_TO_SERVER, MU_XOR32_DEFAULT_KEY, &dec);
            if (dl != n || memcmp(back, orig, n) != 0) {
                ok = 0; hexdump("expect", orig, n); hexdump("got", back, dl); break;
            }
        }
        check("C->S counter progression (256 pkts)", ok);
    }

    /* 7) DES known-answer test (FIPS classic vector) */
    {
        uint8_t key[8]  = {0x13,0x34,0x57,0x79,0x9B,0xBC,0xDF,0xF1};
        uint8_t pt[8]   = {0x01,0x23,0x45,0x67,0x89,0xAB,0xCD,0xEF};
        uint8_t expect[8] = {0x85,0xE8,0x13,0x54,0x0F,0x0A,0xB4,0x05};
        uint8_t sk[16][6], ct[8], back[8];
        memset(sk, 0, sizeof(sk));
        mu_des_key_schedule(key, sk, 0);
        mu_des_block(sk, pt, ct);
        check("DES known vector (133457799BBCDFF1)", memcmp(ct, expect, 8) == 0);
        memset(sk, 0, sizeof(sk));
        mu_des_key_schedule(key, sk, 1);
        mu_des_block(sk, ct, back);
        check("DES decrypt vector round-trip", memcmp(back, pt, 8) == 0);
    }

    /* 8) ChatServer DESX transform: known-answer vector + round-trip + in-place.
     *    K = 65F4AC3F71F27BCE, W1 = 0CB066CCEF928C5C, W2 = 00 x 8.
     *    Native ctx factory swaps the whitening slots by direction:
     *      C = DES_E(P ^ W1) ^ W2,  P = DES_D(C ^ W2) ^ W1.
     *    Vector verified with OpenSSL DES and a live A/B probe against the
     *    original ChatServer (C3 frames byte-identical). */
    {
        uint8_t pt[8]       = {0x00,0x11,0x22,0x33,0x44,0x55,0x66,0x77};
        uint8_t ct_expect[8]= {0x92,0x3C,0x89,0xD7,0xE3,0xC0,0xCD,0x86};
        uint8_t ct_wrong[8] = {0xB7,0x8A,0x58,0x1E,0x96,0x17,0xA4,0xCB};
        uint8_t ct[8], back[8], tmp[8];
        int r;

        r = mu_desx_transform(pt, ct, 8, 0);
        check("DESX encrypt KAT (0011223344556677 -> 923C89D7E3C0CD86)",
              r == 8 && memcmp(ct, ct_expect, 8) == 0);
        check("DESX encrypt KAT != old W1-both-sides B78A581E9617A4CB",
              memcmp(ct, ct_wrong, 8) != 0);

        r = mu_desx_transform(ct_expect, back, 8, 1);
        check("DESX decrypt KAT (923C89D7E3C0CD86 -> 0011223344556677)",
              r == 8 && memcmp(back, pt, 8) == 0);

        memcpy(tmp, pt, 8);                       /* in-place on the KAT block */
        mu_desx_transform(tmp, tmp, 8, 0);
        check("DESX KAT in-place encrypt", memcmp(tmp, ct_expect, 8) == 0);
        mu_desx_transform(tmp, tmp, 8, 1);
        check("DESX KAT in-place decrypt", memcmp(tmp, pt, 8) == 0);

        check("DESX rejects len=0", mu_desx_transform(pt, ct, 0, 0) == -1);
        check("DESX rejects len not multiple of 8",
              mu_desx_transform(pt, ct, 12, 0) == -1);
    }
    {
        uint8_t in[64], out[64], back[64], ref[64];
        int i, n = 32; /* 4 blocks */
        for (i = 0; i < n; i++) in[i] = (uint8_t)(rng() & 0xFF);
        mu_desx_transform(in, out, n, 0);           /* encrypt */
        mu_desx_transform(out, back, n, 1);         /* decrypt */
        check("DESX round-trip (32B, 4 blocks)", memcmp(in, back, n) == 0);

        memcpy(ref, in, n);                          /* in-place on same buffer */
        mu_desx_transform(ref, ref, n, 0);
        mu_desx_transform(ref, ref, n, 1);
        check("DESX in-place round-trip", memcmp(ref, in, n) == 0);
    }

    printf("\n%s (%d failures)\n", failures == 0 ? "ALL TESTS PASSED" : "SOME TESTS FAILED", failures);
    return failures == 0 ? 0 : 1;
}
