#ifndef MU_CRYPTO_H
#define MU_CRYPTO_H

#include <stdint.h>
#include <stddef.h>

#ifdef __cplusplus
extern "C" {
#endif

/* ------------------------------------------------------------------ *
 * MU Online packet crypto — cross-platform C port.
 *
 * Two layers (matching MUnique/OpenMU, which implements the standard
 * WebZen wire protocol):
 *   - Xor32  : rolling XOR with a 32-byte key. Used as the obfuscation
 *              layer in the client->server direction ("on top of"
 *              SimpleModulus). The default key below is byte-identical
 *              to OpenMU's DefaultKeys.Xor32Key AND to the 32-byte table
 *              statically extracted from eMU EX2101 ChatServer (P+0x99c).
 *   - SimpleModulus : block cipher behind C3/C4 (New variant: 8-byte
 *              decrypted block / 11-byte encrypted block, with a 1-byte
 *              counter). Default server keys from OpenMU are built in.
 *
 * Packet headers:
 *   0xC1 / 0xC3 : 1-byte length field  -> 2-byte header (type + size)
 *   0xC2 / 0xC4 : 2-byte length field  -> 3-byte header (type + size_hi + size_lo)
 *   0xC1 / 0xC2 : unencrypted.  0xC3 / 0xC4 : encrypted (SimpleModulus,
 *              and Xor32 on top for client->server).
 * ------------------------------------------------------------------ */

/* Direction of the packet on the wire. */
#define MU_DIR_SERVER_TO_CLIENT 0   /* S->C : SimpleModulus only            */
#define MU_DIR_CLIENT_TO_SERVER 1   /* C->S : Xor32 layered on SimpleModulus */

/* ---- framing helpers ---- */
int  mu_packet_header_size(uint8_t type);
int  mu_get_packet_size(const uint8_t *p);
void mu_set_packet_size(uint8_t *p, int size);

/* ---- Xor32 (rolling XOR, 32-byte key) ---- */
extern const uint8_t MU_XOR32_DEFAULT_KEY[32];   /* == eMU ChatServer extracted key */

void mu_xor32_encrypt(uint8_t *packet, int len, const uint8_t key[32]);
void mu_xor32_decrypt(uint8_t *packet, int len, const uint8_t key[32]);

/* ---- SimpleModulus (New variant) ---- */
typedef struct {
    uint32_t modulus[4];
    uint32_t xorkey[4];
    uint32_t encrypt[4];
    uint32_t decrypt[4];
} sm_keys_t;

typedef struct {
    sm_keys_t keys;
    uint32_t  ring[4];     /* EncryptionResult */
    uint8_t   input[8];    /* DecryptedBlockSize */
    int       counter;     /* 0..255, New variant */
} sm_ctx_t;

void sm_init_server_decrypt(sm_ctx_t *c); /* server receives from client */
void sm_init_server_encrypt(sm_ctx_t *c); /* server sends to client      */
void sm_init_client_decrypt(sm_ctx_t *c);
void sm_init_client_encrypt(sm_ctx_t *c);

/* block level: enc must be 11 bytes, dec 8 bytes. returns decrypted block size or -1. */
int  sm_decrypt_block(sm_ctx_t *c, const uint8_t enc[11], uint8_t dec[8]);
void sm_encrypt_block(sm_ctx_t *c, int block_size, uint8_t enc[11]);

/* ---- high level packet (C1/C2 pass-through, C3/C4 via SimpleModulus +/- Xor32) ---- */
/* Decrypt in -> out; *out_len receives length. returns out_len or -1 on error. */
int mu_decrypt_packet(const uint8_t *in, int in_len, uint8_t *out, int *out_len,
                      int direction, const uint8_t xor32key[32], sm_ctx_t *sm);
/* Encrypt from in -> out; *out_len receives length. returns out_len or -1. */
int mu_encrypt_packet(const uint8_t *in, int in_len, uint8_t *out, int *out_len,
                      int direction, const uint8_t xor32key[32], sm_ctx_t *sm);

/* ------------------------------------------------------------------ *
 * ChatServer DESX block transform (recovered statically from the
 * unpacked binary; see ChatServer_crypto_analysis.md §9).
 *
 *   K  = 65 f4 ac 3f 71 f2 7b ce   (single DES key, keybuf[8..16])
 *   W1 = 0c b0 66 cc ef 92 8c 5c   (whitening slot 1, keybuf[0..8])
 *   W2 = 00 x 8                    (whitening slot 2, keybuf[16..24], zero)
 *
 * The native context factory (0x14001b0e0) swaps the two whitening slots
 * by direction, so each value is "pre" in one direction and "post" in the
 * other:
 *
 *   encrypt: C = DES_ECB_Encrypt_K(P XOR W1) XOR W2
 *   decrypt: P = DES_ECB_Decrypt_K(C XOR W2) XOR W1
 *
 * With W2 == 0 these reduce to C = DES_ECB_Encrypt_K(P XOR W1) and
 * P = DES_ECB_Decrypt_K(C) XOR W1. Note that W1 is NOT applied on both
 * sides; doing so is self-consistent but does not match the binary.
 *
 * The wrapper (0x14000f5e0) pads content to an 8-byte multiple, runs
 * this transform per block, and strips padding via the trailing
 * pad-count byte: returns len - data[len-1].
 * ------------------------------------------------------------------ */

/* raw single DES. subkeys: 16 x 48-bit (6 bytes each). */
void mu_des_key_schedule(const uint8_t key8[8], uint8_t subkeys[16][6], int decrypt);
void mu_des_block(const uint8_t subkeys[16][6], const uint8_t in8[8], uint8_t out8[8]);

/* ChatServer DESX transform. len must be a positive multiple of 8 (caller
 * pads). In-place (in == out) is supported for both directions.
 * decrypt=0: C = DES_E(P ^ W1) ^ W2 ; decrypt=1: P = DES_D(C ^ W2) ^ W1. */
int mu_desx_transform(const uint8_t *in, uint8_t *out, int len, int decrypt);

#ifdef __cplusplus
}
#endif
#endif /* MU_CRYPTO_H */
