#include "mu_crypto.h"
#include <string.h>
#include <stdlib.h>

/* ===================== framing ===================== */
int mu_packet_header_size(uint8_t type) {
    /* C1/C3: 1-byte length field => 2-byte header; C2/C4: 2-byte => 3-byte. */
    return (type == 0xC2 || type == 0xC4) ? 3 : 2;
}

int mu_get_packet_size(const uint8_t *p) {
    uint8_t type = p[0];
    if (type == 0xC1 || type == 0xC3) return p[1];
    return (p[1] << 8) | p[2];
}

void mu_set_packet_size(uint8_t *p, int size) {
    uint8_t type = p[0];
    if (type == 0xC1 || type == 0xC3) p[1] = (uint8_t)size;
    else { p[1] = (uint8_t)((size >> 8) & 0xFF); p[2] = (uint8_t)(size & 0xFF); }
}

/* ===================== Xor32 ===================== */
/* Default key == OpenMU DefaultKeys.Xor32Key == eMU EX2101 ChatServer @ P+0x99c */
const uint8_t MU_XOR32_DEFAULT_KEY[32] = {
    0xAB,0x11,0xCD,0xFE,0x18,0x23,0xC5,0xA3,0xCA,0x33,0xC1,0xCC,0x66,0x67,0x21,0xF3,
    0x32,0x12,0x15,0x35,0x29,0xFF,0xFE,0x1D,0x44,0xEF,0xCD,0x41,0x26,0x3C,0x4E,0x4D
};

void mu_xor32_encrypt(uint8_t *packet, int len, const uint8_t key[32]) {
    int hs = mu_packet_header_size(packet[0]);
    for (int i = hs + 1; i < len; i++)
        packet[i] = (uint8_t)(packet[i] ^ packet[i - 1] ^ key[i % 32]);
}

void mu_xor32_decrypt(uint8_t *packet, int len, const uint8_t key[32]) {
    int hs = mu_packet_header_size(packet[0]);
    for (int i = len - 1; i > hs; i--)
        packet[i] = (uint8_t)(packet[i] ^ packet[i - 1] ^ key[i % 32]);
}

/* ===================== SimpleModulus (New variant) ===================== */
#define SM_BITS_PER_VALUE 18
#define SM_BLOCK_SIZE_XOR_KEY 0x3D
#define SM_BLOCK_CHECKSUM_XOR_KEY 0xF8
#define SM_DEC_BLOCK 8
#define SM_ENC_BLOCK 11

static int sm_byte_off(int i) { return (i * SM_BITS_PER_VALUE) / 8; }
static int sm_bit_off(int i)  { return (i * SM_BITS_PER_VALUE) % 8; }
static int sm_first_mask(int i){ return 0xFF >> sm_bit_off(i); }

/* Replicates OpenMU's GetRemainderBitMask. C# masks its shift counts to 5 bits,
 * so we do the same to avoid C undefined behaviour on shift counts >= 32 / < 0. */
static int sm_rem_mask(int i) {
    int bo = sm_bit_off(i);
    int a = (0xFF << ((6 - bo) & 0x1F)) & 0xFF;
    int b = (0xFF << ((8 - bo) & 0x1F)) & 0xFF;
    return a - b;
}

static uint16_t rd_le16(const uint8_t *p) { return (uint16_t)(p[0] | (p[1] << 8)); }
static void     wr_le16(uint8_t *p, uint16_t v) { p[0] = (uint8_t)(v & 0xFF); p[1] = (uint8_t)((v >> 8) & 0xFF); }

/* Read one 18-bit EncryptionResult value from the 11-byte encrypted block. */
static uint32_t sm_read_input(const uint8_t *buf, int i) {
    int bo = sm_bit_off(i);
    int byteOff = sm_byte_off(i);
    int firstMask = sm_first_mask(i);
    uint32_t result = 0;
    result += (uint32_t)((buf[byteOff++] & firstMask) << (24 + bo));
    result += (uint32_t)(buf[byteOff++] << (16 + bo));
    result += (uint32_t)((buf[byteOff] & (0xFF << ((8 - bo) & 0x1F))) << (8 + bo));
    result = __builtin_bswap32(result);
    int rmask = sm_rem_mask(i);
    uint8_t rem = (uint8_t)(buf[byteOff] & rmask);
    result += (uint32_t)((rem << 16) >> ((6 - bo) & 0x1F));
    return result;
}

