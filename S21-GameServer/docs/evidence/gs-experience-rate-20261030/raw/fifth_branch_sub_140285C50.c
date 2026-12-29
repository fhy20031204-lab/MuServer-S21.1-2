// 0x140285c50  (shard_012.json, 一手伪码直出 2026-10-30)
void __fastcall sub_140285C50(__int64 a1, __int64 a2, __int64 a3, int a4, char a5)
{
  __int64 v6; // rbx
  int v7; // edi
  int i; // esi
  unsigned int n0x658F; // eax
  __int64 v10; // rbx
  int v11; // eax
  unsigned int v12; // r14d
  int v13; // ebp
  unsigned int v14; // esi
  unsigned int n0x658F_1; // eax
  __int64 v16; // rbx
  int v17; // eax
  int v18; // ecx
  bool v19; // zf
  int v20; // edx
  int v21; // edx
  int v22; // r12d
  int n65; // r10d
  int v24; // r8d
  double X; // xmm7_8
  int v26; // ebp
  int n5; // eax
  unsigned int n0x658F_2; // eax
  __int64 v29; // rbx
  int n0xF5_1; // r13d
  __int64 n0xF5; // rsi
  double v32; // xmm0_8
  double X_1; // xmm6_8
  double n10; // xmm0_8
  __int16 *v35; // rdi
  unsigned __int64 v36; // rbp
  int v37; // r14d
  __int64 v38; // rsi
  int n100; // esi
  int v40; // r12d
  __int64 v41; // r8
  unsigned __int64 n0xF5_2; // rcx
  _DWORD *v43; // rax
  int *v44; // rsi
  int v45; // eax
  int v46; // r11d
  unsigned __int64 v47; // rcx
  unsigned __int64 v48; // rbp
  int v49; // r14d
  int n100_1; // edi
  int v51; // esi
  __int64 v52; // r12
  unsigned __int64 n0xF5_3; // rcx
  _DWORD *v54; // rax
  unsigned __int64 v55; // r12
  int n100_2; // edi
  unsigned __int64 v57; // r8
  __int64 v58; // rdi
  unsigned __int64 v59; // rax
  int v60; // r8d
  __int64 v61; // rdx
  __int64 n0x38; // rax
  __int64 n0x38_1; // rax
  char v64; // al
  unsigned int v66; // [rsp+48h] [rbp-A0h]
  int v67; // [rsp+4Ch] [rbp-9Ch]
  int v69; // [rsp+54h] [rbp-94h]
  int v70; // [rsp+60h] [rbp-88h]
  int n5_1; // [rsp+64h] [rbp-84h]
  int v72; // [rsp+68h] [rbp-80h]
  __int16 *v73; // [rsp+70h] [rbp-78h]
  __int128 n257; // [rsp+78h] [rbp-70h]

  v6 = a2;
  if ( *(_DWORD *)(a2 + 692) > 0x658Fu || *(_WORD *)(a3 + 128) != 2 )
    return;
  v7 = 0;
  for ( i = 0; i < 5; ++i )
  {
    n0x658F = sub_1404E6960(&unk_14478EC40, *(unsigned int *)(v6 + 692), (unsigned int)i);
    if ( n0x658F > 0x658F )
      continue;
    v10 = qword_14A0FAE38[n0x658F];
    if ( *(_WORD *)(a3 + 358) != *(_WORD *)(v10 + 358) || (int)sub_1404A8AD0(a3, v10) >= 10 )
      goto LABEL_12;
    if ( !dword_1444D4970 )
    {
      LOWORD(v11) = *(_WORD *)(v10 + 184);
LABEL_9:
      v11 = (__int16)v11;
      if ( (__int16)v11 <= v7 )
        v11 = v7;
      v7 = v11;
LABEL_12:
      v6 = a2;
      continue;
    }
    v11 = *(__int16 *)(v10 + 184);
    if ( *(__int16 *)(v10 + 184) < 400 || *(_BYTE *)(v10 + 183) < 2u )
      goto LABEL_9;
    v20 = *(_DWORD *)(v10 + 1924);
    v6 = a2;
    v21 = v11 + v20;
    if ( v21 > v7 )
      v7 = v21;
  }
  v12 = 0;
  v13 = 0;
  v14 = 0;
  n257 = 0;
  while ( 2 )
  {
    n0x658F_1 = sub_1404E6960(&unk_14478EC40, *(unsigned int *)(v6 + 692), v14);
    if ( n0x658F_1 > 0x658F )
      goto LABEL_24;
    v16 = qword_14A0FAE38[n0x658F_1];
    if ( *(_WORD *)(v16 + 358) == *(_WORD *)(a3 + 358) && (int)sub_1404A8AD0(a3, v16) < 10 )
    {
      if ( dword_1444D4970 )
      {
        v17 = *(__int16 *)(v16 + 184);
        if ( *(__int16 *)(v16 + 184) < 400 || *(_BYTE *)(v16 + 183) < 2u )
          goto LABEL_20;
        v18 = v17 + *(_DWORD *)(v16 + 1924) + 200;
        if ( v18 >= v7 )
          v18 = v17 + *(_DWORD *)(v16 + 1924);
      }
      else
      {
        LOWORD(v17) = *(_WORD *)(v16 + 184);
LABEL_20:
        v18 = (__int16)v17 + 200;
        if ( v18 >= v7 )
          v18 = (__int16)v17;
      }
      ++v13;
      v12 += v18;
      *((_BYTE *)&n257 + *(unsigned __int16 *)(v16 + 180)) = 1;
    }
    v6 = a2;
LABEL_24:
    if ( (int)++v14 < 5 )
      continue;
    break;
  }
  v66 = v12;
  v70 = v13;
  if ( v13 )
  {
    v67 = v13 - 1;
    if ( (_WORD)n257 == 257 && BYTE2(n257) == 1 )
      goto LABEL_49;
    if ( BYTE4(n257) == 1 )
    {
      if ( BYTE3(n257) == 1 )
      {
        v19 = BYTE5(n257) == 1;
        goto LABEL_41;
      }
      if ( BYTE5(n257) == 1 )
      {
        v19 = BYTE6(n257) == 1;
LABEL_41:
        if ( v19 )
          goto LABEL_49;
      }
    }
    if ( (_BYTE)n257 == 1 && BYTE2(n257) == 1 && (BYTE7(n257) == 1 || BYTE8(n257) == 1)
      || (v22 = dword_1444D4B14[v13] * v13, v72 = v22, (_BYTE)n257 == 1) && BYTE2(n257) == 1 && BYTE9(n257) == 1 )
    {
LABEL_49:
      v22 = dword_1444D4B28[v13] * v13;
      v72 = v22;
    }
    n65 = *(__int16 *)(a3 + 184);
    v24 = n65 * (n65 + 25) / 3;
    if ( n65 + 10 < (int)v12 / v13 )
      v24 = v24 * (n65 + 10) / ((int)v12 / v13);
    if ( n65 >= 65 )
      v24 += n65 / 4 * (n65 - 64);
    X = ::X;
    *(_QWORD *)(a3 + 216) = 0;
    if ( v24 < 0 )
      v24 = 0;
    v26 = v24 + v24 / 4;
    n5 = 0;
    v69 = v26;
    n5_1 = 0;
    while ( 2 )
    {
      n0x658F_2 = sub_1404E6960(&unk_14478EC40, *(unsigned int *)(v6 + 692), (unsigned int)n5);
      if ( n0x658F_2 > 0x658F )
        goto LABEL_115;
      v29 = qword_14A0FAE38[n0x658F_2];
      n0xF5_1 = *(unsigned __int16 *)(a3 + 358);
      n0xF5 = *(unsigned __int16 *)(v29 + 358);
      if ( (_WORD)n0xF5 != (_WORD)n0xF5_1 )
        goto LABEL_114;
      v32 = j_pow((float)((float)*(__int16 *)(a3 + 354) - (float)*(__int16 *)(v29 + 354)), X);
      X_1 = v32 + j_pow((float)((float)*(__int16 *)(a3 + 352) - (float)*(__int16 *)(v29 + 352)), X);
      n10 = X_1 < 0.0 ? j_sqrt(X_1) : sqrt(X_1);
      if ( (int)n10 >= 10 )
        goto LABEL_114;
      v35 = (__int16 *)(v29 + 184);
      if ( dword_1444D4970 && *v35 >= 400 && *(_BYTE *)(v29 + 183) >= 2u )
      {
        v73 = (__int16 *)(v29 + 184);
        v36 = (*(_DWORD *)(v29 + 2568) + *(_DWORD *)(v29 + 3132) + *(_DWORD *)(v29 + 2576) * v67)
            * (unsigned __int64)(dword_1444D461C[*(int *)(v29 + 2012)]
                               * (v22
                                * v26
                                * (*v35 + *(_DWORD *)(v29 + 1924))
                                / v12
                                / 0x64))
            / 0x64;
        if ( (_DWORD)n0xF5 == 63 )
        {
          v37 = *(_DWORD *)(v29 + 2572);
LABEL_68:
          v38 = 17 * n0xF5;
          if ( (unsigned int)dword_143265588[v38] <= 0xF4 )
          {
            n100 = dword_143265594[v38];
            if ( n100 == -1 )
              n100 = 100;
          }
          else
          {
            n100 = 100;
          }
        }
        else
        {
          v37 = 0;
          if ( (unsigned __int16)n0xF5 < 0xF5u )
            goto LABEL_68;
          n100 = 100;
        }
        v40 = *(unsigned __int16 *)(a3 + 180);
        v41 = (int)sub_1402D49C0(0x40000000u, v29, 1, 100, -1, -1, v40, *(__int16 *)(a3 + 184));
        n0xF5_2 = v36 * (v37 + n100) / 0x64;
        v43 = (_DWORD *)qword_140BBA060;
        *(_QWORD *)&n257 = n0xF5_2 * v41 / 0x64;
        if ( qword_140BBA060 == qword_140BBA068 )
        {
          v73 = (__int16 *)(v29 + 184);
        }
        else
        {
          do
          {
            if ( *v43 == v40 )
            {
              n0xF5_2 = (unsigned int)v43[1];
              if ( (_DWORD)n0xF5_2 == -1 || (_DWORD)n0xF5_2 == n0xF5_1 )
                break;
            }
            v43 += 14;
          }
          while ( v43 != (_DWORD *)qword_140BBA068 );
        }
        v44 = (int *)(v29 + 2012);
        v45 = sub_14035D130(n0xF5_2, v29);
        v47 = n257 * v46;
LABEL_97:
        v57 = v47 / 0x64 * v45 / 0x64;
        if ( dword_140B6F050 && dword_140B6F058 == 1 )
          v57 = dword_140B6F064 * v57 / 0x64;
        v58 = (unsigned int)v57;
        v59 = v57 / v70;
        *(_QWORD *)(a3 + 216) += (unsigned int)v59;
        sub_1403FCD70((unsigned int)v59, v29, (unsigned int)v57);
        if ( (!dword_1444D4970
           || *v73 < 400
           || *(_BYTE *)(v29 + 183) < 2u
           || *(__int16 *)(a3 + 184) >= dword_1444D462C[*v44])
          && ((v61 = *(_QWORD *)(v29 + 1968), n0x38 = *(unsigned __int8 *)(v61 + 93), (unsigned __int8)n0x38 >= 0x38u)
           || *(_BYTE *)(*(_QWORD *)(v29 + 1960) + 40 * n0x38 + 35) == 1)
          && ((n0x38_1 = *(unsigned __int8 *)(v61 + 126), (unsigned __int8)n0x38_1 >= 0x38u)
           || *(_BYTE *)(*(_QWORD *)(v29 + 1960) + 40 * n0x38_1 + 35) == 1) )
        {
          v64 = sub_1403FC1B0(&off_144340B10, v29, v58, (unsigned int)dword_1444D46D8, 1);
          v60 = 0;
          if ( !v64 )
            v60 = v58;
        }
        else
        {
          v60 = 0;
        }
        sub_14041FF60(*(_DWORD *)v29, *(_DWORD *)a3, v60, a4, a5);
        v12 = v66;
        v26 = v69;
LABEL_114:
        v6 = a2;
LABEL_115:
        v22 = v72;
        n5 = n5_1 + 1;
        n5_1 = n5;
        if ( n5 >= 5 )
          return;
        continue;
      }
      break;
    }
    v73 = (__int16 *)(v29 + 184);
    v48 = (*(_DWORD *)(v29 + 2564) + *(_DWORD *)(v29 + 3128) + *(_DWORD *)(v29 + 2576) * v67)
        * (unsigned __int64)(dword_1444D460C[*(int *)(v29 + 2012)] * (v22 * v26 * *v35 / v12 / 0x64))
        / 0x64;
    if ( (_DWORD)n0xF5 == 63 )
    {
      v49 = *(_DWORD *)(v29 + 2572);
LABEL_84:
      if ( (unsigned int)dword_143265588[17 * n0xF5] <= 0xF4 )
      {
        n100_1 = dword_143265594[17 * n0xF5];
        if ( n100_1 == -1 )
          n100_1 = 100;
      }
      else
      {
        n100_1 = 100;
      }
    }
    else
    {
      v49 = 0;
      if ( (unsigned __int16)n0xF5 < 0xF5u )
        goto LABEL_84;
      n100_1 = 100;
    }
    v51 = *(unsigned __int16 *)(a3 + 180);
    v52 = (int)sub_1402D49C0(0x40000000u, v29, 0, 100, -1, -1, v51, *(__int16 *)(a3 + 184));
    n0xF5_3 = v48 * (v49 + n100_1) / 0x64;
    v54 = (_DWORD *)qword_140BBA060;
    v55 = n0xF5_3 * v52 / 0x64;
    if ( qword_140BBA060 == qword_140BBA068 )
    {
LABEL_95:
      n100_2 = 100;
    }
    else
    {
      while ( 1 )
      {
        if ( *v54 == v51 )
        {
          n0xF5_3 = (unsigned int)v54[1];
          if ( (_DWORD)n0xF5_3 == -1 || (_DWORD)n0xF5_3 == n0xF5_1 )
            break;
        }
        v54 += 14;
        if ( v54 == (_DWORD *)qword_140BBA068 )
          goto LABEL_95;
      }
      n100_2 = v54[8];
      if ( n100_2 == -1 )
        n100_2 = 100;
    }
    v45 = sub_14035D070(n0xF5_3, v29);
    v44 = (int *)(v29 + 2012);
    v47 = v55 * n100_2;
    goto LABEL_97;
  }
}
