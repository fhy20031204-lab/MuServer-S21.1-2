// 0x140390730  (shard_015.json, 一手伪码直出 2026-10-30 第六轮)
bool __fastcall sub_140390730(__int64 a1, __int64 a2, __int64 a3, unsigned int n0xB)
{
  __int64 n0x2BFF; // r10
  __int64 n0xB_1; // r11
  int n0xB_2; // ebx
  __int64 v7; // rax
  __int64 v8; // r9
  __int64 v9; // rdi
  unsigned __int64 n0x37; // rcx
  unsigned __int64 n0x37_1; // rax
  void ***v12; // rcx
  __int64 n0x10; // r9
  int v14; // ecx
  int n9802; // ecx
  __int64 v17; // rcx
  unsigned __int16 n0x2BFF_1; // r9
  __int16 n2063; // ax
  __int64 v20; // rcx
  unsigned __int16 n0x2BFF_2; // r9
  unsigned __int64 n97; // rcx
  __int16 n6658; // cx
  __int64 v24; // r9
  unsigned __int64 n0x2BFF_3; // rax
  __int64 v26; // rcx
  unsigned __int64 n0x2BFF_4; // rax
  __int64 v28; // rcx
  __int64 v29; // rdx
  __int64 v30; // rcx
  unsigned __int16 n0x2BFF_5; // ax

  n0x2BFF = *(__int16 *)(a3 + 6);
  n0xB_1 = (int)n0xB;
  if ( (unsigned __int16)n0x2BFF > 0x2BFFu )
    return 0;
  if ( n0xB > 0xB && n0xB - 236 > 2 )
    return 1;
  n0xB_2 = *(unsigned __int8 *)(a3 + 10);
  if ( (_BYTE)n0xB_2 == 0xFF || *(_DWORD *)(a2 + 1924) + *(__int16 *)(a2 + 184) < *(unsigned __int16 *)(a3 + 116) )
    return 0;
  if ( (v7 = 68 * n0x2BFF,
        v8 = *(__int16 *)(a3 + 6),
        v9 = 0x8000020804C000LL,
        LODWORD((&off_142C43B80)[68 * n0x2BFF + 1]) <= 0x2BFF)
    && LODWORD((&off_142C43B80)[v7 + 2]) == 15
    && (n0x37 = SHIDWORD((&off_142C43B80)[v7 + 1]), (unsigned int)n0x37 <= 0x37)
    && _bittest64(&v9, n0x37)
    || *(_WORD *)(a2 + 180) == 1
    && LODWORD((&off_142C43B80)[68 * n0x2BFF + 1]) <= 0x2BFF
    && (n0x37_1 = SHIDWORD((&off_142C43B80)[68 * n0x2BFF + 1]), (unsigned int)n0x37_1 <= 0x37)
    && _bittest64(&v9, n0x37_1)
    && (__int16)n0x2BFF < 512 )
  {
    if ( *(_DWORD *)(a2 + 232) + *(_DWORD *)(a2 + 280) < *(unsigned __int16 *)(a3 + 110)
                                                       - *(unsigned __int16 *)(a3 + 250)
      && *(_DWORD *)(a2 + 244) + *(_DWORD *)(a2 + 292) < *(unsigned __int16 *)(a3 + 114)
      || *(_DWORD *)(a2 + 236) + *(_DWORD *)(a2 + 284) < *(unsigned __int16 *)(a3 + 112)
                                                       - *(unsigned __int16 *)(a3 + 252)
      || *(_DWORD *)(a2 + 240) + *(_DWORD *)(a2 + 288) < *(unsigned __int16 *)(a3 + 118)
      || *(_DWORD *)(a2 + 248) + *(_DWORD *)(a2 + 296) < *(unsigned __int16 *)(a3 + 120) )
    {
      return 0;
    }
    v8 = *(__int16 *)(a3 + 6);
  }
  else if ( *(_DWORD *)(a2 + 232) + *(_DWORD *)(a2 + 280) < *(unsigned __int16 *)(a3 + 110)
                                                          - *(unsigned __int16 *)(a3 + 250)
         || *(_DWORD *)(a2 + 236) + *(_DWORD *)(a2 + 284) < *(unsigned __int16 *)(a3 + 112)
                                                          - *(unsigned __int16 *)(a3 + 252)
         || *(_DWORD *)(a2 + 240) + *(_DWORD *)(a2 + 288) < *(unsigned __int16 *)(a3 + 118)
         || *(_DWORD *)(a2 + 244) + *(_DWORD *)(a2 + 292) < *(unsigned __int16 *)(a3 + 114)
         || *(_DWORD *)(a2 + 248) + *(_DWORD *)(a2 + 296) < *(unsigned __int16 *)(a3 + 120) )
  {
    return 0;
  }
  v12 = &(&off_142C43B80)[68 * v8];
  if ( *((_DWORD *)v12 + 2) > 0x2BFFu )
    return 0;
  n0x10 = *(unsigned __int16 *)(a2 + 180);
  if ( (unsigned int)n0x10 >= 0x10 )
    return 0;
  v14 = *((_DWORD *)v12 + n0x10 + 105);
  if ( !v14 || *(unsigned __int8 *)(a2 + 183) + 1 < v14 )
    return 0;
  if ( n0xB_2 == (_DWORD)n0xB_1 )
    goto LABEL_43;
  if ( (unsigned int)n0xB_1 <= 1 )
  {
    if ( (unsigned __int8)n0xB_2 > 1u )
      return 0;
  }
  else if ( (unsigned int)(n0xB_1 - 10) > 1 || (unsigned __int8)(n0xB_2 - 10) > 1u )
  {
    return 0;
  }
  if ( (_DWORD)n0xB_1 != 1 )
  {
LABEL_43:
    if ( !(_DWORD)n0xB_1 )
    {
      v17 = *(_QWORD *)(a2 + 1176);
      n0x2BFF_1 = *(_WORD *)(v17 + 318);
      if ( n0x2BFF_1 > 0x2BFFu )
        goto LABEL_56;
      if ( *(_BYTE *)(a3 + 12) && n0x2BFF_1 != 2055 )
        return 0;
      if ( !*(_BYTE *)(v17 + 324) )
        goto LABEL_56;
      n2063 = 2063;
      goto LABEL_55;
    }
    if ( (_DWORD)n0xB_1 != 1 )
      goto LABEL_56;
  }
  else if ( (unsigned int)n0x10 > 0xD || (n9802 = 9802, !_bittest(&n9802, n0x10)) )
  {
    if ( (_DWORD)n0x10 != 5 || (unsigned __int16)(n0x2BFF - 2560) <= 0x200u )
    {
      sub_1404B48B0(
        1,
        "[AntiHack] Item Equiped [ISlot:%d/TSlot:%d][Class:%d][Account:%s][Name:%s]",
        n0xB_2,
        1,
        n0x10,
        (const char *)(a2 + 131),
        (const char *)(a2 + 142));
      return 0;
    }
  }
  v20 = *(_QWORD *)(a2 + 1176);
  n0x2BFF_2 = *(_WORD *)(v20 + 6);
  if ( n0x2BFF_2 > 0x2BFFu )
    goto LABEL_56;
  if ( *(_BYTE *)(a3 + 12) && n0x2BFF_2 != 2063 )
    return 0;
  if ( !*(_BYTE *)(v20 + 12) )
    goto LABEL_56;
  n2063 = 2055;
LABEL_55:
  if ( (_WORD)n0x2BFF != n2063 )
    return 0;
LABEL_56:
  n97 = *(unsigned __int16 *)(a2 + 358);
  if ( (_DWORD)n97 == 7 )
  {
    n6658 = 6658;
  }
  else
  {
    if ( (unsigned int)n97 > 0x35 || (v24 = 0x27E00000FC0000LL, !_bittest64(&v24, n97)) )
    {
      if ( (_DWORD)n97 != 97 )
        goto LABEL_68;
    }
    n0x2BFF_3 = (unsigned __int16)n0x2BFF;
    if ( (unsigned __int16)(n0x2BFF - 6666) <= 0x3Au )
    {
      v26 = 0x4000001E0000001LL;
      LOWORD(n0x2BFF_3) = n0x2BFF - 6666;
      if ( _bittest64(&v26, n0x2BFF_3) )
        return 0;
    }
    if ( (_WORD)n0x2BFF == 6732 || (_WORD)n0x2BFF == 6778 || (_WORD)n0x2BFF == 6924 )
      return 0;
    n6658 = 6609;
  }
  if ( (unsigned __int16)(n0x2BFF - n6658) <= 1u )
    return 0;
LABEL_68:
  if ( (_WORD)n0x2BFF != 6666 )
  {
    if ( (_WORD)n0x2BFF == 6676 )
    {
      if ( *(_WORD *)(a3 + 8) )
        return 1;
    }
    else if ( (unsigned __int16)(n0x2BFF - 6694) > 4u )
    {
      n0x2BFF_4 = (unsigned __int16)n0x2BFF;
      if ( (unsigned __int16)(n0x2BFF - 6724) > 0x36u )
        return 1;
      v28 = 0x40008000000101LL;
      LOWORD(n0x2BFF_4) = n0x2BFF - 6724;
      if ( !_bittest64(&v28, n0x2BFF_4) )
        return 1;
    }
  }
  v29 = *(_QWORD *)(a2 + 1176);
  v30 = 312 * (n0xB_1 ^ 1);
  n0x2BFF_5 = *(_WORD *)(v29 + v30 + 6);
  return n0x2BFF_5 > 0x2BFFu
      || n0x2BFF_5 != (_WORD)n0x2BFF
      || n0x2BFF_5 == 6676 && *(_WORD *)(v29 + v30 + 8) != *(_WORD *)(a3 + 8);
}