/* Write one 18-bit EncryptionResult value into the 11-byte encrypted block. */
static void sm_write_result(uint8_t *buf, int i, uint32_t val) {
    int bo = sm_bit_off(i);
    int byteOff = sm_byte_off(i);
    int firstMask = sm_first_mask(i);
    uint32_t swapped = __builtin_bswap32(val);
    buf[byteOff++] |= (uint8_t)((swapped >> (24 + bo)) & firstMask);
    buf[byteOff++]  = (uint8_t)(swapped >> (16 + bo));
    buf[byteOff]    = (uint8_t)((swapped >> (8 + bo)) & (0xFF << ((8 - bo) & 0x1F)));
    int rmask = sm_rem_mask(i);
    uint32_t rem = (val >> 16) << ((6 - bo) & 0x1F);
    buf[byteOff] |= (uint8_t)(rem & rmask);
}

static void sm_encrypt_content(sm_ctx_t *c) {
    const sm_keys_t *k = &c->keys;
    uint16_t input[4];
    for (int i = 0; i < 4; i++) input[i] = rd_le16(&c->input[2 * i]);
    c->ring[0] = ((k->xorkey[0] ^ input[0]) * k->encrypt[0]) % k->modulus[0];
    for (int i = 1; i < 4; i++)
        c->ring[i] = ((k->xorkey[i] ^ (input[i] ^ (c->ring[i - 1] & 0xFFFF))) * k->encrypt[i]) % k->modulus[i];
    for (int i = 0; i < 3; i++)
        c->ring[i] = c->ring[i] ^ k->xorkey[i] ^ (c->ring[i + 1] & 0xFFFF);
}

static void sm_decrypt_content(sm_ctx_t *c, uint8_t *out) {
    const sm_keys_t *k = &c->keys;
    for (int i = 3; i > 0; i--)
        c->ring[i - 1] = c->ring[i - 1] ^ k->xorkey[i - 1] ^ (c->ring[i] & 0xFFFF);
    for (int i = 0; i < 4; i++) {
        uint32_t r = k->xorkey[i] ^ ((c->ring[i] * k->decrypt[i]) % k->modulus[i]);
        if (i > 0) r ^= (c->ring[i - 1] & 0xFFFF);
        wr_le16(&out[2 * i], (uint16_t)r);
    }
}

int sm_decrypt_block(sm_ctx_t *c, const uint8_t enc[11], uint8_t dec[8]) {
    for (int i = 0; i < 4; i++) c->ring[i] = sm_read_input(enc, i);
    sm_decrypt_content(c, dec);
    uint8_t bsize = (uint8_t)(enc[9] ^ enc[10] ^ SM_BLOCK_SIZE_XOR_KEY);
    if (bsize > SM_DEC_BLOCK) return -1;
    uint8_t cs = SM_BLOCK_CHECKSUM_XOR_KEY;
    for (int i = 0; i < SM_DEC_BLOCK; i++) cs ^= dec[i];
    if (enc[10] != cs) return -1;
    return bsize;
}

void sm_encrypt_block(sm_ctx_t *c, int block_size, uint8_t enc[11]) {
    memset(enc, 0, SM_ENC_BLOCK);
    sm_encrypt_content(c);
    for (int i = 0; i < 4; i++) sm_write_result(enc, i, c->ring[i]);
    uint8_t size = (uint8_t)(block_size ^ SM_BLOCK_SIZE_XOR_KEY);
    uint8_t cs = SM_BLOCK_CHECKSUM_XOR_KEY;
    for (int i = 0; i < block_size; i++) cs ^= c->input[i];
    size ^= cs;
    enc[9] = size;
    enc[10] = cs;
}

