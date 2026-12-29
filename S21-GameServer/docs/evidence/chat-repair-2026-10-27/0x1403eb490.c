// Source: ida_pseudo\GameServer_pseudo\shard_016.json key 0x1403eb490
__int64 sub_1403EB490(
        int a1,
        unsigned int a2,
        char a3,
        char a4,
        int a5,
        __int16 a6,
        int a7,
        char a8,
        char *Format,
        ...)
{
  unsigned __int64 *p_Options; // rax
  int n255; // r8d
  __int64 n255_1; // rbx
  __int64 v15; // rcx
  char v17; // [rsp+50h] [rbp-248h] BYREF
  unsigned __int8 v18; // [rsp+51h] [rbp-247h]
  char n13; // [rsp+52h] [rbp-246h]
  char v20; // [rsp+53h] [rbp-245h]
  char v21; // [rsp+54h] [rbp-244h]
  __int16 v22; // [rsp+56h] [rbp-242h]
  int v23; // [rsp+58h] [rbp-240h]
  char v24; // [rsp+5Ch] [rbp-23Ch]
  _BYTE v25[259]; // [rsp+5Dh] [rbp-23Bh] BYREF
  char Buffer[256]; // [rsp+160h] [rbp-138h] BYREF
  va_list va; // [rsp+2E8h] [rbp+50h] BYREF

  va_start(va, Format);
  j_memset(Buffer, 0, sizeof(Buffer));
  p_Options = (unsigned __int64 *)sub_14017AF30();
  _stdio_common_vsprintf_s(*p_Options, Buffer, 0x100u, Format, nullptr, va);
  n255 = j_strlen(Buffer);
  if ( n255 > 255 )
    n255 = 255;
  v17 = -63;
  v18 = n255 + 17;
  n13 = 13;
  v20 = a3;
  v21 = a4;
  v22 = a6;
  v23 = a7;
  v24 = a8;
  n255_1 = n255;
  j_memcpy(v25, Buffer, n255);
  v25[n255_1] = 0;
  return sub_14048E280(v15, a2, &v17, v18);
}
