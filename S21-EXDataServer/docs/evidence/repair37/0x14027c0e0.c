__int64 __fastcall sub_14027C0E0(__int64 a1, __int64 a2)
{
  int v2; // eax
  __int64 v4; // xmm0_8
  __int64 n0x658F; // rcx
  __int64 n0x13; // rsi
  int v7; // eax
  __int64 v8; // xmm0_8
  __int64 v9; // rax
  __int64 Str2; // rdx
  __int64 v11; // xmm0_8
  int *v12; // rdi
  int n3; // ebx
  __int64 v14; // rax
  __int64 v15; // rcx
  __int64 v17; // r8
  __int64 v18; // r14
  __m128i v19; // xmm1
  __int64 n26000; // rdx
  float v21; // xmm1_4
  unsigned __int64 n0x77359400; // rcx
  unsigned __int64 n5_1; // r15
  __int64 v24; // r12
  __int64 v25; // rsi
  __int64 n0x2BFF_1; // rax
  __int64 n0xFA_1; // r8
  __int64 *v28; // rbx
  __int64 v29; // rdx
  __int64 v30; // rax
  __int64 n0xFA; // rcx
  __int64 v32; // rcx
  __int64 n0xFA_3; // r8
  __int64 v34; // rdx
  __int64 v35; // rax
  __int64 n0xFA_2; // rcx
  __int64 v37; // rcx
  __int64 n0xFA_5; // r8
  __int64 v39; // rdx
  __int64 v40; // rax
  __int64 n0xFA_4; // rcx
  __int64 v42; // rcx
  __int64 n0xFA_7; // r8
  __int64 v44; // rdx
  __int64 v45; // rax
  __int64 n0xFA_6; // rcx
  __int64 v47; // rcx
  __int64 n0xFA_9; // r8
  __int64 v49; // rdx
  __int64 v50; // rax
  __int64 n0xFA_8; // rcx
  __int64 v52; // rcx
  __int64 n0x2BFF; // rax
  __int64 v54; // rcx
  __int64 v55; // rbx
  int v56; // r8d
  __int64 v57; // rcx
  int n2000000000; // eax
  __int64 n2000000000_1; // rdx
  __int64 v60; // rdx
  __int64 v61; // rcx
  __int64 n2000000000_2; // rdx
  __int64 v63; // rcx
  __int64 v64; // rcx
  int v65; // eax
  __int64 v66; // xmm0_8
  int v67; // eax
  __int64 v68; // r8
  __int64 v69; // rdx
  __int64 v70; // rcx
  int v71; // eax
  __int64 v72; // rdx
  __int64 v73; // rcx
  int v74; // eax
  __int64 v75; // rdx
  __int64 v76; // rcx
  int v77; // [rsp+30h] [rbp-D0h]
  __int64 v78; // [rsp+38h] [rbp-C8h] BYREF
  int v79; // [rsp+40h] [rbp-C0h]
  char v80; // [rsp+44h] [rbp-BCh]
  int n2082603204; // [rsp+48h] [rbp-B8h] BYREF
  char n12; // [rsp+4Ch] [rbp-B4h]
  char n2_1; // [rsp+5Ch] [rbp-A4h]
  char v84; // [rsp+5Dh] [rbp-A3h]
  char v85; // [rsp+5Eh] [rbp-A2h]
  _QWORD v86[3]; // [rsp+5Fh] [rbp-A1h]
  int n2082734274; // [rsp+78h] [rbp-88h] BYREF
  char n16; // [rsp+7Ch] [rbp-84h]
  _BYTE v89[11]; // [rsp+7Dh] [rbp-83h]
  _BYTE v90[11]; // [rsp+88h] [rbp-78h]
  int v91; // [rsp+94h] [rbp-6Ch]
  int v92; // [rsp+98h] [rbp-68h]
  int n2088239298; // [rsp+A0h] [rbp-60h] BYREF
  char n5; // [rsp+A4h] [rbp-5Ch]
  _BYTE v95[11]; // [rsp+A5h] [rbp-5Bh]
  _BYTE v96[11]; // [rsp+B0h] [rbp-50h]
  int v97; // [rsp+BCh] [rbp-44h]
  char n2; // [rsp+C0h] [rbp-40h]
  __int64 v99; // [rsp+C8h] [rbp-38h]
  __int64 v100; // [rsp+D0h] [rbp-30h]
  _BYTE v101[11]; // [rsp+D8h] [rbp-28h]
  _BYTE v102[11]; // [rsp+E3h] [rbp-1Dh]
  int n0x658F_1; // [rsp+F0h] [rbp-10h]
  int v104; // [rsp+F4h] [rbp-Ch]
  int n0x13_1; // [rsp+F8h] [rbp-8h]
  __int64 v106; // [rsp+FCh] [rbp-4h]
  __int128 v107; // [rsp+104h] [rbp+4h]

  v2 = *(_DWORD *)(a2 + 47);
  *(_QWORD *)v95 = *(_QWORD *)(a2 + 40);
  v4 = *(_QWORD *)(a2 + 51);
  n0x658F = *(int *)(a2 + 36);
  n0x13 = *(int *)(a2 + 88);
  *(_DWORD *)&v95[7] = v2;
  v7 = *(_DWORD *)(a2 + 58);
  *(_QWORD *)v96 = v4;
  v8 = *(_QWORD *)(a2 + 5);
  *(_DWORD *)&v96[7] = v7;
  v97 = *(_DWORD *)(a2 + 80);
  v99 = *(_QWORD *)(a2 + 64);
  v9 = *(_QWORD *)(a2 + 72);
  Str2 = a2 + 5;
  v100 = v9;
  *(_QWORD *)v101 = v8;
  v11 = *(_QWORD *)(a2 + 24);
  *(_DWORD *)&v101[7] = *(_DWORD *)(Str2 + 7);
  LODWORD(v9) = *(_DWORD *)(a2 + 31);
  *(_QWORD *)v102 = v11;
  *(_DWORD *)&v102[7] = v9;
  v104 = *(_DWORD *)(a2 + 84);
  v106 = *(_QWORD *)(a2 + 92);
  n2088239298 = 2088239298;
  n5 = 5;
  n0x658F_1 = n0x658F;
  n0x13_1 = n0x13;
  n2 = 0;
  v107 = *(_OWORD *)(a2 + 100);
  if ( (unsigned int)n0x658F > 0x658F
    || (v12 = (int *)qword_14A0FAE38[n0x658F], (n3 = v12[6]) == 0)
    || !*(_BYTE *)Str2
    || j_strcmp((const char *)v12 + 131, (const char *)Str2)
    || (v14 = *((_QWORD *)v12 + 1), v14 == -1)
    || (v15 = *(_QWORD *)(a2 + 16), v15 != -2) && v14 != v15
    || n3 != 3
    || *((_WORD *)v12 + 64) == 1 && (*((char *)v12 + 30) > 0 || *((_BYTE *)v12 + 3432)) )
  {
    n2 = 1;
    return sub_1404DF4C0(&unk_1493C47F0, &n2088239298, 120);
  }
  if ( !*((_BYTE *)v12 + 1396) )
  {
    n2 = 2;
    return sub_1404DF4C0(&unk_1493C47F0, &n2088239298, 120);
  }
  if ( (unsigned int)n0x13 > 0x13 )
  {
    n2 = 3;
    return sub_1404DF4C0(&unk_1493C47F0, &n2088239298, 120);
  }
  v17 = *((_QWORD *)v12 + 649);
  v78 = v17;
  v18 = v17 + 1584 * n0x13;
  if ( !*(_BYTE *)(v18 + 12) )
  {
    n2 = 4;
    return sub_1404DF4C0(&unk_1493C47F0, &n2088239298, 120);
  }
  if ( *((_BYTE *)v12 + 1397) == 1 )
  {
    n2 = 5;
    return sub_1404DF4C0(&unk_1493C47F0, &n2088239298, 120);
  }
  if ( (v12[291] & 3) != 0 )
  {
    n2 = 6;
    return sub_1404DF4C0(&unk_1493C47F0, &n2088239298, 120);
  }
  v19 = _mm_cvtsi32_si128(*(_DWORD *)(v18 + 1580));
  n26000 = *v12;
  n2082603204 = 2082603204;
  n12 = 12;
  n2_1 = 2;
  v21 = (float)(COERCE_FLOAT(_mm_cvtepi32_ps(v19)) * (float)(100 - dword_1444D44C8)) / *(float *)&dword_14083F9BC;
  n0x77359400 = (unsigned int)(int)v21;
  v77 = (int)v21;
  if ( (unsigned int)n26000 <= 0x658F
    && (n0x77359400 = *(_QWORD *)(qword_14A0FAE38[n26000] + 216) + (unsigned int)n0x77359400, n0x77359400 <= 0x77359400)
    || *(_DWORD *)(v17 + 31692) )
  {
    if ( (unsigned __int8)sub_14030B030(
                            n0x77359400,
                            n26000,
                            v17,
                            (unsigned int)(*(_DWORD *)(a2 + 100)
                                         + *(_DWORD *)(a2 + 104)
                                         + *(_DWORD *)(a2 + 108)
                                         + *(_DWORD *)(a2 + 112))) != 1 )
    {
      n5_1 = 0;
      v24 = *((_QWORD *)v12 + 686);
      *((_BYTE *)v12 + 1397) = 1;
      do
      {
        v25 = 312 * n5_1;
        n0x2BFF_1 = *(__int16 *)(312 * n5_1 + v18 + 26);
        if ( (unsigned __int16)n0x2BFF_1 <= 0x2BFFu )
        {
          if ( (unsigned int)dword_142C43B88[136 * n0x2BFF_1] <= 0x2BFF && dword_142C43B8C[136 * n0x2BFF_1] == 25 )
          {
            n0xFA_1 = *(unsigned __int8 *)(v25 + v18 + 275);
            v28 = (__int64 *)(v12 + 602);
            if ( (unsigned __int8)n0xFA_1 < 0xFAu )
            {
              v29 = *v28;
              v30 = *v28 + 18 * n0xFA_1;
              n0xFA = *(unsigned __int8 *)(v30 + 1);
              if ( (_BYTE)n0xFA == (_BYTE)n0xFA_1 )
              {
                if ( v30 )
                {
                  if ( (unsigned int)n0xFA < 0xFA )
                  {
                    v32 = 9 * n0xFA;
                    if ( *(unsigned __int8 *)(v29 + 2 * v32 + 1) == *(unsigned __int8 *)(v30 + 1) )
                    {
                      *(_WORD *)(v29 + 2 * v32) = -1;
                      *(_DWORD *)(v29 + 2 * v32 + 2) = 0x1FFFFFF;
                      *(_QWORD *)(v29 + 2 * v32 + 6) = -256;
                      *(_DWORD *)(v29 + 2 * v32 + 14) = -1;
                      sub_1404135F0(v32, (unsigned int)*v12, 0);
                    }
                  }
                }
              }
            }
            n0xFA_3 = *(unsigned __int8 *)(v25 + v18 + 276);
            if ( (unsigned __int8)n0xFA_3 < 0xFAu )
            {
              v34 = *v28;
              v35 = *v28 + 18 * n0xFA_3;
              n0xFA_2 = *(unsigned __int8 *)(v35 + 1);
              if ( (_BYTE)n0xFA_2 == (_BYTE)n0xFA_3 )
              {
                if ( v35 )
                {
                  if ( (unsigned int)n0xFA_2 < 0xFA )
                  {
                    v37 = 9 * n0xFA_2;
                    if ( *(unsigned __int8 *)(v34 + 2 * v37 + 1) == *(unsigned __int8 *)(v35 + 1) )
                    {
                      *(_WORD *)(v34 + 2 * v37) = -1;
                      *(_DWORD *)(v34 + 2 * v37 + 2) = 0x1FFFFFF;
                      *(_QWORD *)(v34 + 2 * v37 + 6) = -256;
                      *(_DWORD *)(v34 + 2 * v37 + 14) = -1;
                      sub_1404135F0(v37, (unsigned int)*v12, 0);
                    }
                  }
                }
              }
            }
            n0xFA_5 = *(unsigned __int8 *)(v25 + v18 + 277);
            if ( (unsigned __int8)n0xFA_5 < 0xFAu )
            {
              v39 = *v28;
              v40 = *v28 + 18 * n0xFA_5;
              n0xFA_4 = *(unsigned __int8 *)(v40 + 1);
              if ( (_BYTE)n0xFA_4 == (_BYTE)n0xFA_5 )
              {
                if ( v40 )
                {
                  if ( (unsigned int)n0xFA_4 < 0xFA )
                  {
                    v42 = 9 * n0xFA_4;
                    if ( *(unsigned __int8 *)(v39 + 2 * v42 + 1) == *(unsigned __int8 *)(v40 + 1) )
                    {
                      *(_WORD *)(v39 + 2 * v42) = -1;
                      *(_DWORD *)(v39 + 2 * v42 + 2) = 0x1FFFFFF;
                      *(_QWORD *)(v39 + 2 * v42 + 6) = -256;
                      *(_DWORD *)(v39 + 2 * v42 + 14) = -1;
                      sub_1404135F0(v42, (unsigned int)*v12, 0);
                    }
                  }
                }
              }
            }
            n0xFA_7 = *(unsigned __int8 *)(v25 + v18 + 278);
            if ( (unsigned __int8)n0xFA_7 < 0xFAu )
            {
              v44 = *v28;
              v45 = *v28 + 18 * n0xFA_7;
              n0xFA_6 = *(unsigned __int8 *)(v45 + 1);
              if ( (_BYTE)n0xFA_6 == (_BYTE)n0xFA_7 )
              {
                if ( v45 )
                {
                  if ( (unsigned int)n0xFA_6 < 0xFA )
                  {
                    v47 = 9 * n0xFA_6;
                    if ( *(unsigned __int8 *)(v44 + 2 * v47 + 1) == *(unsigned __int8 *)(v45 + 1) )
                    {
                      *(_WORD *)(v44 + 2 * v47) = -1;
                      *(_DWORD *)(v44 + 2 * v47 + 2) = 0x1FFFFFF;
                      *(_QWORD *)(v44 + 2 * v47 + 6) = -256;
                      *(_DWORD *)(v44 + 2 * v47 + 14) = -1;
                      sub_1404135F0(v47, (unsigned int)*v12, 0);
                    }
                  }
                }
              }
            }
            n0xFA_9 = *(unsigned __int8 *)(v25 + v18 + 279);
            if ( (unsigned __int8)n0xFA_9 < 0xFAu )
            {
              v49 = *v28;
              v50 = *v28 + 18 * n0xFA_9;
              n0xFA_8 = *(unsigned __int8 *)(v50 + 1);
              if ( (_BYTE)n0xFA_8 == (_BYTE)n0xFA_9 )
              {
                if ( v50 )
                {
                  if ( (unsigned int)n0xFA_8 < 0xFA )
                  {
                    v52 = 9 * n0xFA_8;
                    if ( *(unsigned __int8 *)(v49 + 2 * v52 + 1) == *(unsigned __int8 *)(v50 + 1) )
                    {
                      *(_WORD *)(v49 + 2 * v52) = -1;
                      *(_DWORD *)(v49 + 2 * v52 + 2) = 0x1FFFFFF;
                      *(_QWORD *)(v49 + 2 * v52 + 6) = -256;
                      *(_DWORD *)(v49 + 2 * v52 + 14) = -1;
                      sub_1404135F0(v52, (unsigned int)*v12, 0);
                    }
                  }
                }
              }
            }
          }
          n0x2BFF = *(__int16 *)(v25 + v18 + 26);
          if ( (unsigned __int16)n0x2BFF <= 0x2BFFu )
          {
            v54 = 136 * n0x2BFF;
            if ( (unsigned int)dword_142C43B88[136 * n0x2BFF] <= 0x2BFF
              && dword_142C43B8C[v54] == 6
              && dword_142C43B90[v54] == 106
              && v24
              && *(_BYTE *)(v25 + v18 + 275) != 0xFF )
            {
              sub_1404C22E0(v24, *(unsigned int *)(v25 + v18 + 20));
            }
          }
        }
        ++n5_1;
      }
      while ( n5_1 < 5 );
      v55 = v78;
      v56 = *(_DWORD *)(v78 + 31692);
      if ( v56 )
      {
        switch ( v56 )
        {
          case 1:
            sub_1402E23F0(0, *v12, 0, v77, 0, 0);
            break;
          case 2:
            sub_1402E23F0(0, *v12, 0, 0, v77, 0);
            break;
          case 3:
            sub_1402E23F0(0, *v12, 0, 0, 0, v77);
            break;
          case 4:
            n2000000000 = 2000000000;
            n2000000000_1 = *((_QWORD *)v12 + 28) + v77;
            if ( n2000000000_1 < 2000000000 )
              n2000000000 = v12[56] + v77;
            else
              n2000000000_1 = 2000000000;
            *((_QWORD *)v12 + 28) = n2000000000_1;
            v60 = (unsigned int)*v12;
            v79 = (int)v21;
            LODWORD(v78) = -238022463;
            HIDWORD(v78) = n2000000000;
            v80 = 0;
            sub_14048E280((unsigned int)(v56 - 3), v60, &v78, 16);
            sub_140438AF0(v61, v12);
            break;
          default:
            sub_1404B48B0(1, "[PersonalStoreRenewalCheckTargetBuyItemRequest] error SellType Unk:%d", v56);
            break;
        }
      }
      else
      {
        n2000000000_2 = *((_QWORD *)v12 + 27) + v77;
        v63 = (unsigned int)*v12;
        if ( n2000000000_2 >= 2000000000 )
          n2000000000_2 = 2000000000;
        *((_QWORD *)v12 + 27) = n2000000000_2;
        sub_14041FAD0(v63);
      }
      sub_140275B20(v57, v12, (unsigned int *)(a2 + 100), 1);
      sub_140275B20(v64, v12, (unsigned int *)(a2 + 108), 2);
      v65 = *(int *)((char *)v12 + 138);
      *(_QWORD *)v89 = *(_QWORD *)((char *)v12 + 131);
      v66 = *(_QWORD *)((char *)v12 + 142);
      *(_DWORD *)&v89[7] = v65;
      v67 = *(int *)((char *)v12 + 149);
      *(_QWORD *)v90 = v66;
      *(_DWORD *)&v90[7] = v67;
      v91 = *v12;
      v92 = *(_DWORD *)(a2 + 88);
      n2082734274 = 2082734274;
      n16 = 16;
      sub_1404DF4C0(&unk_1493C47F0, &n2082734274, 36);
      sub_140274FC0(v18 + 12);
      sub_14034D990((unsigned int)*v12, 0);
      v68 = 0;
      v69 = *(_QWORD *)(qword_14A0FAE38[*v12] + 5192);
      while ( 1 )
      {
        v70 = 1584 * v68;
        if ( *(_BYTE *)(1584 * v68 + v69 + 12) )
        {
          v71 = *(_WORD *)(v70 + v69 + 26) <= 0x2BFFu;
          if ( *(_WORD *)(v70 + v69 + 338) <= 0x2BFFu )
            ++v71;
          if ( *(_WORD *)(v70 + v69 + 650) <= 0x2BFFu )
            ++v71;
          if ( *(_WORD *)(v70 + v69 + 962) <= 0x2BFFu )
            ++v71;
          if ( *(_WORD *)(v70 + v69 + 1274) <= 0x2BFFu )
            ++v71;
          if ( v71 )
            break;
        }
        if ( (unsigned __int64)++v68 >= 0x14 )
        {
          sub_14027A8A0(v70, (__int64)v12, (__int128 *)(v12 + 350), 0, *(_BYTE *)(v55 + 31692));
          v72 = (unsigned int)*v12;
          *((_BYTE *)v12 + 1396) = 0;
          sub_140414360(v73, v72);
          goto LABEL_98;
        }
      }
      *((_BYTE *)v12 + 1398) = 1;
LABEL_98:
      v74 = *(_DWORD *)(a2 + 58);
      v75 = (unsigned int)*v12;
      v86[0] = *(_QWORD *)(a2 + 51);
      *(_DWORD *)((char *)v86 + 7) = v74;
      v84 = *(_BYTE *)(a2 + 88);
      v85 = *((_BYTE *)v12 + 1396);
      n2_1 = 1;
      sub_14048E280(v70, v75, &n2082603204, 34);
      *((_BYTE *)v12 + 1397) = 0;
      return sub_1404DF4C0(&unk_1493C47F0, &n2088239298, 120);
    }
  }
  n2 = 7;
  sub_1404DF4C0(&unk_1493C47F0, &n2088239298, 120);
  return sub_14048E280(v76, (unsigned int)*v12, &n2082603204, 34);
}
