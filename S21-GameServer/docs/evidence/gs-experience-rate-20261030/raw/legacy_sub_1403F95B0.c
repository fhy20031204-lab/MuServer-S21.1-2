// 0x1403f95b0  (shard_016.json, 一手伪码直出 2026-10-30)
void __fastcall sub_1403F95B0(__int64 a1, __int64 a2, int *a3, signed int a4, char a5, char a6, int a7)
{
  _BYTE *v9; // rax
  char v10; // r14
  bool v11; // bp
  int n65; // edi
  int v13; // r8d
  int v14; // ecx
  int v15; // eax
  int v16; // r10d
  float v17; // xmm1_4
  __m128i v18; // xmm0
  int v19; // ecx
  int v20; // eax
  __int64 v21; // r12
  __int64 n0xF5_2; // rax
  int v23; // ebp
  int n100_1; // r14d
  int v25; // r15d
  int v26; // eax
  __int64 n0xF5_6; // rcx
  __int64 v28; // r12
  _DWORD *n0xF5_7; // rax
  __int64 n0xF5_8; // rdx
  __int64 v31; // rcx
  int v32; // eax
  __int64 v33; // rcx
  int n100_2; // ebp
  __int64 v35; // rdi
  int v36; // r9d
  int v37; // r11d
  unsigned __int8 *v38; // r8
  __int64 n0x38_3; // rax
  __int64 v40; // rdx
  __int64 v41; // r10
  __int64 n0x38; // rax
  __int64 n0x38_1; // rax
  __int64 n0x38_2; // rax
  __int64 v45; // r14
  __int64 n0xF5; // rax
  int v47; // r15d
  int n100; // ebp
  int v49; // r12d
  int v50; // eax
  unsigned __int64 n0xF5_1; // rcx
  __int64 v52; // rbp
  _DWORD *n0xF5_5; // rax
  __int64 n0xF5_4; // rdx
  int v55; // r11d
  __int64 v56; // rdi
  __int64 n999; // rcx
  _WORD *v58; // r15
  char v59; // al
  __int64 n0xF5_3; // rax
  int v61; // edx
  unsigned int v62; // ecx
  int v63; // r9d
  int v64; // r8d
  __int64 v65; // rdx
  __int64 n0x38_4; // rax
  __int64 n0x38_5; // rax
  char v68; // al
  char v69; // [rsp+20h] [rbp-68h]
  char v70; // [rsp+40h] [rbp-48h]
  bool v72; // [rsp+A0h] [rbp+18h]

  if ( *((_WORD *)a3 + 64) != 2 )
    return;
  if ( !dword_1444D4970 || *(__int16 *)(a2 + 184) < 400 )
  {
    v9 = (_BYTE *)(a2 + 183);
    goto LABEL_7;
  }
  v9 = (_BYTE *)(a2 + 183);
  if ( *(_BYTE *)(a2 + 183) < 2u )
  {
LABEL_7:
    v10 = 0;
    goto LABEL_8;
  }
  v10 = 1;
LABEL_8:
  v70 = v10;
  v11 = dword_1444D4984
     && dword_1444D4970
     && *(__int16 *)(a2 + 184) >= 400
     && *v9 >= 2u
     && *(_DWORD *)(a2 + 1924) >= dword_1444D4980
     && *v9 >= 3u;
  n65 = *((__int16 *)a3 + 92);
  v72 = v11;
  v13 = n65 * (n65 + 25) / 3;
  if ( v10 || v11 )
  {
    v16 = *(__int16 *)(a2 + 184) + *(_DWORD *)(a2 + 1924);
    if ( n65 + 10 >= v16 )
      goto LABEL_23;
    v15 = v13 * (n65 + 10) / v16;
  }
  else
  {
    v14 = *(__int16 *)(a2 + 184);
    if ( n65 + 10 >= v14 )
      goto LABEL_23;
    v15 = v13 * (n65 + 10) / v14;
  }
  v13 = v15;
LABEL_23:
  if ( n65 >= 65 )
    v13 += n65 / 4 * (n65 - 64);
  v17 = *((float *)a3 + 64);
  v18 = _mm_cvtsi32_si128(a4);
  if ( v13 < 0 )
    v13 = 0;
  v19 = (int)v17;
  if ( COERCE_FLOAT(_mm_cvtepi32_ps(v18)) > v17 )
    a4 = (int)v17;
  v20 = v13 + v13 / 4;
  if ( v10 || v11 )
  {
    v35 = dword_1444D461C[*(int *)(a2 + 2012)] * (v20 * (__int64)a4 / v19);
    if ( sub_14000FF70(dword_1444D461C[*(int *)(a2 + 2012)], a2) )
      v36 += *(_DWORD *)(a2 + 2580);
    v38 = *(unsigned __int8 **)(a2 + 1968);
    n0x38_3 = v38[261];
    if ( (unsigned __int8)n0x38_3 < 0x38u )
    {
      v40 = *(_QWORD *)(a2 + 1960);
      v41 = 5 * n0x38_3;
      if ( *(_BYTE *)(v40 + 40 * n0x38_3 + 35) != 1 )
      {
        if ( (n0x38 = v38[306], (unsigned __int8)n0x38 < 0x38u) && *(_BYTE *)(v40 + 40 * n0x38 + 35) != 1
          || (n0x38_1 = v38[303], (unsigned __int8)n0x38_1 < 0x38u) && *(_BYTE *)(v40 + 40 * n0x38_1 + 35) != 1
          || (n0x38_2 = v38[582], (unsigned __int8)n0x38_2 < 0x38u) && *(_BYTE *)(v40 + 40 * n0x38_2 + 35) != 1 )
        {
          v36 += *(unsigned __int16 *)(v40 + 8 * v41 + 23);
        }
      }
    }
    v45 = v35 * v36 / 100;
    n0xF5 = *(unsigned __int16 *)(a2 + 358);
    if ( (_DWORD)n0xF5 == 63 )
    {
      v47 = *(_DWORD *)(a2 + 2572);
    }
    else
    {
      v47 = 0;
      if ( (unsigned __int16)n0xF5 >= 0xF5u )
        goto LABEL_66;
    }
    if ( (unsigned int)dword_143265588[17 * n0xF5] <= 0xF4 )
    {
      n100 = dword_143265594[17 * n0xF5];
      if ( n100 == -1 )
        n100 = 100;
LABEL_67:
      v49 = *((unsigned __int16 *)a3 + 90);
      v50 = sub_1402D49C0(245, a2, 1, 0x64u, -1, -1, v49, v37);
      n0xF5_1 = n0xF5_0;
      v52 = v45 * (v47 + n100) / 100 * v50 / 100;
      n0xF5_5 = (_DWORD *)::n0xF5_1;
      if ( ::n0xF5_1 != n0xF5_0 )
      {
        n0xF5_4 = n0xF5_0;
        do
        {
          if ( *n0xF5_5 == v49 )
          {
            n0xF5_1 = (unsigned int)n0xF5_5[1];
            if ( (_DWORD)n0xF5_1 == -1 || (_DWORD)n0xF5_1 == *((unsigned __int16 *)a3 + 179) )
              break;
            n0xF5_1 = n0xF5_4;
          }
          n0xF5_5 += 14;
          n0xF5_4 = n0xF5_1;
        }
        while ( n0xF5_5 != (_DWORD *)n0xF5_1 );
      }
      v32 = sub_14035D130(n0xF5_1, (_DWORD *)a2);
      v33 = v52 * v55;
      goto LABEL_75;
    }
LABEL_66:
    n100 = 100;
    goto LABEL_67;
  }
  v21 = dword_1444D460C[*(int *)(a2 + 2012)]
      * v20
      * (__int64)a4
      / v19
      * (*(_DWORD *)(a2 + 2564) + *(_DWORD *)(a2 + 3128))
      / 100;
  n0xF5_2 = *(unsigned __int16 *)(a2 + 358);
  if ( (_DWORD)n0xF5_2 == 63 )
  {
    v23 = *(_DWORD *)(a2 + 2572);
  }
  else
  {
    v23 = 0;
    if ( (unsigned __int16)n0xF5_2 >= 0xF5u )
      goto LABEL_37;
  }
  if ( (unsigned int)dword_143265588[17 * n0xF5_2] <= 0xF4 )
  {
    n100_1 = dword_143265594[17 * n0xF5_2];
    if ( n100_1 == -1 )
      n100_1 = 100;
    goto LABEL_38;
  }
LABEL_37:
  n100_1 = 100;
LABEL_38:
  v25 = *((unsigned __int16 *)a3 + 90);
  v26 = sub_1402D49C0(245, a2, 0, 0x64u, -1, -1, v25, n65);
  n0xF5_6 = n0xF5_0;
  v28 = v21 * (n100_1 + v23) / 100 * v26 / 100;
  n0xF5_7 = (_DWORD *)::n0xF5_1;
  if ( ::n0xF5_1 == n0xF5_0 )
  {
LABEL_45:
    v32 = sub_14035D070(n0xF5_6, a2);
    v33 = 100 * v28;
    goto LABEL_75;
  }
  n0xF5_8 = n0xF5_0;
  while ( *n0xF5_7 != v25 )
  {
LABEL_44:
    n0xF5_7 += 14;
    n0xF5_8 = n0xF5_6;
    if ( n0xF5_7 == (_DWORD *)n0xF5_6 )
      goto LABEL_45;
  }
  v31 = (unsigned int)n0xF5_7[1];
  if ( (_DWORD)v31 != -1 && (_DWORD)v31 != *((unsigned __int16 *)a3 + 179) )
  {
    n0xF5_6 = n0xF5_8;
    goto LABEL_44;
  }
  n100_2 = n0xF5_7[8];
  if ( n100_2 == -1 )
    n100_2 = 100;
  v32 = sub_14035D070(v31, a2);
  v33 = v28 * n100_2;
LABEL_75:
  v56 = v33 / 100 * v32 / 100;
  if ( (unsigned __int8)sub_1404E2140(&unk_14468BC40, 8) == 1 )
  {
    n999 = v56 * (unsigned int)sub_140337970(n999, a2);
    v56 = n999 / 100;
  }
  v58 = (_WORD *)(a2 + 358);
  if ( dword_140B6F050 && dword_140B6F058 == 1 )
  {
    n999 = v56 * dword_140B6F064;
    v56 = n999 / 100;
  }
  if ( dword_1444D42C0 == 1 )
  {
    n999 = 999;
    if ( (unsigned __int16)(*v58 - 5000) <= 0x3E7u && *(_WORD *)(a2 + 128) == 1 )
    {
      sub_1402A2780(*(_QWORD *)(a2 + 4456), *(_DWORD *)a2, v56, 7);
      *(_QWORD *)(*(_QWORD *)(a2 + 4456) + 24LL) += v56;
    }
  }
  *((_QWORD *)a3 + 27) += v56;
  sub_1403FCD70(n999, a2, v56);
  v59 = sub_1404E2140(&unk_14468BC40, 171);
  if ( v70 )
  {
    if ( v59 == 1 )
    {
      n0xF5_3 = (unsigned __int16)*v58;
      if ( (unsigned __int16)n0xF5_3 >= 0xF5u || !byte_144DF2DB0[n0xF5_3] )
        goto LABEL_88;
    }
    else if ( *((__int16 *)a3 + 92) < dword_1444D462C[*(int *)(a2 + 2012)] )
    {
      goto LABEL_88;
    }
  }
  if ( v72 && *((__int16 *)a3 + 92) < dword_1444D463C[*(int *)(a2 + 2012)]
    || (v65 = *(_QWORD *)(a2 + 1968), n0x38_4 = *(unsigned __int8 *)(v65 + 93), (unsigned __int8)n0x38_4 < 0x38u)
    && *(_BYTE *)(*(_QWORD *)(a2 + 1960) + 40 * n0x38_4 + 35) != 1
    || (n0x38_5 = *(unsigned __int8 *)(v65 + 126), (unsigned __int8)n0x38_5 < 0x38u)
    && *(_BYTE *)(*(_QWORD *)(a2 + 1960) + 40 * n0x38_5 + 35) != 1 )
  {
LABEL_88:
    v61 = *a3;
    v62 = *(_DWORD *)a2;
    v69 = a5;
LABEL_89:
    v63 = 0;
    if ( !a6 )
      v63 = a7;
    v64 = 0;
    goto LABEL_92;
  }
  v68 = sub_1403FC1B0(a1, a2, v56, (unsigned int)dword_1444D46D8, 0);
  v61 = *a3;
  v62 = *(_DWORD *)a2;
  v69 = a5;
  if ( v68 )
    goto LABEL_89;
  v63 = 0;
  v64 = v56;
  if ( !a6 )
    v63 = a7;
LABEL_92:
  sub_14041FF60(v62, v61, v64, v63, v69);
}