/* ---- key initialisers (OpenMU defaults) ---- */
void sm_init_server_decrypt(sm_ctx_t *c) {
    static const uint32_t d[12] = {128079,164742,70235,106898,31544,2047,57011,10183,48413,46165,15171,37433};
    memcpy(c->keys.modulus, d,     4 * sizeof(uint32_t));
    memcpy(c->keys.decrypt, d + 4, 4 * sizeof(uint32_t));
    memcpy(c->keys.xorkey,  d + 8, 4 * sizeof(uint32_t));
    memset(c->keys.encrypt, 0,     4 * sizeof(uint32_t));
    c->counter = 0;
}
void sm_init_server_encrypt(sm_ctx_t *c) {
    static const uint32_t e[12] = {73326,109989,98843,171058,13169,19036,35482,29587,62004,64409,35374,64599};
    memcpy(c->keys.modulus, e,     4 * sizeof(uint32_t));
    memcpy(c->keys.encrypt, e + 4, 4 * sizeof(uint32_t));
    memcpy(c->keys.xorkey,  e + 8, 4 * sizeof(uint32_t));
    memset(c->keys.decrypt, 0,     4 * sizeof(uint32_t));
    c->counter = 0;
}
void sm_init_client_decrypt(sm_ctx_t *c) {
    static const uint32_t d[12] = {73326,109989,98843,171058,18035,30340,24701,11141,62004,64409,35374,64599};
    memcpy(c->keys.modulus, d,     4 * sizeof(uint32_t));
    memcpy(c->keys.decrypt, d + 4, 4 * sizeof(uint32_t));
    memcpy(c->keys.xorkey,  d + 8, 4 * sizeof(uint32_t));
    memset(c->keys.encrypt, 0,     4 * sizeof(uint32_t));
    c->counter = 0;
}
void sm_init_client_encrypt(sm_ctx_t *c) {
    static const uint32_t e[12] = {128079,164742,70235,106898,23489,11911,19816,13647,48413,46165,15171,37433};
    memcpy(c->keys.modulus, e,     4 * sizeof(uint32_t));
    memcpy(c->keys.encrypt, e + 4, 4 * sizeof(uint32_t));
    memcpy(c->keys.xorkey,  e + 8, 4 * sizeof(uint32_t));
    memset(c->keys.decrypt, 0,     4 * sizeof(uint32_t));
    c->counter = 0;
}

/* ===================== high-level packet ===================== */
int mu_decrypt_packet(const uint8_t *in, int in_len, uint8_t *out, int *out_len,
                      int direction, const uint8_t xor32key[32], sm_ctx_t *sm) {
    if (in[0] < 0xC3) { memcpy(out, in, in_len); *out_len = in_len; return in_len; }

    memcpy(out, in, in_len);
    if (direction == MU_DIR_CLIENT_TO_SERVER)
        mu_xor32_decrypt(out, in_len, xor32key);

    int headerSize  = mu_packet_header_size(out[0]);
    int contentSize = mu_get_packet_size(out) - headerSize;
    if (contentSize <= 0 || (contentSize % SM_ENC_BLOCK) != 0) return -1;

    /* Decrypt each 11-byte encrypted block into a scratch buffer, then drop the
     * leading counter byte (verified + consumed by the counter check). */
    uint8_t *tmp = (uint8_t *)malloc((size_t)contentSize);
    if (!tmp) return -1;
    int total = 0;
    for (int off = headerSize; off < headerSize + contentSize; off += SM_ENC_BLOCK) {
        uint8_t dec[SM_DEC_BLOCK];
        int bs = sm_decrypt_block(sm, out + off, dec);
        if (bs < 0) { free(tmp); return -1; }
        if (total == 0 && dec[0] != (uint8_t)sm->counter) { free(tmp); return -1; }
        memcpy(tmp + total, dec, (size_t)bs);
        total += bs;
    }
    sm->counter = (sm->counter + 1) & 0xFF;

    uint8_t type = out[0];
    int payloadLen = total - 1;
    memmove(out + headerSize, tmp + 1, (size_t)payloadLen); /* tmp[0] = counter, dropped */
    free(tmp);
    int newSize = headerSize + payloadLen;
    out[0] = type;
    mu_set_packet_size(out, newSize);
    *out_len = newSize;
    return newSize;
}

