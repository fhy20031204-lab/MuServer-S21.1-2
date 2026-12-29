// Source: ida_pseudo\GameServer_pseudo\shard_016.json key 0x1403eb5e0
__int64 sub_1403EB5E0(int a1, char a2, char a3, int a4, __int16 n255_1, int a6, char a7, char *Format, ...)
{
  unsigned __int64 *p_Options; // rax
  int n255; // edx
  __int16 n255_3; // ax
  __int64 n255_2; // rbx
  __int64 n23000_1; // rax
  __int64 v15; // rcx
  int n23000; // ebx
  __int16 n6; // dx
  char v18; // [rsp+60h] [rbp-248h] BYREF
  unsigned __int8 v19; // [rsp+61h] [rbp-247h]
  char n13; // [rsp+62h] [rbp-246h]
  char v21; // [rsp+63h] [rbp-245h]
  char v22; // [rsp+64h] [rbp-244h]
  __int16 n255_4; // [rsp+66h] [rbp-242h]
  int v24; // [rsp+68h] [rbp-240h]
  char v25; // [rsp+6Ch] [rbp-23Ch]
  _BYTE v26[259]; // [rsp+6Dh] [rbp-23Bh] BYREF
  char Buffer[256]; // [rsp+170h] [rbp-138h] BYREF
  va_list va; // [rsp+2F0h] [rbp+48h] BYREF

  va_start(va, Format);
  j_memset(Buffer, 0, sizeof(Buffer));
  p_Options = (unsigned __int64 *)sub_14017AF30();
  _stdio_common_vsprintf_s(*p_Options, Buffer, 0x100u, Format, nullptr, va);
  n255 = j_strlen(Buffer);
  if ( n255 > 255 )
    n255 = 255;
  v18 = -63;
  v19 = n255 + 17;
  n13 = 13;
  v21 = a2;
  v22 = a3;
  n255_3 = 0;
  if ( n255_1 != 255 )
    n255_3 = n255_1;
  n255_4 = n255_3;
  v24 = a6;
  v25 = a7;
  n255_2 = n255;
  n23000_1 = (__int64)j_memcpy(v26, Buffer, n255);
  v26[n255_2] = 0;
  n23000 = 23000;
  while ( n23000 < 26000 )
  {
    n23000_1 = n23000;
    LOBYTE(v15) = n23000 >= 0
               && (v15 = (__int64)*(&qword_14A0FAE30 + n23000 + 1), *(_DWORD *)(v15 + 24) == 3)
               && ((n6 = *(_WORD *)(v15 + 128), n6 == 1) || n6 == 6)
               && *(char *)(v15 + 30) <= 0
               && !*(_BYTE *)(v15 + 3432);
    if ( (_BYTE)v15 )
    {
      if ( n255_1 != 255 || (n23000_1 = (__int64)*(&qword_14A0FAE30 + n23000 + 1), *(_BYTE *)(n23000_1 + 5732) != 1) )
      {
        n23000_1 = sub_14048E280(v15, (unsigned int)n23000, &v18, v19);
        goto LABEL_20;
      }
      ++n23000;
    }
    else
    {
LABEL_20:
      ++n23000;
    }
  }
  return n23000_1;
}
