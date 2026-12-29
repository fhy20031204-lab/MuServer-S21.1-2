// 0x1403fb380  (shard_016.json, 一手伪码直出 2026-10-30)
void __fastcall sub_1403FB380(__int64 a1, int n26000, _DWORD *n999_1, __int64 a4, int a5, char a6)
{
  unsigned int n26000_1; // r12d
  int v8; // ebp
  int ArgList_2; // r13d
  int v10; // r14d
  __int64 n5; // rdi
  unsigned int n0x658F; // eax
  __int64 v13; // rbx
  int n10; // eax
  __int16 n400; // cx
  unsigned __int8 n2; // dl
  int ArgList_4; // eax
  __int64 ArgList; // r9
  double v19; // xmm0_8
  int v20; // ecx
  __int64 v21; // rax
  bool v22; // zf
  int n100_1; // esi
  int n5_1; // eax
  unsigned int n0x658F_1; // eax
  _DWORD *p_n26000; // rdi
  __int16 *v27; // rcx
  bool v28; // r8
  unsigned __int8 n2_1; // dl
  bool v30; // r12
  bool v31; // bl
  double v32; // xmm0_8
  __int64 v33; // rdx
  __int64 n245_1; // rcx
  __int64 v35; // rbp
  __int64 n0xF5_4; // rax
  int v37; // esi
  int n100_3; // ebx
  int v39; // r14d
  int v40; // eax
  __int64 n0xF5_5; // rcx
  __int64 v42; // rsi
  _DWORD *n0xF5_6; // rax
  __int64 n0xF5_7; // rdx
  int n100_4; // ebx
  int v46; // eax
  __int64 v47; // rcx
  int v48; // r9d
  unsigned __int64 v49; // r10
  __int64 v50; // r11
  unsigned __int8 *v51; // r8
  __int64 n0x38_3; // rax
  __int64 v53; // rdx
  __int64 v54; // r10
  __int64 n0x38; // rax
  __int64 n0x38_1; // rax
  __int64 n0x38_2; // rax
  __int64 n245; // rcx
  __int64 v59; // rsi
  __int64 n0xF5; // rax
  int v61; // r14d
  int n100_2; // ebx
  int v63; // ebp
  int v64; // eax
  unsigned __int64 n0xF5_1; // rcx
  __int64 v66; // rbx
  _DWORD *n0xF5_2; // rax
  __int64 n0xF5_3; // rdx
  int v69; // r11d
  __int64 v70; // rbx
  __int64 n999; // rcx
  int v72; // r8d
  __int64 v73; // rdx
  __int64 n0x38_4; // rax
  __int64 n0x38_5; // rax
  __int64 v76; // rcx
  bool v77; // [rsp+40h] [rbp-B8h]
  int n100; // [rsp+44h] [rbp-B4h]
  int v79; // [rsp+48h] [rbp-B0h]
  int ArgList_3; // [rsp+50h] [rbp-A8h]
  unsigned int n5_2; // [rsp+50h] [rbp-A8h]
  unsigned int n0x658F_2; // [rsp+58h] [rbp-A0h]
  unsigned int ArgList_1; // [rsp+60h] [rbp-98h]
  __int128 v87; // [rsp+78h] [rbp-80h]
  int v88; // [rsp+88h] [rbp-70h]
  __int128 v89; // [rsp+90h] [rbp-68h]
  int v90; // [rsp+120h] [rbp+28h]

  if ( n26000 < 0 )
    return;
  n26000_1 = n26000;
  if ( n26000 >= 26000 || *(_WORD *)(a4 + 128) != 2 || dword_1444D42A8 == 1 )
    return;
  v8 = 0;
  ArgList_2 = 0;
  v10 = 0;
  ArgList_3 = *(_DWORD *)(a4 + 4464);
  n5 = 0;
  v87 = 0;
  v88 = 0;
  v89 = 0;
  do
  {
    n0x658F = sub_1404E6960(&unk_14478EC40, n26000_1, (unsigned int)n5);
    if ( n0x658F <= 0x658F )
    {
      v13 = n0x658F_30[n0x658F];
      if ( *(_DWORD *)(v13 + 24) == 3 && *(_WORD *)(a4 + 358) == *(_WORD *)(v13 + 358) )
      {
        n10 = sub_1404A8AD0(a4, v13);
        *((_DWORD *)&v87 + n5) = n10;
        if ( n10 < 10 )
        {
          if ( (++v8, *((_BYTE *)&v89 + *(unsigned __int16 *)(v13 + 180)) = 1, dword_1444D4970)
            && (n400 = *(_WORD *)(v13 + 184), n400 >= 400)
            && *(_BYTE *)(v13 + 183) >= 2u
            || dword_1444D4984
            && dword_1444D4970
            && (n400 = *(_WORD *)(v13 + 184), n400 >= 400)
            && (n2 = *(_BYTE *)(v13 + 183), n2 >= 2u)
            && *(_DWORD *)(v13 + 1924) >= dword_1444D4980
            && n2 >= 3u )
          {
            ArgList_4 = *(_DWORD *)(v13 + 1924) + (unsigned __int16)n400;
          }
          else
          {
            ArgList_4 = *(__int16 *)(v13 + 184);
          }
          v10 += ArgList_4;
          if ( ArgList_4 > ArgList_2 )
            ArgList_2 = ArgList_4;
        }
      }
    }
    n5 = (unsigned int)(n5 + 1);
  }
  while ( (int)n5 < 5 );
  v79 = v8;
  if ( v8 < 1 )
    return;
  ArgList = (unsigned int)ArgList_2;
  if ( ArgList_2 > ArgList_3 )
    ArgList = (unsigned int)ArgList_3;
  v19 = sub_140309360((__int64)dword_148AAF2B0, 0, ArgList_2 > ArgList_3, ArgList);
  v20 = a5;
  if ( a5 > (int)*(float *)(a4 + 256) )
    v20 = (int)*(float *)(a4 + 256);
  v90 = v20;
  ArgList_1 = (int)sub_140309360((__int64)dword_148AAF2B0, 0, 3u, (unsigned int)(int)v19);
  v21 = 4LL * v8 - 4;
  if ( (_DWORD)qword_1444D4B40 )
    n100 = 100;
  else
    n100 = *(_DWORD *)((char *)&unk_1444D4B18 + v21);
  if ( (_BYTE)v89 == 1 && BYTE1(v89) == 1 && BYTE2(v89) == 1 )
    goto LABEL_64;
  if ( BYTE4(v89) == 1 )
  {
    if ( BYTE3(v89) == 1 )
    {
      v22 = BYTE5(v89) == 1;
      goto LABEL_40;
    }
    if ( BYTE5(v89) == 1 )
    {
      v22 = BYTE6(v89) == 1;
LABEL_40:
      if ( v22 )
        goto LABEL_64;
    }
  }
  if ( ((_BYTE)v89 != 1 || (BYTE2(v89) != 1 || BYTE7(v89) != 1) && (BYTE3(v89) != 1 || BYTE8(v89) != 1))
    && (BYTE1(v89) != 1 || BYTE5(v89) != 1 || BYTE9(v89) != 1)
    && (BYTE10(v89) != 1 || BYTE8(v89) != 1 || BYTE7(v89) != 1)
    && (BYTE12(v89) != 1 || BYTE11(v89) != 1 || BYTE1(v89) != 1)
    && (BYTE13(v89) != 1 || BYTE3(v89) != 1 || BYTE2(v89) != 1)
    && (BYTE14(v89) != 1 || BYTE7(v89) != 1 || BYTE8(v89) != 1)
    && (HIBYTE(v89) != 1 || BYTE13(v89) != 1 || BYTE6(v89) != 1) )
  {
    goto LABEL_66;
  }
LABEL_64:
  if ( (_DWORD)qword_1444D4B40 )
  {
LABEL_66:
    n100_1 = n100;
    goto LABEL_67;
  }
  n100_1 = *(_DWORD *)&algn_1444D4B2C[v21];
  n100 = n100_1;
LABEL_67:
  n5_1 = 0;
  *(_QWORD *)(a4 + 216) = 0;
  n5_2 = 0;
  do
  {
    n0x658F_1 = sub_1404E6960(&unk_14478EC40, n26000_1, (unsigned int)n5_1);
    n0x658F_2 = n0x658F_1;
    if ( n0x658F_1 > 0x658F )
      goto LABEL_160;
    p_n26000 = (_DWORD *)n0x658F_30[n0x658F_1];
    if ( p_n26000[6] != 3 || *((_WORD *)p_n26000 + 179) != *(_WORD *)(a4 + 358) || *((int *)&v87 + n5_2) >= 10 )
      goto LABEL_160;
    v27 = (__int16 *)(p_n26000 + 46);
    v28 = dword_1444D4970 && *v27 >= 400 && *((_BYTE *)p_n26000 + 183) >= 2u;
    v77 = v28;
    v30 = false;
    if ( dword_1444D4984 )
    {
      if ( dword_1444D4970 )
      {
        if ( *v27 >= 400 )
        {
          n2_1 = *((_BYTE *)p_n26000 + 183);
          if ( n2_1 >= 2u && p_n26000[481] >= dword_1444D4980 && n2_1 >= 3u )
            v30 = true;
        }
      }
    }
    v31 = v28 || v30;
    v32 = sub_140309360((__int64)dword_148AAF2B0, 0, 4u, ArgList_1);
    v33 = (unsigned int)(int)v32;
    if ( !(int)v32 )
      v33 = 1;
    if ( v31 )
    {
      if ( sub_14000FF70(v33 * n100_1 * (__int64)dword_1444D461C[p_n26000[503]], (__int64)p_n26000) )
        v48 += p_n26000[645];
      v51 = *((unsigned __int8 **)p_n26000 + 246);
      n0x38_3 = v51[261];
      if ( (unsigned __int8)n0x38_3 < 0x38u )
      {
        v53 = *((_QWORD *)p_n26000 + 245);
        v54 = 5 * n0x38_3;
        if ( *(_BYTE *)(v53 + 40 * n0x38_3 + 35) != 1 )
        {
          if ( (n0x38 = v51[306], (unsigned __int8)n0x38 < 0x38u) && *(_BYTE *)(v53 + 40 * n0x38 + 35) != 1
            || (n0x38_1 = v51[303], (unsigned __int8)n0x38_1 < 0x38u) && *(_BYTE *)(v53 + 40 * n0x38_1 + 35) != 1
            || (n0x38_2 = v51[582], (unsigned __int8)n0x38_2 < 0x38u) && *(_BYTE *)(v53 + 40 * n0x38_2 + 35) != 1 )
          {
            v48 += *(unsigned __int16 *)(v53 + 8 * v54 + 23);
          }
        }
        v49 = 0x140000000uLL;
      }
      n245 = v50 * (v48 + p_n26000[644] * (v8 - 1));
      v59 = n245 / 100;
      n0xF5 = *((unsigned __int16 *)p_n26000 + 179);
      if ( (_DWORD)n0xF5 == 63 )
      {
        v61 = p_n26000[643];
      }
      else
      {
        v61 = 0;
        n245 = 245;
        if ( (unsigned __int16)n0xF5 >= 0xF5u )
          goto LABEL_128;
      }
      if ( *(_DWORD *)(68 * n0xF5 + v49 + 52843912) <= 0xF4u )
      {
        n100_2 = *(_DWORD *)(68 * n0xF5 + v49 + 52843924);
        if ( n100_2 == -1 )
          n100_2 = 100;
LABEL_129:
        v63 = *(unsigned __int16 *)(a4 + 180);
        v64 = sub_1402D49C0(n245, (__int64)p_n26000, 1, 0x64u, -1, -1, v63, *(__int16 *)(a4 + 184));
        n0xF5_1 = n0xF5_0;
        v66 = v59 * (v61 + n100_2) / 100 * v64 / 100;
        n0xF5_2 = (_DWORD *)::n0xF5_1;
        if ( ::n0xF5_1 != n0xF5_0 )
        {
          n0xF5_3 = n0xF5_0;
          do
          {
            if ( *n0xF5_2 == v63 )
            {
              n0xF5_1 = (unsigned int)n0xF5_2[1];
              if ( (_DWORD)n0xF5_1 == -1 || (_DWORD)n0xF5_1 == *(unsigned __int16 *)(a4 + 358) )
                break;
              n0xF5_1 = n0xF5_3;
            }
            n0xF5_2 += 14;
            n0xF5_3 = n0xF5_1;
          }
          while ( n0xF5_2 != (_DWORD *)n0xF5_1 );
        }
        v46 = sub_14035D130(n0xF5_1, p_n26000);
        v47 = v66 * v69;
        goto LABEL_137;
      }
LABEL_128:
      n100_2 = 100;
      goto LABEL_129;
    }
    n245_1 = v33 * n100_1 * (__int64)dword_1444D460C[p_n26000[503]];
    v35 = n245_1 / 100 * (p_n26000[641] + p_n26000[782] + p_n26000[644] * (v8 - 1)) / 100;
    n0xF5_4 = *((unsigned __int16 *)p_n26000 + 179);
    if ( (_DWORD)n0xF5_4 == 63 )
    {
      v37 = p_n26000[643];
    }
    else
    {
      v37 = 0;
      n245_1 = 245;
      if ( (unsigned __int16)n0xF5_4 >= 0xF5u )
        goto LABEL_98;
    }
    if ( (unsigned int)dword_143265588[17 * n0xF5_4] <= 0xF4 )
    {
      n100_3 = dword_143265594[17 * n0xF5_4];
      if ( n100_3 == -1 )
        n100_3 = 100;
      goto LABEL_99;
    }
LABEL_98:
    n100_3 = 100;
LABEL_99:
    v39 = *(unsigned __int16 *)(a4 + 180);
    v40 = sub_1402D49C0(n245_1, (__int64)p_n26000, 0, 0x64u, -1, -1, v39, *(__int16 *)(a4 + 184));
    n0xF5_5 = n0xF5_0;
    v42 = v35 * (v37 + n100_3) / 100 * v40 / 100;
    n0xF5_6 = (_DWORD *)::n0xF5_1;
    if ( ::n0xF5_1 == n0xF5_0 )
    {
LABEL_106:
      n100_4 = 100;
      goto LABEL_107;
    }
    n0xF5_7 = n0xF5_0;
    while ( *n0xF5_6 != v39 )
    {
LABEL_105:
      n0xF5_6 += 14;
      n0xF5_7 = n0xF5_5;
      if ( n0xF5_6 == (_DWORD *)n0xF5_5 )
        goto LABEL_106;
    }
    n0xF5_5 = (unsigned int)n0xF5_6[1];
    if ( (_DWORD)n0xF5_5 != -1 && (_DWORD)n0xF5_5 != *(unsigned __int16 *)(a4 + 358) )
    {
      n0xF5_5 = n0xF5_7;
      goto LABEL_105;
    }
    n100_4 = n0xF5_6[8];
    if ( n100_4 == -1 )
      n100_4 = 100;
LABEL_107:
    v46 = sub_14035D070(n0xF5_5, (__int64)p_n26000);
    v47 = v42 * n100_4;
LABEL_137:
    v70 = v47 / 100 * v46 / 100;
    if ( (unsigned __int8)sub_1404E2140(&unk_14468BC40, 8) == 1 )
      v70 = v70 * (unsigned int)sub_140337970(n999, p_n26000) / 100;
    if ( dword_140B6F050 && dword_140B6F058 == 1 )
      v70 = v70 * dword_140B6F064 / 100;
    if ( *n999_1 == n0x658F_2 )
      *(_QWORD *)(a4 + 216) = v70;
    sub_1403FCD70(n999_1, p_n26000, v70);
    if ( v77 && *(__int16 *)(a4 + 184) < dword_1444D462C[p_n26000[503]] )
    {
      v72 = 0;
    }
    else if ( v30 && *(__int16 *)(a4 + 184) < dword_1444D463C[p_n26000[503]] )
    {
      v72 = 0;
    }
    else
    {
      v73 = *((_QWORD *)p_n26000 + 246);
      n0x38_4 = *(unsigned __int8 *)(v73 + 93);
      if ( ((unsigned __int8)n0x38_4 >= 0x38u || *(_BYTE *)(*((_QWORD *)p_n26000 + 245) + 40 * n0x38_4 + 35) == 1)
        && ((n0x38_5 = *(unsigned __int8 *)(v73 + 126), (unsigned __int8)n0x38_5 >= 0x38u)
         || *(_BYTE *)(*((_QWORD *)p_n26000 + 245) + 40 * n0x38_5 + 35) == 1) )
      {
        if ( (unsigned __int8)sub_1403FC1B0(a1, p_n26000, v70, (unsigned int)dword_1444D46D8, 1) )
          LODWORD(v70) = 0;
        else
          sub_14030D380(v76, *p_n26000, *(unsigned __int16 *)(a4 + 180), v70);
        v72 = v70;
      }
      else
      {
        v72 = 0;
      }
    }
    sub_14041FF60(*p_n26000, *(_DWORD *)a4, v72, v90, a6);
    n26000_1 = n26000;
    v8 = v79;
LABEL_160:
    n100_1 = n100;
    n5_1 = n5_2 + 1;
    n5_2 = n5_1;
  }
  while ( n5_1 < 5 );
}