int mu_encrypt_packet(const uint8_t *in, int in_len, uint8_t *out, int *out_len,
                      int direction, const uint8_t xor32key[32], sm_ctx_t *sm) {
    if (in[0] < 0xC3) { memcpy(out, in, in_len); *out_len = in_len; return in_len; }

    int headerSize  = mu_packet_header_size(in[0]);
    int contentSize = in_len - headerSize;
    int totalContent = contentSize + 1; /* + counter */
    int blocks = (totalContent + SM_DEC_BLOCK - 1) / SM_DEC_BLOCK;
    int encContentSize = blocks * SM_ENC_BLOCK;
    int newSize = headerSize + encContentSize;

    memcpy(out, in, headerSize);
    out[0] = (in[0] == 0xC1) ? 0xC3 : (in[0] == 0xC2) ? 0xC4 : in[0];

    int srcOff = headerSize, dstOff = headerSize, remaining = totalContent, first = 1;
    while (remaining > 0) {
        int take = (remaining < SM_DEC_BLOCK) ? remaining : SM_DEC_BLOCK;
        memset(sm->input, 0, SM_DEC_BLOCK);
        if (first) {
            sm->input[0] = (uint8_t)sm->counter;
            int n = take - 1;
            if (n > contentSize) n = contentSize;
            memcpy(sm->input + 1, in + srcOff, n);
            srcOff += n;
            remaining -= take;
            first = 0;
        } else {
            memcpy(sm->input, in + srcOff, take);
            srcOff += take;
            remaining -= take;
        }
        sm_encrypt_block(sm, take, out + dstOff);
        dstOff += SM_ENC_BLOCK;
    }
    sm->counter = (sm->counter + 1) & 0xFF;
    mu_set_packet_size(out, newSize);
    *out_len = newSize;
    if (direction == MU_DIR_CLIENT_TO_SERVER)
        mu_xor32_encrypt(out, newSize, xor32key);
    return newSize;
}

