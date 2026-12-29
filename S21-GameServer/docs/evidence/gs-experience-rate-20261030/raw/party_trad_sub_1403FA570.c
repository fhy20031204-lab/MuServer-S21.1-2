// 0x1403fa570  (shard_016.json, 一手伪码直出 2026-10-30)
// Hidden C++ exception states: #wind=1
__int64 __fastcall sub_1403FA570(__int64 a1, __int64 a2, _DWORD *a3, int a4, char a5)
{
  __int64 v6; // rbx
  __int64 n10; // rax
  int v8; // edi
  int i; // esi
  unsigned int n0x658F; // eax
  __int64 v11; // rbx
  __int16 n400; // cx
  unsigned __int8 n2; // dl
  int v14; // edx
  int j; // esi
  int v16; // r15d
  int v17; // r12d
  int v18; // r14d
  __int64 v19; // rbx
  __int16 n400_1; // ax
  unsigned __int8 n2_1; // cl
  int v22; // edx
  int v23; // eax
  int v24; // ecx
  __int64 v25; // rcx
  __int16 *v26; // r10
  char v27; // bl
  unsigned __int8 n2_2; // al
  bool v29; // r9
  __int64 v30; // r15
  __int64 v31; // rax
  int v32; // ecx
  bool v33; // zf
  int v34; // ecx
  int v35; // r14d
  int v36; // r14d
  int n65; // edi
  int v38; // r8d
  __int64 v39; // rsi
  __m128i si128; // xmm8
  double X; // xmm7_8
  unsigned int n0x658F_1; // eax
  _DWORD *p_n26000; // rdi
  __int64 n0xF5; // rbx
  int n0xF5_4; // r12d
  double v46; // xmm0_8
  double X_1; // xmm6_8
  double n10_1; // xmm0_8
  __int16 *v49; // rcx
  bool v50; // r8
  unsigned __int8 n2_3; // dl
  bool v52; // al
  __int64 v53; // r15
  int v54; // esi
  __int64 v55; // rbx
  int n100_1; // ebx
  int v57; // r14d
  __int64 v58; // rsi
  _DWORD *n0xF5_5; // rax
  __int64 n0xF5_6; // rcx
  __int64 n0xF5_7; // rdx
  int n100_2; // ebx
  int v63; // eax
  __int64 v64; // rcx
  int v65; // r9d
  unsigned __int64 v66; // r10
  __int64 v67; // r11
  unsigned __int8 *v68; // r8
  __int64 n0x38_3; // rax
  __int64 v70; // rdx
  __int64 v71; // r10
  __int64 n0x38; // rax
  __int64 n0x38_1; // rax
  __int64 n0x38_2; // rax
  __int64 v75; // rcx
  int v76; // r14d
  __int64 v77; // rbx
  int n100; // ebx
  int v79; // r15d
  __int64 v80; // rbx
  _DWORD *n0xF5_1; // rax
  unsigned __int64 n0xF5_2; // rcx
  __int64 n0xF5_3; // rdx
  int v84; // r11d
  __int64 v85; // rbx
  __int64 n999; // rcx
  __int64 n0x658F_2; // rax
  __int64 v88; // rcx
  __int16 n6; // ax
  __int64 v90; // rbx
  __int64 n999_1; // rcx
  char v92; // al
  __int64 n0xF5_8; // rax
  int v94; // r8d
  __int64 v95; // rdx
  __int64 n0x38_4; // rax
  __int64 n0x38_5; // rax
  __int64 v98; // rcx
  bool v99; // [rsp+48h] [rbp-A1h]
  bool v100; // [rsp+49h] [rbp-A0h]
  int v101; // [rsp+4Ch] [rbp-9Dh]
  int v102; // [rsp+50h] [rbp-99h]
  int v104; // [rsp+60h] [rbp-89h]
  float v106; // [rsp+68h] [rbp-81h] BYREF
  int n10_2; // [rsp+6Ch] [rbp-7Dh]
  __int64 v108; // [rsp+70h] [rbp-79h]
  __int64 v109; // [rsp+78h] [rbp-71h]
  int v110[2]; // [rsp+80h] [rbp-69h] BYREF
  __int64 v111; // [rsp+88h] [rbp-61h]
  __int128 CharacterExpPenalty; // [rsp+90h] [rbp-59h] BYREF
  __m128i si128_1; // [rsp+A0h] [rbp-49h]
  __int128 v114; // [rsp+B0h] [rbp-39h] BYREF

  v6 = a2;
  v111 = a1;
  n10 = sub_1404E6E90(&unk_14478EC40, *(unsigned int *)(a2 + 692));
  if ( !(_BYTE)n10 || *((_WORD *)a3 + 64) != 2 || dword_1444D42A8 == 1 )
    return n10;
  v8 = 0;
  for ( i = 0; i < 5; ++i )
  {
    n0x658F = sub_1404E6960(&unk_14478EC40, *(unsigned int *)(v6 + 692), (unsigned int)i);
    if ( n0x658F > 0x658F )
      continue;
    v11 = n0x658F_30[n0x658F];
    if ( *((_WORD *)a3 + 179) != *(_WORD *)(v11 + 358) || (int)sub_1404A8AD0(a3, v11) >= 10 )
      goto LABEL_21;
    if ( !dword_1444D4970 || (n400 = *(_WORD *)(v11 + 184), n400 < 400) || *(_BYTE *)(v11 + 183) < 2u )
    {
      if ( !dword_1444D4984
        || !dword_1444D4970
        || (n400 = *(_WORD *)(v11 + 184), n400 < 400)
        || (n2 = *(_BYTE *)(v11 + 183), n2 < 2u)
        || *(_DWORD *)(v11 + 1924) < dword_1444D4980
        || n2 < 3u )
      {
        if ( *(__int16 *)(v11 + 184) > v8 )
          v8 = *(__int16 *)(v11 + 184);
LABEL_21:
        v6 = a2;
        continue;
      }
    }
    v14 = (unsigned __int16)n400 + *(_DWORD *)(v11 + 1924);
    v6 = a2;
    if ( v14 > v8 )
      v8 = v14;
  }
  v104 = 0;
  v101 = 0;
  v114 = 0;
  for ( j = 0; j < 5; ++j )
  {
    n10 = sub_1404E6960(&unk_14478EC40, *(unsigned int *)(v6 + 692), (unsigned int)j);
    v16 = dword_1444D4984;
    v17 = dword_1444D4980;
    v18 = dword_1444D4970;
    if ( (unsigned int)n10 > 0x658F )
    {
      v24 = v101;
    }
    else
    {
      v19 = n0x658F_30[(int)n10];
      n10 = *((unsigned __int16 *)a3 + 179);
      if ( *(_WORD *)(v19 + 358) == (_WORD)n10 && (n10 = sub_1404A8AD0(a3, v19), (int)n10 < 10) )
      {
        if ( v18 && (n400_1 = *(_WORD *)(v19 + 184), n400_1 >= 400) && *(_BYTE *)(v19 + 183) >= 2u
          || v16
          && v18
          && (n400_1 = *(_WORD *)(v19 + 184), n400_1 >= 400)
          && (n2_1 = *(_BYTE *)(v19 + 183), n2_1 >= 2u)
          && *(_DWORD *)(v19 + 1924) >= v17
          && n2_1 >= 3u )
        {
          v22 = (unsigned __int16)n400_1 + *(_DWORD *)(v19 + 1924);
          v23 = v22 + 200;
          if ( v22 + 200 >= v8 )
            v23 = v22;
        }
        else
        {
          v23 = *(__int16 *)(v19 + 184) + 200;
          if ( v23 >= v8 )
            v23 = *(__int16 *)(v19 + 184);
        }
        v104 += v23;
        v24 = ++v101;
        n10 = *(unsigned __int16 *)(v19 + 180);
        *((_BYTE *)&v114 + n10) = 1;
      }
      else
      {
        v24 = v101;
      }
      v6 = a2;
    }
  }
  if ( !v24 )
    return n10;
  if ( !v18 )
  {
    v25 = a2;
    v26 = (__int16 *)(a2 + 184);
    goto LABEL_52;
  }
  v26 = (__int16 *)(v6 + 184);
  if ( *(__int16 *)(v6 + 184) < 400 || *(_BYTE *)(v6 + 183) < 2u )
  {
    v25 = a2;
LABEL_52:
    v27 = 0;
  }
  else
  {
    v27 = 1;
    v25 = a2;
  }
  v29 = false;
  if ( v16 )
  {
    if ( v18 )
    {
      if ( *v26 >= 400 )
      {
        n2_2 = *(_BYTE *)(v25 + 183);
        if ( n2_2 >= 2u && *(_DWORD *)(v25 + 1924) >= v17 && n2_2 >= 3u )
          v29 = true;
      }
    }
  }
  if ( !v27 && !v29 )
  {
    v30 = v101;
    v31 = 4LL * v101 - 4;
    goto LABEL_64;
  }
  v30 = v101;
  v108 = v101;
  v31 = 4LL * v101 - 4;
  v34 = *(_DWORD *)((char *)&unk_1444D4B6C + v31);
  if ( v34 <= 0 )
  {
LABEL_64:
    v32 = *(_DWORD *)((char *)&unk_1444D4B18 + v31) * v30;
    v108 = v30;
  }
  else
  {
    v32 = v101 * v34;
  }
  v102 = v32;
  if ( (_BYTE)v114 == 1 && *(_WORD *)((char *)&v114 + 1) == 257 )
    goto LABEL_209;
  if ( BYTE4(v114) == 1 )
  {
    if ( BYTE3(v114) == 1 )
    {
      v33 = BYTE5(v114) == 1;
      goto LABEL_74;
    }
    if ( BYTE5(v114) == 1 )
    {
      v33 = BYTE6(v114) == 1;
LABEL_74:
      if ( v33 )
        goto LABEL_209;
    }
  }
  if ( (_BYTE)v114 == 1 && (BYTE2(v114) == 1 && BYTE7(v114) == 1 || BYTE3(v114) == 1 && BYTE8(v114) == 1)
    || BYTE1(v114) == 1 && BYTE5(v114) == 1 && BYTE9(v114) == 1
    || *(_WORD *)((char *)&v114 + 11) == 257 && BYTE1(v114) == 1 )
  {
LABEL_209:
    if ( (v27 || v29) && (v36 = *(_DWORD *)((char *)&unk_1444D4B80 + v31), v36 > 0) )
    {
      v35 = v30 * v36;
      v102 = v35;
    }
    else
    {
      v35 = *(_DWORD *)&algn_1444D4B2C[v31] * v30;
      v102 = v35;
    }
  }
  else
  {
    v35 = v32;
  }
  n65 = *((__int16 *)a3 + 92);
  v38 = n65 * (n65 + 25) / 3;
  if ( n65 + 10 < v104 / (int)v30 )
    v38 = v38 * (n65 + 10) / (v104 / (int)v30);
  if ( n65 < 65 )
  {
LABEL_96:
    v39 = a2;
  }
  else
  {
    if ( (_DWORD)v30 == 1 )
    {
      v38 += n65 / 4 * (n65 - 64);
      goto LABEL_96;
    }
    if ( !v27 && !v29 )
    {
      v38 += 200 - *v26 / 5;
      goto LABEL_96;
    }
    v39 = a2;
    v38 += 200 - (*(_DWORD *)(a2 + 1924) + *v26) / 5;
  }
  if ( v38 < 0 )
    v38 = 0;
  v109 = v38 + v38 / 4;
  *((_QWORD *)a3 + 27) = 0;
  LODWORD(n10) = 0;
  n10_2 = 0;
  si128 = _mm_load_si128(xmmword_14083FB70);
  X = ::X;
  while ( 2 )
  {
    n0x658F_1 = sub_1404E6960(&unk_14478EC40, *(unsigned int *)(v39 + 692), (unsigned int)n10);
    if ( n0x658F_1 > 0x658F )
      goto LABEL_206;
    p_n26000 = (_DWORD *)n0x658F_30[n0x658F_1];
    n0xF5 = *((unsigned __int16 *)p_n26000 + 179);
    n0xF5_4 = *((unsigned __int16 *)a3 + 179);
    if ( (_WORD)n0xF5 != (_WORD)n0xF5_4 )
      goto LABEL_206;
    v46 = j_pow((float)((float)*((__int16 *)a3 + 177) - (float)*((__int16 *)p_n26000 + 177)), X);
    X_1 = v46 + j_pow((float)((float)*((__int16 *)a3 + 176) - (float)*((__int16 *)p_n26000 + 176)), X);
    n10_1 = X_1 < 0.0 ? j_sqrt(X_1) : sqrt(X_1);
    if ( (int)n10_1 >= 10 )
      goto LABEL_206;
    v49 = (__int16 *)(p_n26000 + 46);
    v50 = dword_1444D4970 && *v49 >= 400 && *((_BYTE *)p_n26000 + 183) >= 2u;
    v100 = v50;
    v52 = false;
    if ( dword_1444D4984 )
    {
      if ( dword_1444D4970 )
      {
        if ( *v49 >= 400 )
        {
          n2_3 = *((_BYTE *)p_n26000 + 183);
          if ( n2_3 >= 2u && p_n26000[481] >= dword_1444D4980 && n2_3 >= 3u )
            v52 = true;
        }
      }
    }
    v99 = v52;
    if ( v50 || v52 )
    {
      if ( sub_14000FF70(v109 * v35 * (__int64)(p_n26000[481] + *v49) / v104, (__int64)p_n26000) )
        v65 += p_n26000[645];
      v68 = *((unsigned __int8 **)p_n26000 + 246);
      n0x38_3 = v68[261];
      if ( (unsigned __int8)n0x38_3 < 0x38u )
      {
        v70 = *((_QWORD *)p_n26000 + 245);
        v71 = 5 * n0x38_3;
        if ( *(_BYTE *)(v70 + 40 * n0x38_3 + 35) != 1 )
        {
          if ( (n0x38 = v68[306], (unsigned __int8)n0x38 < 0x38u) && *(_BYTE *)(v70 + 40 * n0x38 + 35) != 1
            || (n0x38_1 = v68[303], (unsigned __int8)n0x38_1 < 0x38u) && *(_BYTE *)(v70 + 40 * n0x38_1 + 35) != 1
            || (n0x38_2 = v68[582], (unsigned __int8)n0x38_2 < 0x38u) && *(_BYTE *)(v70 + 40 * n0x38_2 + 35) != 1 )
          {
            v65 += *(unsigned __int16 *)(v70 + 8 * v71 + 23);
          }
        }
        v66 = 0x140000000uLL;
      }
      v75 = v67 * (v65 + p_n26000[644] * ((int)v30 - 1));
      if ( (_DWORD)n0xF5 == 63 )
      {
        v76 = p_n26000[643];
      }
      else
      {
        v76 = 0;
        if ( (unsigned __int16)n0xF5 >= 0xF5u )
          goto LABEL_161;
      }
      v77 = 68 * n0xF5;
      if ( *(_DWORD *)(v77 + v66 + 52843912) <= 0xF4u )
      {
        n100 = *(_DWORD *)(v77 + v66 + 52843924);
        if ( n100 == -1 )
          n100 = 100;
LABEL_162:
        v79 = *((unsigned __int16 *)a3 + 90);
        v80 = v75
            / 100
            * (v76 + n100)
            / 100
            * (int)sub_1402D49C0(v75, (__int64)p_n26000, 1, 0x64u, -1, -1, v79, *((__int16 *)a3 + 92))
            / 100;
        n0xF5_1 = (_DWORD *)::n0xF5_1;
        n0xF5_2 = n0xF5_0;
        if ( ::n0xF5_1 != n0xF5_0 )
        {
          n0xF5_3 = n0xF5_0;
          do
          {
            if ( *n0xF5_1 == v79 )
            {
              n0xF5_2 = (unsigned int)n0xF5_1[1];
              if ( (_DWORD)n0xF5_2 == -1 || (_DWORD)n0xF5_2 == n0xF5_4 )
                break;
              n0xF5_2 = n0xF5_3;
            }
            n0xF5_1 += 14;
            n0xF5_3 = n0xF5_2;
          }
          while ( n0xF5_1 != (_DWORD *)n0xF5_2 );
        }
        v63 = sub_14035D130(n0xF5_2, p_n26000);
        v64 = v80 * v84;
        goto LABEL_170;
      }
LABEL_161:
      n100 = 100;
      goto LABEL_162;
    }
    v53 = dword_1444D460C[p_n26000[503]]
        * v109
        * v35
        * (__int64)*v49
        / v104
        / 100
        * (p_n26000[641] + p_n26000[782] + p_n26000[644] * ((int)v30 - 1))
        / 100;
    if ( (_DWORD)n0xF5 == 63 )
    {
      v54 = p_n26000[643];
      goto LABEL_128;
    }
    v54 = 0;
    if ( (unsigned __int16)n0xF5 >= 0xF5u )
      goto LABEL_131;
LABEL_128:
    v55 = 17 * n0xF5;
    if ( (unsigned int)dword_143265588[v55] > 0xF4 )
    {
LABEL_131:
      n100_1 = 100;
      goto LABEL_132;
    }
    n100_1 = dword_143265594[v55];
    if ( n100_1 == -1 )
      n100_1 = 100;
LABEL_132:
    v57 = *((unsigned __int16 *)a3 + 90);
    v58 = v53
        * (n100_1 + v54)
        / 100
        * (int)sub_1402D49C0(0x140000000LL, (__int64)p_n26000, 0, 0x64u, -1, -1, v57, *((__int16 *)a3 + 92))
        / 100;
    n0xF5_5 = (_DWORD *)::n0xF5_1;
    n0xF5_6 = n0xF5_0;
    if ( ::n0xF5_1 == n0xF5_0 )
    {
LABEL_139:
      n100_2 = 100;
      goto LABEL_140;
    }
    n0xF5_7 = n0xF5_0;
    while ( 2 )
    {
      if ( *n0xF5_5 != v57 )
      {
LABEL_138:
        n0xF5_5 += 14;
        n0xF5_7 = n0xF5_6;
        if ( n0xF5_5 == (_DWORD *)n0xF5_6 )
          goto LABEL_139;
        continue;
      }
      break;
    }
    n0xF5_6 = (unsigned int)n0xF5_5[1];
    if ( (_DWORD)n0xF5_6 != -1 && (_DWORD)n0xF5_6 != n0xF5_4 )
    {
      n0xF5_6 = n0xF5_7;
      goto LABEL_138;
    }
    n100_2 = n0xF5_5[8];
    if ( n100_2 == -1 )
      n100_2 = 100;
LABEL_140:
    v63 = sub_14035D070(n0xF5_6, (__int64)p_n26000);
    v64 = v58 * n100_2;
LABEL_170:
    v85 = v64 / 100 * v63 / 100;
    if ( (unsigned __int8)sub_1404E2140(&unk_14468BC40, 8) == 1 )
      v85 = v85 * (unsigned int)sub_140337970(n999, p_n26000) / 100;
    if ( dword_140B6F050 && dword_140B6F058 == 1 )
      v85 = v85 * dword_140B6F064 / 100;
    if ( *((_BYTE *)a3 + 5712) == 1 )
    {
      n0x658F_2 = (int)a3[1430];
      if ( (unsigned int)n0x658F_2 <= 0x658F
        && (v88 = n0x658F_30[n0x658F_2], *(_DWORD *)(v88 + 24) == 3)
        && ((n6 = *(_WORD *)(v88 + 128), n6 == 1) || n6 == 6)
        && *(char *)(v88 + 30) <= 0
        && !*(_BYTE *)(v88 + 3432) )
      {
        v85 = v85 * *(int *)(v88 + 5704) / 100;
      }
      else
      {
        LODWORD(v85) = 0;
      }
    }
    v106 = 1.0;
    *(_QWORD *)&v114 = &v106;
    v110[0] = *a3;
    v110[1] = *p_n26000;
    CharacterExpPenalty = 0;
    si128_1 = 0;
    *(_QWORD *)&CharacterExpPenalty = sub_14000FCD0(0x20u);
    si128_1 = si128;
    strcpy((char *)CharacterExpPenalty, "CharacterExpPenalty");
    sub_1402F7260(*(unsigned int *)((char *)&xmmword_14079F0D0 + 15), (__int64)&CharacterExpPenalty, v110, &v114);
    sub_14001E500((char **)&CharacterExpPenalty);
    v90 = (unsigned int)(int)(float)((float)(int)v85 * v106);
    *((_QWORD *)a3 + 27) += v90 / v108;
    sub_1403FCD70(n999_1, p_n26000, v90);
    v92 = sub_1404E2140(&unk_14468BC40, 171);
    if ( !v100 )
      goto LABEL_191;
    if ( v92 != 1 )
    {
      if ( *((__int16 *)a3 + 92) < dword_1444D462C[p_n26000[503]] )
      {
        sub_14041FF60(*p_n26000, *a3, 0, a4, a5);
        v39 = a2;
        goto LABEL_205;
      }
LABEL_191:
      v39 = a2;
      goto LABEL_192;
    }
    v39 = a2;
    n0xF5_8 = *(unsigned __int16 *)(a2 + 358);
    if ( (unsigned __int16)n0xF5_8 >= 0xF5u || !byte_144DF2DB0[n0xF5_8] )
    {
LABEL_188:
      v94 = 0;
      goto LABEL_204;
    }
LABEL_192:
    if ( v99 && *((__int16 *)a3 + 92) < dword_1444D463C[p_n26000[503]] )
    {
      v94 = 0;
    }
    else
    {
      v95 = *((_QWORD *)p_n26000 + 246);
      n0x38_4 = *(unsigned __int8 *)(v95 + 93);
      if ( (unsigned __int8)n0x38_4 < 0x38u && *(_BYTE *)(*((_QWORD *)p_n26000 + 245) + 40 * n0x38_4 + 35) != 1 )
        goto LABEL_188;
      n0x38_5 = *(unsigned __int8 *)(v95 + 126);
      if ( (unsigned __int8)n0x38_5 >= 0x38u || *(_BYTE *)(*((_QWORD *)p_n26000 + 245) + 40 * n0x38_5 + 35) == 1 )
      {
        if ( (unsigned __int8)sub_1403FC1B0(v111, p_n26000, v90, (unsigned int)dword_1444D46D8, 1) )
          LODWORD(v90) = 0;
        else
          sub_14030D380(v98, *(_DWORD *)v39, *((unsigned __int16 *)a3 + 90), v90);
        v94 = v90;
      }
      else
      {
        v94 = 0;
      }
    }
LABEL_204:
    sub_14041FF60(*p_n26000, *a3, v94, a4, a5);
LABEL_205:
    LODWORD(v30) = v101;
LABEL_206:
    n10 = (unsigned int)(n10_2 + 1);
    n10_2 = n10;
    v35 = v102;
    if ( (int)n10 < 5 )
      continue;
    return n10;
  }
}
