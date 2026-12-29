#ifndef MSVC_SHIM_H
#define MSVC_SHIM_H
#if defined(_MSC_VER) && !defined(__clang__)
#include <stdlib.h>
#define __builtin_bswap32(x) _byteswap_ulong(x)
#define __builtin_bswap64(x) _byteswap_uint64(x)
#endif
#endif