/* ===================== ChatServer DESX (recovered) ===================== */
/* Standard DES tables (1-based bit positions, FIPS 46 / Crypto++ layout). */
static const uint8_t DES_IP[64] = {
    58,50,42,34,26,18,10,2, 60,52,44,36,28,20,12,4,
    62,54,46,38,30,22,14,6, 64,56,48,40,32,24,16,8,
    57,49,41,33,25,17, 9,1, 59,51,43,35,27,19,11,3,
    61,53,45,37,29,21,13,5, 63,55,47,39,31,23,15,7
};
static const uint8_t DES_FP[64] = {
    40,8,48,16,56,24,64,32, 39,7,47,15,55,23,63,31,
    38,6,46,14,54,22,62,30, 37,5,45,13,53,21,61,29,
    36,4,44,12,52,20,60,28, 35,3,43,11,51,19,59,27,
    34,2,42,10,50,18,58,26, 33,1,41, 9,49,17,57,25
};
static const uint8_t DES_E[48] = {
    32, 1, 2, 3, 4, 5,  4, 5, 6, 7, 8, 9,
     8, 9,10,11,12,13, 12,13,14,15,16,17,
    16,17,18,19,20,21, 20,21,22,23,24,25,
    24,25,26,27,28,29, 28,29,30,31,32, 1
};
static const uint8_t DES_P[32] = {
    16, 7,20,21,29,12,28,17,  1,15,23,26, 5,18,31,10,
     2, 8,24,14,32,27, 3, 9, 19,13,30, 6,22,11, 4,25
};
static const uint8_t DES_S[8][64] = {
    {14, 4,13, 1, 2,15,11, 8, 3,10, 6,12, 5, 9, 0, 7,
      0,15, 7, 4,14, 2,13, 1,10, 6,12,11, 9, 5, 3, 8,
      4, 1,14, 8,13, 6, 2,11,15,12, 9, 7, 3,10, 5, 0,
     15,12, 8, 2, 4, 9, 1, 7, 5,11, 3,14,10, 0, 6,13},
    {15, 1, 8,14, 6,11, 3, 4, 9, 7, 2,13,12, 0, 5,10,
      3,13, 4, 7,15, 2, 8,14,12, 0, 1,10, 6, 9,11, 5,
      0,14, 7,11,10, 4,13, 1, 5, 8,12, 6, 9, 3, 2,15,
     13, 8,10, 1, 3,15, 4, 2,11, 6, 7,12, 0, 5,14, 9},
    {10, 0, 9,14, 6, 3,15, 5, 1,13,12, 7,11, 4, 2, 8,
     13, 7, 0, 9, 3, 4, 6,10, 2, 8, 5,14,12,11,15, 1,
     13, 6, 4, 9, 8,15, 3, 0,11, 1, 2,12, 5,10,14, 7,
      1,10,13, 0, 6, 9, 8, 7, 4,15,14, 3,11, 5, 2,12},
    { 7,13,14, 3, 0, 6, 9,10, 1, 2, 8, 5,11,12, 4,15,
     13, 8,11, 5, 6,15, 0, 3, 4, 7, 2,12, 1,10,14, 9,
     10, 6, 9, 0,12,11, 7,13,15, 1, 3,14, 5, 2, 8, 4,
      3,15, 0, 6,10, 1,13, 8, 9, 4, 5,11,12, 7, 2,14},
    { 2,12, 4, 1, 7,10,11, 6, 8, 5, 3,15,13, 0,14, 9,
     14,11, 2,12, 4, 7,13, 1, 5, 0,15,10, 3, 9, 8, 6,
      4, 2, 1,11,10,13, 7, 8,15, 9,12, 5, 6, 3, 0,14,
     11, 8,12, 7, 1,14, 2,13, 6,15, 0, 9,10, 4, 5, 3},
    {12, 1,10,15, 9, 2, 6, 8, 0,13, 3, 4,14, 7, 5,11,
     10,15, 4, 2, 7,12, 9, 5, 6, 1,13,14, 0,11, 3, 8,
      9,14,15, 5, 2, 8,12, 3, 7, 0, 4,10, 1,13,11, 6,
      4, 3, 2,12, 9, 5,15,10,11,14, 1, 7, 6, 0, 8,13},
    { 4,11, 2,14,15, 0, 8,13, 3,12, 9, 7, 5,10, 6, 1,
     13, 0,11, 7, 4, 9, 1,10,14, 3, 5,12, 2,15, 8, 6,
      1, 4,11,13,12, 3, 7,14,10,15, 6, 8, 0, 5, 9, 2,
      6,11,13, 8, 1, 4,10, 7, 9, 5, 0,15,14, 2, 3,12},
    {13, 2, 8, 4, 6,15,11, 1,10, 9, 3,14, 5, 0,12, 7,
      1,15,13, 8,10, 3, 7, 4,12, 5, 6,11, 0,14, 9, 2,
      7,11, 4, 1, 9,12,14, 2, 0, 6,10,13,15, 3, 5, 8,
      2, 1,14, 7, 4,10, 8,13,15,12, 9, 0, 3, 5, 6,11}
};
static const uint8_t DES_PC1[56] = {
    57,49,41,33,25,17, 9,  1,58,50,42,34,26,18,
    10, 2,59,51,43,35,27, 19,11, 3,60,52,44,36,
    63,55,47,39,31,23,15,  7,62,54,46,38,30,22,
    14, 6,61,53,45,37,29, 21,13, 5,28,20,12, 4
};
static const uint8_t DES_PC2[48] = {
    14,17,11,24, 1, 5, 3,28,15, 6,21,10,
    23,19,12, 4,26, 8,16, 7,27,20,13, 2,
    41,52,31,37,47,55,30,40,51,45,33,48,
    44,49,39,56,34,53,46,42,50,36,29,32
};
static const uint8_t DES_SHIFTS[16] = {1,1,2,2,2,2,2,2,1,2,2,2,2,2,2,1};

/* Fixed material from init 0x14000f9c0 / ctx factory 0x14001b0e0.
 * The ctx factory swaps the two whitening slots according to direction, so a
 * given value is "pre" in one direction and "post" in the other:
 *   encrypt: pre-whiten W1, DES-ECB encrypt, post-whiten W2
 *   decrypt: pre-whiten W2, DES-ECB decrypt, post-whiten W1             */
static const uint8_t MU_DESX_DES_KEY[8] = {0x65,0xf4,0xac,0x3f,0x71,0xf2,0x7b,0xce};
static const uint8_t MU_DESX_W1[8]      = {0x0c,0xb0,0x66,0xcc,0xef,0x92,0x8c,0x5c};
static const uint8_t MU_DESX_W2[8]      = {0,0,0,0,0,0,0,0};   /* zero in this build */

static uint64_t des_getbit(const uint8_t *b, int pos1) { /* 1-based, MSB-first */
    return (b[(pos1 - 1) >> 3] >> (7 - ((pos1 - 1) & 7))) & 1;
}

