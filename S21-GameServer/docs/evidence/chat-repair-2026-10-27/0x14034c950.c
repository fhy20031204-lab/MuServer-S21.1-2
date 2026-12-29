// Source: ida_pseudo\GameServer_pseudo\shard_014.json key 0x14034c950
// Hidden C++ exception states: #wind=4
void __fastcall sub_14034C950(__int64 n916916417)
{
  int v2; // ecx
  int v3; // r9d
  int v4; // edx
  size_t Size; // rax
  __int128 *v6; // rdx
  int v7; // ecx
  int v8; // r9d
  __int128 v9; // [rsp+50h] [rbp-29h] BYREF
  size_t Size_1; // [rsp+60h] [rbp-19h]
  unsigned __int64 n0xF; // [rsp+68h] [rbp-11h]
  __int128 *v12; // [rsp+70h] [rbp-9h]
  __int128 v13; // [rsp+80h] [rbp+7h] BYREF
  __m128i si128; // [rsp+90h] [rbp+17h]
  _OWORD v15[2]; // [rsp+A0h] [rbp+27h] BYREF

  if ( n0xEF )
    v2 = *(_DWORD *)(n0xEF + 12);
  else
    v2 = -1;
  if ( v2 == *(unsigned __int16 *)(n916916417 + 10) )
  {
    v13 = 0;
    si128 = _mm_load_si128((const __m128i *)&::Size);
    LOBYTE(v13) = 0;
    v15[0] = 0;
    v15[1] = si128;
    LOBYTE(v15[0]) = 0;
    sub_14001E3E0((void **)&v13, &unk_14055BCDE, 0);
    sub_14001E3E0((void **)v15, &unk_14055BCDD, 0);
    v4 = *(_DWORD *)(n916916417 + 156);
    if ( v4 == -1 )
    {
      sub_1403EB5E0(
        (int)&off_14433FE70,
        *(unsigned __int8 *)(n916916417 + 12),
        *(unsigned __int8 *)(n916916417 + 13),
        *(unsigned __int8 *)(n916916417 + 14),
        *(_WORD *)(n916916417 + 16),
        *(_DWORD *)(n916916417 + 20),
        *(_BYTE *)(n916916417 + 24),
        aS,                                     // "%s"
        n916916417 + 25);
    }
    else
    {
      Size = *(int *)(n916916417 + 160);
      if ( (_DWORD)Size )
      {
        v9 = 0;
        Size_1 = 0;
        n0xF = 0;
        sub_14017B510(&v9, (const void *)(n916916417 + 164), Size);
        v12 = &v9;
        v6 = &v9;
        if ( n0xF > 0xF )
          v6 = (__int128 *)v9;
        sub_14001E3E0((void **)&v13, v6, Size_1);
        sub_14001E500((char **)&v9);
        sub_1403EB7B0(
          v7,
          *(unsigned __int8 *)(n916916417 + 12),
          *(unsigned __int8 *)(n916916417 + 13),
          v8,
          *(_WORD *)(n916916417 + 16),
          *(_DWORD *)(n916916417 + 20),
          *(_BYTE *)(n916916417 + 24),
          *(_DWORD *)(n916916417 + 156),
          (__int64)&v13,
          *(_BYTE *)(n916916417 + 153));
      }
      else
      {
        sub_1403EB7B0(
          0,
          *(unsigned __int8 *)(n916916417 + 12),
          *(unsigned __int8 *)(n916916417 + 13),
          v3,
          *(_WORD *)(n916916417 + 16),
          *(_DWORD *)(n916916417 + 20),
          *(_BYTE *)(n916916417 + 24),
          v4,
          0,
          *(_BYTE *)(n916916417 + 153));
      }
    }
    sub_14001E500((char **)v15);
    sub_14001E500((char **)&v13);
  }
}
