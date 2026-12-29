// 0x1403f9d60  (shard_016.json, 一手伪码直出 2026-10-30)
// Hidden C++ exception states: #wind=1
void __fastcall sub_1403F9D60(__int64 a1, _DWORD *p_n26000, __int64 a3, __int64 a4, char a5)
{
  bool v7; // r8
  unsigned __int8 n2; // dl
  bool v9; // al
  char v10; // bp
  int ArgList_2; // eax
  __int64 ArgList; // r9
  unsigned int n0x18F; // r8d
  __int64 ArgList_1; // r9
  __int64 v15; // rcx
  double v16; // xmm0_8
  __int64 v17; // rdx
  __int64 v18; // rcx
  __int64 v19; // rbp
  __int64 n63_1; // rax
  int n100_1; // r14d
  int v22; // r13d
  int v23; // eax
  __int64 v24; // rcx
  __int64 v25; // r14
  _DWORD *n0xF5_1; // rax
  int v27; // eax
  __int64 v28; // rcx
  int n100_2; // ebp
  int v30; // r9d
  __int64 v31; // r10
  unsigned __int8 *v32; // rdx
  __int64 n0x38_3; // rax
  __int64 v34; // r8
  __int64 n0x38; // rax
  __int64 n0x38_1; // rax
  __int64 n0x38_2; // rax
  __int64 v38; // rcx
  __int64 v39; // rbp
  __int64 n63; // rax
  int n100; // r14d
  int v42; // r13d
  int v43; // eax
  signed __int64 n0xF5; // rcx
  __int64 v45; // rbp
  _DWORD *i; // rax
  int v47; // r11d
  __int64 v48; // rdi
  __int64 n999; // rcx
  __int64 n0x658F; // rax
  __int64 v51; // rcx
  __int16 n6; // ax
  __int64 n999_1; // rcx
  void *v54; // rcx
  __int64 v55; // rdi
  __int64 v56; // rdx
  __int64 n0x38_4; // rax
  __int64 n0x38_5; // rax
  __int64 v59; // rcx
  bool v60; // [rsp+40h] [rbp-98h]
  bool v61; // [rsp+41h] [rbp-97h]
  int v62[2]; // [rsp+44h] [rbp-94h] BYREF
  float v63; // [rsp+4Ch] [rbp-8Ch] BYREF
  float *v64; // [rsp+50h] [rbp-88h] BYREF
  __int64 v65; // [rsp+58h] [rbp-80h]
  void *Block[2]; // [rsp+60h] [rbp-78h] BYREF
  __int64 n19; // [rsp+70h] [rbp-68h]
  unsigned __int64 n31; // [rsp+78h] [rbp-60h]

  v65 = a1;
  if ( *(_WORD *)(a3 + 128) == 2 )
  {
    v7 = dword_1444D4970 && *((__int16 *)p_n26000 + 92) >= 400 && *((_BYTE *)p_n26000 + 183) >= 2u;
    v61 = v7;
    v9 = false;
    if ( dword_1444D4984 )
    {
      if ( dword_1444D4970 )
      {
        if ( *((__int16 *)p_n26000 + 92) >= 400 )
        {
          n2 = *((_BYTE *)p_n26000 + 183);
          if ( n2 >= 2u && p_n26000[481] >= dword_1444D4980 && n2 >= 3u )
            v9 = true;
        }
      }
    }
    v60 = v9;
    if ( v7 || v9 )
    {
      v10 = 1;
      ArgList_2 = p_n26000[481] + *((__int16 *)p_n26000 + 92);
    }
    else
    {
      v10 = 0;
      ArgList_2 = *((__int16 *)p_n26000 + 92);
    }
    ArgList = *(unsigned int *)(a3 + 4464);
    if ( ArgList_2 > (int)ArgList )
    {
      n0x18F = 1;
    }
    else
    {
      ArgList = (unsigned int)ArgList_2;
      n0x18F = 0;
    }
    ArgList_1 = (unsigned int)(int)sub_140309360((__int64)dword_148AAF2B0, 0, n0x18F, ArgList);
    v16 = sub_140309360((__int64)dword_148AAF2B0, 0, 3u, ArgList_1);
    v17 = (unsigned int)(int)v16;
    if ( !(int)v16 )
      v17 = 1;
    if ( v10 )
    {
      if ( sub_14000FF70(v15, (__int64)p_n26000) )
        v30 += p_n26000[645];
      v32 = *((unsigned __int8 **)p_n26000 + 246);
      n0x38_3 = v32[261];
      if ( (unsigned __int8)n0x38_3 < 0x38u )
      {
        v34 = *((_QWORD *)p_n26000 + 245) + 40 * n0x38_3;
        if ( *(_BYTE *)(v34 + 35) != 1 )
        {
          if ( v34 )
          {
            if ( (n0x38 = v32[306], (unsigned __int8)n0x38 < 0x38u)
              && *(_BYTE *)(*((_QWORD *)p_n26000 + 245) + 40 * n0x38 + 35) != 1
              || (n0x38_1 = v32[303], (unsigned __int8)n0x38_1 < 0x38u)
              && *(_BYTE *)(*((_QWORD *)p_n26000 + 245) + 40 * n0x38_1 + 35) != 1
              || (n0x38_2 = v32[582], (unsigned __int8)n0x38_2 < 0x38u)
              && *(_BYTE *)(*((_QWORD *)p_n26000 + 245) + 40 * n0x38_2 + 35) != 1 )
            {
              v30 += *(unsigned __int16 *)(v34 + 23);
            }
          }
        }
      }
      v38 = v31 * v30;
      v39 = v38 / 100;
      n63 = *((unsigned __int16 *)p_n26000 + 179);
      if ( (_DWORD)n63 == 63 )
      {
        v38 = (unsigned int)p_n26000[643];
        v62[0] = p_n26000[643];
      }
      else
      {
        v62[0] = 0;
      }
      if ( (unsigned int)n63 >= 0xF5 || (unsigned int)dword_143265588[17 * n63] > 0xF4 )
      {
        n100 = 100;
      }
      else
      {
        n100 = dword_143265594[17 * n63];
        if ( n100 == -1 )
          n100 = 100;
      }
      v42 = *(unsigned __int16 *)(a3 + 180);
      v43 = sub_1402D49C0(v38, (__int64)p_n26000, 1, 0x64u, -1, -1, v42, *(__int16 *)(a3 + 184));
      n0xF5 = v39 * (n100 + v62[0]);
      v45 = n0xF5 / 100 * v43 / 100;
      for ( i = (_DWORD *)::n0xF5_1; i != (_DWORD *)n0xF5_0; i += 14 )
      {
        if ( *i == v42 )
        {
          n0xF5 = (unsigned int)i[1];
          if ( (_DWORD)n0xF5 == -1 || (_DWORD)n0xF5 == *(unsigned __int16 *)(a3 + 358) )
            break;
        }
      }
      v27 = sub_14035D130(n0xF5, p_n26000);
      v28 = v45 * v47;
    }
    else
    {
      v18 = v17 * dword_1444D460C[p_n26000[503]] * (__int64)(p_n26000[641] + p_n26000[782]);
      v19 = v18 / 100;
      n63_1 = *((unsigned __int16 *)p_n26000 + 179);
      if ( (_DWORD)n63_1 == 63 )
      {
        v18 = (unsigned int)p_n26000[643];
        v62[0] = p_n26000[643];
      }
      else
      {
        v62[0] = 0;
      }
      if ( (unsigned int)n63_1 >= 0xF5 || (unsigned int)dword_143265588[17 * n63_1] > 0xF4 )
      {
        n100_1 = 100;
      }
      else
      {
        n100_1 = dword_143265594[17 * n63_1];
        if ( n100_1 == -1 )
          n100_1 = 100;
      }
      v22 = *(unsigned __int16 *)(a3 + 180);
      v23 = sub_1402D49C0(v18, (__int64)p_n26000, 0, 0x64u, -1, -1, v22, *(__int16 *)(a3 + 184));
      v24 = v19 * (n100_1 + v62[0]);
      v25 = v24 / 100 * v23 / 100;
      n0xF5_1 = (_DWORD *)::n0xF5_1;
      if ( ::n0xF5_1 == n0xF5_0 )
      {
LABEL_38:
        v27 = sub_14035D070(v24, (__int64)p_n26000);
        v28 = 100 * v25;
      }
      else
      {
        while ( 1 )
        {
          if ( *n0xF5_1 == v22 )
          {
            v24 = (unsigned int)n0xF5_1[1];
            if ( (_DWORD)v24 == -1 || (_DWORD)v24 == *(unsigned __int16 *)(a3 + 358) )
              break;
          }
          n0xF5_1 += 14;
          if ( n0xF5_1 == (_DWORD *)n0xF5_0 )
            goto LABEL_38;
        }
        n100_2 = n0xF5_1[8];
        if ( n100_2 == -1 )
          n100_2 = 100;
        v27 = sub_14035D070(v24, (__int64)p_n26000);
        v28 = v25 * n100_2;
      }
    }
    v48 = v28 / 100 * v27 / 100;
    if ( (unsigned __int8)sub_1404E2140(&unk_14468BC40, 8) == 1 )
      v48 = v48 * (unsigned int)sub_140337970(n999, (__int64)p_n26000) / 100;
    if ( dword_140B6F050 && dword_140B6F058 == 1 )
      v48 = v48 * dword_140B6F064 / 100;
    if ( *(_BYTE *)(a3 + 5712) == 1 )
    {
      n0x658F = *(int *)(a3 + 5720);
      if ( (unsigned int)n0x658F <= 0x658F
        && (v51 = n0x658F_30[n0x658F], *(_DWORD *)(v51 + 24) == 3)
        && ((n6 = *(_WORD *)(v51 + 128), n6 == 1) || n6 == 6)
        && *(char *)(v51 + 30) <= 0
        && !*(_BYTE *)(v51 + 3432) )
      {
        v48 = v48 * *(int *)(v51 + 5704) / 100;
      }
      else
      {
        LODWORD(v48) = 0;
      }
    }
    v63 = 1.0;
    v64 = &v63;
    v62[0] = *(_DWORD *)a3;
    v62[1] = *p_n26000;
    *(_OWORD *)Block = 0;
    n19 = 0;
    n31 = 0;
    Block[0] = (void *)sub_14000FCD0(0x20u);
    n19 = 19;
    n31 = 31;
    strcpy((char *)Block[0], "CharacterExpPenalty");
    sub_1402F7260(*(unsigned int *)((char *)&xmmword_14079F0B8 + 15), (__int64)Block, v62, &v64);
    if ( n31 > 0xF )
    {
      if ( n31 + 1 < 0x1000 )
      {
        v54 = Block[0];
      }
      else
      {
        v54 = *((void **)Block[0] - 1);
        if ( (unsigned __int64)((char *)Block[0] - (char *)v54 - 8) > 0x1F )
          __fastfail(5u);
      }
      j_j_j_free_0(v54);
    }
    v55 = (unsigned int)(int)(float)((float)(int)v48 * v63);
    *(_QWORD *)(a3 + 216) += v55;
    sub_1403FCD70(n999_1, p_n26000, v55);
    if ( v61 && *(__int16 *)(a3 + 184) < dword_1444D462C[p_n26000[503]]
      || v60 && *(__int16 *)(a3 + 184) < dword_1444D463C[p_n26000[503]]
      || (v56 = *((_QWORD *)p_n26000 + 246), n0x38_4 = *(unsigned __int8 *)(v56 + 93), (unsigned __int8)n0x38_4 < 0x38u)
      && *(_BYTE *)(*((_QWORD *)p_n26000 + 245) + 40 * n0x38_4 + 35) != 1
      || (n0x38_5 = *(unsigned __int8 *)(v56 + 126), (unsigned __int8)n0x38_5 < 0x38u)
      && *(_BYTE *)(*((_QWORD *)p_n26000 + 245) + 40 * n0x38_5 + 35) != 1
      || (unsigned __int8)sub_1403FC1B0(v65, p_n26000, v55, (unsigned int)dword_1444D46D8, 0) )
    {
      sub_14041FF60(*p_n26000, *(_DWORD *)a3, 0, 0, a5);
    }
    else
    {
      sub_14030D380(v59, *p_n26000, *(unsigned __int16 *)(a3 + 180), v55);
      sub_14041FF60(*p_n26000, *(_DWORD *)a3, v55, 0, a5);
    }
  }
}