void mu_des_key_schedule(const uint8_t key8[8], uint8_t subkeys[16][6], int decrypt) {
    uint8_t cd[56], tmp[56];
    int i, r, j;
    for (i = 0; i < 56; i++) cd[i] = (uint8_t)des_getbit(key8, DES_PC1[i]);
    for (r = 0; r < 16; r++) {
        int s = DES_SHIFTS[r];
        for (j = 0; j < 28; j++) {
            tmp[j]      = cd[(j + s) % 28];
            tmp[j + 28] = cd[28 + ((j + s) % 28)];
        }
        for (j = 0; j < 56; j++) cd[j] = tmp[j];
        for (j = 0; j < 48; j++) {
            int bit = cd[DES_PC2[j] - 1];   /* cd is an array of 56 bools, 1-based via PC2 */
            int idx = decrypt ? (15 - r) : r;
            subkeys[idx][j >> 3] |= (uint8_t)(bit << (7 - (j & 7)));
        }
    }
}

static uint32_t des_feistel(uint32_t r32, const uint8_t sk[6]) {
    uint8_t e[6];
    uint32_t out = 0, p = 0;
    int i, k;
    for (i = 0; i < 48; i++) {
        int bit = (int)((r32 >> (32 - DES_E[i])) & 1);
        e[i >> 3] = (uint8_t)((e[i >> 3] << 1) | bit);
    }
    for (i = 0; i < 6; i++) e[i] ^= sk[i];
    for (i = 0; i < 8; i++) {
        int b6[6], row, col, v, base = i * 6;
        for (k = 0; k < 6; k++) {
            b6[k] = (e[base >> 3] >> (7 - (base & 7))) & 1;
            base++;
        }
        row = (b6[0] << 1) | b6[5];
        col = (b6[1] << 3) | (b6[2] << 2) | (b6[3] << 1) | b6[4];
        v = DES_S[i][row * 16 + col];
        out |= (uint32_t)v << (28 - 4 * i);
    }
    for (i = 0; i < 32; i++) {
        uint32_t bit = (out >> (32 - DES_P[i])) & 1;
        p |= bit << (31 - i);
    }
    return p;
}

void mu_des_block(const uint8_t subkeys[16][6], const uint8_t in8[8], uint8_t out8[8]) {
    uint64_t b = 0;
    uint32_t l = 0, r = 0;
    int i;
    for (i = 0; i < 64; i++) b = (b << 1) | des_getbit(in8, DES_IP[i]);
    l = (uint32_t)(b >> 32);
    r = (uint32_t)b;
    for (i = 0; i < 16; i++) {
        uint32_t t = l ^ des_feistel(r, subkeys[i]);
        l = r;
        r = t;
    }
    b = ((uint64_t)r << 32) | l;             /* pre-output = R16 || L16 */
    for (i = 0; i < 64; i++) {
        uint64_t bit = (b >> (64 - DES_FP[i])) & 1;
        out8[i >> 3] = (uint8_t)((out8[i >> 3] << 1) | bit);
    }
}

int mu_desx_transform(const uint8_t *in, uint8_t *out, int len, int decrypt) {
    uint8_t subkeys[16][6];
    /* Optional slots by direction (native ctx setup swaps them):
     *   encrypt: C = DES_enc_K(P ^ W1) ^ W2
     *   decrypt: P = DES_dec_K(C ^ W2) ^ W1                        */
    const uint8_t *w_pre  = decrypt ? MU_DESX_W2 : MU_DESX_W1;
    const uint8_t *w_post = decrypt ? MU_DESX_W1 : MU_DESX_W2;
    int off, i;
    if (len <= 0 || (len & 7) != 0) return -1;
    memset(subkeys, 0, sizeof(subkeys));
    mu_des_key_schedule(MU_DESX_DES_KEY, subkeys, decrypt);
    for (off = 0; off + 8 <= len; off += 8) {
        uint8_t blk[8];
        for (i = 0; i < 8; i++) blk[i] = (uint8_t)(in[off + i] ^ w_pre[i]);
        mu_des_block(subkeys, blk, out + off);
        for (i = 0; i < 8; i++) out[off + i] ^= w_post[i];
    }
    return len;
}
