// positive sp value has been detected, the output may be wrong!
// Hidden C++ exception states: #wind=1
void __fastcall sub_1402787C0(__int64 a1, __int64 a2, int n26000, __int64 a4, __int64 a5, __int64 a6, __int64 n372_1)
{
  unsigned int *i_18; // r15
  __int16 n6; // ax
  __int64 v11; // r14
  DWORD TickCount; // eax
  __int64 n0x190; // rcx
  char *Format; // rax
  __int64 v15; // rsi
  size_t Size; // rax
  __int64 i; // rbx
  __int64 i_2; // rdi
  __int64 i_1; // rsi
  void *Size_5; // r12
  __int128 *Buf2_3; // r13
  void *n0xF; // rbx
  _QWORD *Buf1; // rcx
  __int128 *Buf2_1; // rdx
  unsigned __int64 Size_6; // r14
  size_t Size_1; // r8
  int v27; // eax
  char v28; // al
  _QWORD *Buf2_2; // rdx
  unsigned __int64 Size_7; // rdi
  __int128 *Buf1_1; // rcx
  void *n0xF_1; // r14
  size_t Size_2; // r8
  int v34; // eax
  char v35; // al
  __int128 *Buf2_4; // rcx
  _QWORD *Buf1_2; // rbx
  size_t Size_8; // rax
  size_t Size_10; // r14
  size_t Size_9; // rdi
  size_t Size_3; // r8
  __int64 v42; // rcx
  __int64 i_5; // r14
  unsigned int v44; // r12d
  unsigned __int64 n5; // rbx
  __int64 v46; // rcx
  float *v47; // rdi
  __int64 n0x2BFF; // rax
  __int64 v49; // rcx
  __int64 v50; // rcx
  __int64 v51; // r8
  char n4; // al
  int n2592574_11; // ebx
  int n2592574_17; // r12d
  __int64 v55; // rcx
  __int64 n2592574_8; // rdi
  int v57; // r8d
  float v58; // xmm6_4
  int v59; // edx
  int v60; // edx
  int v61; // kr08_4
  int v62; // eax
  __int64 v63; // rbx
  int v64; // ecx
  int v65; // eax
  int v66; // ecx
  __int64 i_24; // r12
  int v68; // r8d
  __int64 p_i_4; // r9
  __int64 i_26; // r10
  __int64 i_25; // r11
  unsigned int n2592574_13; // eax
  __int64 i_19; // rdx
  __int64 n20; // r8
  __int64 v75; // rbx
  __int64 v76; // rcx
  __int64 v77; // rdx
  _QWORD *v78; // rax
  __int64 v79; // r13
  size_t Size_4; // rax
  int v81; // edx
  int v82; // r8d
  int v83; // ecx
  int v84; // r9d
  int v85; // eax
  __int64 p_i_1; // r9
  __int64 n372_2; // r8
  __int64 i_14; // r8
  __int64 n372_3; // rcx
  __int64 n16_2; // r13
  __int64 i_9; // rax
  __int64 i_11; // r10
  __int64 i_10; // rcx
  _QWORD *i_12; // rax
  __int64 n16_3; // rdx
  __int64 v96; // rcx
  __int64 n1158; // rbx
  __int64 v98; // rbp
  __int64 i_13; // r11
  __int64 n16_1; // rbx
  unsigned __int64 n2592574_18; // kr00_8
  __int64 p_i_2; // rbp
  __int64 n2592574_2; // rax
  __int64 v104; // r15
  __int64 n2592574_14; // rbx
  __int64 n2592574_4; // rbx
  __int64 i_7; // r13
  int v108; // [rsp+10h] [rbp-F0h]
  char v109; // [rsp+38h] [rbp-C8h]
  int Formata; // [rsp+40h] [rbp-C0h]
  __int64 n2592574_10; // [rsp+48h] [rbp-B8h] BYREF
  int v113; // [rsp+50h] [rbp-B0h]
  int v114; // [rsp+54h] [rbp-ACh]
  int v115; // [rsp+58h] [rbp-A8h]
  int v116; // [rsp+5Ch] [rbp-A4h]
  int n2081816772; // [rsp+60h] [rbp-A0h] BYREF
  int v118; // [rsp+64h] [rbp-9Ch]
  int v119; // [rsp+68h] [rbp-98h]
  int v120; // [rsp+78h] [rbp-88h]
  int v121; // [rsp+7Ch] [rbp-84h]
  __int64 v122; // [rsp+80h] [rbp-80h]
  __int64 v123; // [rsp+88h] [rbp-78h] BYREF
  char *v124; // [rsp+98h] [rbp-68h]
  void ***v125; // [rsp+A0h] [rbp-60h]
  __int128 Buf2_5; // [rsp+A8h] [rbp-58h] BYREF
  void *Buf2[2]; // [rsp+B8h] [rbp-48h]
  int n2086142146; // [rsp+D0h] [rbp-30h] BYREF
  char n4_1; // [rsp+D4h] [rbp-2Ch]
  _BYTE v130[11]; // [rsp+D5h] [rbp-2Bh]
  _BYTE v131[11]; // [rsp+E0h] [rbp-20h]
  int v132; // [rsp+ECh] [rbp-14h]
  _QWORD n2592574_12[2]; // [rsp+F0h] [rbp-10h] BYREF
  _BYTE v134[11]; // [rsp+100h] [rbp+0h]
  int v135; // [rsp+10Ch] [rbp+Ch]
  int n2592574_16; // [rsp+110h] [rbp+10h]
  int i_27; // [rsp+114h] [rbp+14h]
  int v138; // [rsp+118h] [rbp+18h]
  int v139; // [rsp+11Ch] [rbp+1Ch]
  int v140; // [rsp+120h] [rbp+20h]
  int v141; // [rsp+124h] [rbp+24h]
  int n2094006466; // [rsp+130h] [rbp+30h] BYREF
  _DWORD v143[3]; // [rsp+134h] [rbp+34h]
  _BYTE v144[11]; // [rsp+140h] [rbp+40h]
  int v145; // [rsp+14Ch] [rbp+4Ch]
  __int64 v146; // [rsp+150h] [rbp+50h]
  __int64 v147; // [rsp+158h] [rbp+58h]
  _BYTE v148[11]; // [rsp+160h] [rbp+60h]
  char v149; // [rsp+16Bh] [rbp+6Bh]
  _BYTE v150[144]; // [rsp+16Ch] [rbp+6Ch]
  __int128 v151; // [rsp+1FCh] [rbp+FCh] BYREF
  __int64 v152; // [rsp+338h] [rbp+238h] BYREF
  __int64 v153; // [rsp+470h] [rbp+370h] BYREF
  __int64 v154; // [rsp+5A8h] [rbp+4A8h] BYREF
  _QWORD v155[12]; // [rsp+6E0h] [rbp+5E0h] BYREF
  __int64 n2592574_5; // [rsp+740h] [rbp+640h] BYREF
  unsigned int *i_3; // [rsp+748h] [rbp+648h] BYREF
  __int64 n2592574; // [rsp+750h] [rbp+650h] BYREF
  __int64 v159; // [rsp+758h] [rbp+658h] BYREF
  __int64 n2592574_3; // [rsp+760h] [rbp+660h] BYREF
  __int64 n398; // [rsp+768h] [rbp+668h]
  unsigned __int64 n2592574_15; // [rsp+770h] [rbp+670h]
  __int64 n2592574_1; // [rsp+778h] [rbp+678h]
  __int64 n2592574_9; // [rsp+800h] [rbp+700h]
  _QWORD *i_15; // [rsp+808h] [rbp+708h] BYREF
  __int64 i_6; // [rsp+810h] [rbp+710h] BYREF
  __int64 i_4; // [rsp+818h] [rbp+718h] BYREF
  __int64 n16; // [rsp+820h] [rbp+720h] BYREF
  __int64 n372; // [rsp+828h] [rbp+728h] BYREF
  __int64 *p_i; // [rsp+830h] [rbp+730h] BYREF
  __int64 i_23; // [rsp+838h] [rbp+738h] BYREF
  __int64 i_21; // [rsp+840h] [rbp+740h]
  __int64 i_22; // [rsp+848h] [rbp+748h]
  __int64 i_20; // [rsp+850h] [rbp+750h]
  __int64 v175; // [rsp+858h] [rbp+758h]
  __int64 n2592574_6; // [rsp+860h] [rbp+760h]
  __int64 p_i_3; // [rsp+868h] [rbp+768h] BYREF
  __int64 n2592574_7; // [rsp+870h] [rbp+770h]
  __int64 i_8; // [rsp+878h] [rbp+778h]
  __int64 savedregs; // [rsp+880h] [rbp+780h]
  __int64 i_17; // [rsp+8A0h] [rbp+7A0h]
  __int64 i_16; // [rsp+8A8h] [rbp+7A8h]

  if ( n26000 >= 0 )
  {
    v122 = a2;
    if ( n26000 < 26000 )
    {
      i_18 = (unsigned int *)qword_14A0FAE38[n26000];
      if ( i_18[6] == 3 )
      {
        n6 = *((_WORD *)i_18 + 64);
        if ( (n6 == 1 || n6 == 6)
          && *((char *)i_18 + 30) <= 0
          && !*((_BYTE *)i_18 + 3432)
          && !*((_BYTE *)i_18 + 562)
          && *((_BYTE *)i_18 + 1476) != 1 )
        {
          v11 = *((_QWORD *)i_18 + 649);
          TickCount = GetTickCount();
          n0x190 = TickCount - *(_DWORD *)(v11 + 8);
          if ( (unsigned int)n0x190 >= 0x190 )
          {
            *(_DWORD *)(v11 + 8) = TickCount;
            if ( dword_1444D4474 && *((_BYTE *)i_18 + 4685) == 1 && *((_BYTE *)i_18 + 4689) == 1 )
            {
              Format = (char *)sub_1403BBE00(&off_14421A090, *((unsigned __int8 *)i_18 + 3776), 717);
              LOBYTE(v108) = 0;
              sub_1403EB490((int)&off_14433FE70, n26000, 1, 0, v108, 0, 0, 0, Format, v109);
              return;
            }
            n2081816772 = 2081816772;
            LOBYTE(v118) = 5;
            BYTE1(v119) = 1;
            if ( i_18[532] <= 0x658F || (i_18[291] & 3) != 0 )
            {
              BYTE1(v119) = 26;
              sub_14048E280(n0x190, (unsigned int)n26000, &n2081816772, 22);
              return;
            }
            if ( *(_BYTE *)(a2 + 20) < 0x14u )
            {
              v15 = *((_QWORD *)i_18 + 712);
              if ( v15 )
              {
                EnterCriticalSection((LPCRITICAL_SECTION)(v15 + 32));
                if ( *(_BYTE *)v15 == 1 )
                {
                  if ( v15 != -24 )
                    LeaveCriticalSection((LPCRITICAL_SECTION)(v15 + 32));
                  return;
                }
                if ( v15 != -24 )
                  LeaveCriticalSection((LPCRITICAL_SECTION)(v15 + 32));
                if ( *(_BYTE *)(v11 + 31696) != 1 )
                {
                  v125 = &off_140AD6250;
                  EnterCriticalSection(&lpCriticalSection__0);
                  v124 = (char *)(a2 + 9);
                  Buf2_5 = 0;
                  Buf2[0] = nullptr;
                  Buf2[1] = nullptr;
                  Size = j_strlen((const char *)(a2 + 9));
                  sub_14017B510(&Buf2_5, (const void *)(a2 + 9), Size);
                  i = i_40;
                  i_2 = *(_QWORD *)(i_40 + 8);
                  i_1 = i_40;
                  Size_5 = Buf2[0];
                  Buf2_3 = (__int128 *)Buf2_5;
                  if ( *(_BYTE *)(i_2 + 25) )
                    goto LABEL_45;
                  n0xF = Buf2[1];
                  while ( 1 )
                  {
                    Buf1 = (_QWORD *)(i_2 + 32);
                    Buf2_1 = &Buf2_5;
                    if ( (unsigned __int64)n0xF > 0xF )
                      Buf2_1 = Buf2_3;
                    Size_6 = *(_QWORD *)(i_2 + 48);
                    if ( *(_QWORD *)(i_2 + 56) > 0xFu )
                      Buf1 = (_QWORD *)*Buf1;
                    Size_1 = *(_QWORD *)(i_2 + 48);
                    if ( (unsigned __int64)Size_5 < Size_6 )
                      Size_1 = (size_t)Size_5;
                    v27 = j_memcmp(Buf1, Buf2_1, Size_1);
                    if ( v27 )
                    {
                      if ( v27 < 0 )
                      {
                        v28 = -1;
                        goto LABEL_40;
                      }
                    }
                    else
                    {
                      if ( Size_6 < (unsigned __int64)Size_5 )
                      {
                        v28 = -1;
                        goto LABEL_40;
                      }
                      if ( Size_6 <= (unsigned __int64)Size_5 )
                        goto LABEL_42;
                    }
                    v28 = 1;
LABEL_40:
                    if ( v28 >= 0 )
                    {
LABEL_42:
                      i_1 = i_2;
                      i_2 = *(_QWORD *)i_2;
                      goto LABEL_43;
                    }
                    i_2 = *(_QWORD *)(i_2 + 16);
LABEL_43:
                    if ( *(_BYTE *)(i_2 + 25) )
                    {
                      i = i_40;
LABEL_45:
                      if ( *(_BYTE *)(i_1 + 25) )
                      {
                        n0xF_1 = Buf2[1];
                        goto LABEL_62;
                      }
                      Buf2_2 = (_QWORD *)(i_1 + 32);
                      Size_7 = *(_QWORD *)(i_1 + 48);
                      if ( *(_QWORD *)(i_1 + 56) > 0xFu )
                        Buf2_2 = (_QWORD *)*Buf2_2;
                      Buf1_1 = &Buf2_5;
                      n0xF_1 = Buf2[1];
                      if ( Buf2[1] > (void *)0xF )
                        Buf1_1 = Buf2_3;
                      Size_2 = (size_t)Size_5;
                      if ( Size_7 < (unsigned __int64)Size_5 )
                        Size_2 = *(_QWORD *)(i_1 + 48);
                      v34 = j_memcmp(Buf1_1, Buf2_2, Size_2);
                      if ( v34 )
                      {
                        if ( v34 < 0 )
                        {
                          v35 = -1;
                          goto LABEL_59;
                        }
LABEL_58:
                        v35 = 1;
LABEL_59:
                        if ( v35 >= 0 )
                          goto LABEL_63;
LABEL_62:
                        i_1 = i;
                        goto LABEL_63;
                      }
                      if ( (unsigned __int64)Size_5 < Size_7 )
                      {
                        v35 = -1;
                        goto LABEL_59;
                      }
                      if ( (unsigned __int64)Size_5 > Size_7 )
                        goto LABEL_58;
LABEL_63:
                      if ( (unsigned __int64)n0xF_1 > 0xF )
                      {
                        if ( (unsigned __int64)n0xF_1 + 1 < 0x1000 )
                        {
                          Buf2_4 = Buf2_3;
                        }
                        else
                        {
                          Buf2_4 = *((__int128 **)Buf2_3 - 1);
                          if ( (unsigned __int64)((char *)Buf2_3 - (char *)Buf2_4 - 8) > 0x1F )
                            __fastfail(5u);
                        }
                        j_j_j_free_0(Buf2_4);
                        i = i_40;
                      }
                      if ( i_1 == i || !*(_BYTE *)(i_1 + 64) )
                        goto LABEL_101;
                      Buf1_2 = (_QWORD *)(i_1 + 72);
                      Size_8 = j_strlen((const char *)i_18 + 142);
                      Size_10 = Size_8;
                      Size_9 = *(_QWORD *)(i_1 + 88);
                      if ( *(_QWORD *)(i_1 + 96) > 0xFu )
                        Buf1_2 = (_QWORD *)*Buf1_2;
                      Size_3 = *(_QWORD *)(i_1 + 88);
                      if ( Size_8 < Size_9 )
                        Size_3 = Size_8;
                      if ( !j_memcmp(Buf1_2, (char *)i_18 + 142, Size_3) && Size_9 >= Size_10 && Size_9 <= Size_10 )
                        goto LABEL_101;
                      v42 = v122;
                      i_5 = 800LL * *(unsigned __int8 *)(v122 + 20);
                      if ( *(_DWORD *)(i_5 + i_1 + 144) > 0x13u )
                      {
                        BYTE1(v119) = 3;
                        goto LABEL_100;
                      }
                      if ( *(_DWORD *)(i_5 + i_1 + 276) != *(_DWORD *)(v122 + 111)
                        || *(_DWORD *)(i_5 + i_1 + 280) != *(_DWORD *)(v122 + 115)
                        || *(_DWORD *)(i_5 + i_1 + 284) != *(_DWORD *)(v122 + 119) )
                      {
                        goto LABEL_101;
                      }
                      v44 = 0;
                      sub_140378DE0((char *)&v151 + 4);
                      sub_140378DE0(&v152);
                      sub_140378DE0(&v153);
                      sub_140378DE0(&v154);
                      sub_140378DE0(v155);
                      n5 = 0;
                      v46 = i_1 + i_5 + 148;
                      do
                      {
                        v47 = (float *)&v151 + 78 * n5 + 1;
                        sub_1403933B0(v46, v47, v46 + 25 * n5);
                        n0x2BFF = *((__int16 *)v47 + 3);
                        if ( (unsigned __int16)n0x2BFF > 0x2BFFu )
                        {
                          v51 = v122;
                        }
                        else
                        {
                          v49 = 136 * n0x2BFF;
                          if ( (unsigned int)dword_142C43B88[136 * n0x2BFF] <= 0x2BFF
                            && dword_142C43B8C[v49] == 25
                            && v47[9] == 0.0 )
                          {
                            goto LABEL_101;
                          }
                          sub_140392DA0(v49 * 4, &v123, (char *)&v151 + 312 * n5 + 4);
                          v50 = 0;
                          v51 = v122;
                          while ( *((_BYTE *)&v123 + v50) == *(_BYTE *)(v122 + 15 * n5 + v50 + 36) )
                          {
                            if ( (unsigned __int64)++v50 >= 0xF )
                            {
                              ++v44;
                              break;
                            }
                          }
                        }
                        ++n5;
                        v46 = i_5 + 148 + i_1;
                      }
                      while ( n5 < 5 );
                      if ( v44 != *(_DWORD *)(v51 + 32) )
                        goto LABEL_101;
                      if ( (unsigned __int8)((__int64 (__fastcall *)(__int64, _QWORD, __int64, _QWORD))sub_14030B030)(
                                              v46,
                                              *i_18,
                                              v51,
                                              v44) )
                      {
                        BYTE1(v119) = 5;
                        goto LABEL_100;
                      }
                      n4 = *(_BYTE *)(i_1 + 16144);
                      if ( n4 == 4 )
                      {
                        if ( *((_QWORD *)i_18 + 28) < (__int64)*(unsigned int *)(i_5 + i_1 + 276) )
                        {
LABEL_99:
                          BYTE1(v119) = 2;
LABEL_100:
                          sub_14048E280(v42, (unsigned int)n26000, &n2081816772, 22);
                          goto LABEL_101;
                        }
                      }
                      else if ( !n4 && *((_QWORD *)i_18 + 27) < (__int64)*(unsigned int *)(i_5 + i_1 + 276) )
                      {
                        goto LABEL_99;
                      }
                      n2592574_10 = 0;
                      v123 = 0;
                      n2592574_11 = *(_DWORD *)(i_5 + i_1 + 280);
                      sub_1402756A0(v42, (__int64)i_18, (int *)&n2592574_10, (int *)&v123, 1, n2592574_11);
                      n2592574_17 = *(_DWORD *)(i_5 + i_1 + 284);
                      sub_1402756A0(v55, (__int64)i_18, (int *)&n2592574_10 + 1, (int *)&v123 + 1, 2, n2592574_17);
                      n2592574_8 = n2592574_10;
                      if ( (int)n2592574_10 < n2592574_11 || SHIDWORD(n2592574_10) < n2592574_17 )
                        goto LABEL_99;
                      n2592574_10 = 0;
                      v57 = 0;
                      v121 = 0;
                      v113 = 0;
                      v58 = *(float *)&dword_14083F9BC;
                      v59 = (int)(float)((float)((float)(100 - dword_1444D44CC) * (float)n2592574_11)
                                       / *(float *)&dword_14083F9BC);
                      v120 = v59;
                      if ( (unsigned int)n0x2C00 < 0x2C00 && dword_142FFD928 > 0 )
                      {
                        v61 = v59;
                        v60 = v59 >> 31;
                        v62 = __SPAIR64__(v60, v61) / dword_142FFD928;
                        v59 = __SPAIR64__(v60, v61) % dword_142FFD928;
                        v120 = v59;
                        v57 = v62;
                        v121 = v62;
                      }
                      v63 = (unsigned int)(v57 + v59);
                      LODWORD(n2592574_10) = v57 + v59;
                      if ( rand() % 1000 >= 20 )
                      {
                        v64 = (int)(float)((float)((float)(100 - dword_1444D44CC) * (float)*(int *)(i_5 + i_1 + 284))
                                         / v58);
                        v115 = v64;
                        if ( (unsigned int)n0x2C00_0 >= 0x2C00 || dword_142FFDB48 <= 0 )
                        {
                          v65 = 0;
                        }
                        else
                        {
                          v65 = v64 / dword_142FFDB48;
                          v64 %= dword_142FFDB48;
                          v115 = v64;
                          v113 = v65;
                        }
                        v66 = v65 + v64;
                        i_24 = (unsigned int)(v66 + HIDWORD(n2592574_10));
                        HIDWORD(n2592574_10) += v66;
                        v68 = rand();
                        n2592574_13 = 274877907 * v68;
                        i_19 = (unsigned int)(v68 / 1000);
                        v42 = (unsigned int)(1000 * i_19);
                        n20 = (unsigned int)(v68 - v42);
                        if ( (int)n20 < 20 )
                        {
                          n2592574_18 = __readeflags();
                          n2592574_15 = n2592574_18;
                          v159 = v63;
                          n398 = 398;
                          n2592574_3 = (__int64)n2592574_12;
                          p_i_2 = _InterlockedExchange64(&n2592574_3, (__int64)&n2592574_3);
                          n398 = 182174602;
                          n2592574_3 = n2592574_13;
                          v159 = v63;
                          n2592574 = n2592574_1;
                          n2592574_2 = n2592574_1;
                          i_3 = i_18;
                          v104 = _InterlockedExchange64((volatile __int64 *)&i_3, (__int64)&v159);
                          v155[11] = n2592574_3;
                          n2592574_14 = n2592574_3;
                          n2592574_3 = n2592574_2;
                          n2592574_15 = n2592574_14;
                          i_3 = (unsigned int *)n2592574;
                          n2592574_4 = n2592574;
                          n2592574_5 = 0;
                          i_7 = _InterlockedExchange64(&n2592574_5, (__int64)&n2592574);
                          n2592574_5 = n2592574;
                          i_3 = (unsigned int *)i_1;
                          n2592574 = 2592574;
                          savedregs = 0x14A8F8EE8LL;
                          i_8 = i_19;
                          n2592574_6 = n2592574_4;
                          n2592574_7 = n2592574_4;
                          p_i_3 = p_i_4;
                          p_i_1 = _InterlockedExchange64(&p_i_3, (__int64)&p_i_3);
                          n2592574_7 = n2592574_4;
                          p_i_3 = p_i_2;
                          n2592574_6 = n2592574_8;
                          v175 = v104;
                          i_20 = i_5;
                          p_i = (__int64 *)p_i_2;
                          i_21 = i_7;
                          i_22 = i_7;
                          i_23 = i_19;
                          _InterlockedExchange64(&i_23, (__int64)&i_23);
                          i_22 = i_24;
                          i_21 = i_25;
                          i_23 = n20;
                          p_i = &i_23;
                          n372_2 = _InterlockedExchange64(&i_23, (__int64)&i_23);
                          i_23 = i_26;
                          n16 = i_26;
                          p_i = (__int64 *)p_i_1;
                          n372 = i_25;
                          i_13 = _InterlockedExchange64(&n372, (__int64)&n372);
                          n372 = n372_2;
                          n16 = p_i_1;
                          _InterlockedExchange64(&n16, (__int64)&n16);
                          i_14 = (unsigned int)(1000 * i_19);
                          n372 = i_17 - 177180392;
                          n16 = i_5;
                          i_4 = i_1;
                          while ( _InterlockedCompareExchange((volatile signed __int32 *)(i_17 - 2071474), 1, 0) )
                            _mm_pause();
                          n372_3 = n372;
                          *(_QWORD *)(i_17 - 2071219) = n372;
                          n372 = 372;
                          i_4 = (unsigned int)i_16 | ((_QWORD)NtCurrentTeb() << 32);
                          i_4 ^= 0x7F779D67uLL;
                          *(_QWORD *)(n372_3 + 171807211) = i_4 ^ 0x7F779D67;
                          i_4 = i_5;
                          n16 = 3291327141LL;
                          i_6 = i_5;
                          _InterlockedExchange64(&i_6, (__int64)&n16);
                          i_4 = n372_3 + (unsigned int)(i_4 + 1175447366);
                          i_6 = 191;
                          i_4 ^= 0x64DF1D19uLL;
                          *(_QWORD *)(i_17 - 2071400) = i_4;
                          *(_QWORD *)(i_17 - 2071400) ^= 0x64DF1D19uLL;
                          i_4 = i_7;
                          n16_2 = _InterlockedExchange64(&i_4, (__int64)&i_4);
                          i_6 = i_1;
                          i_4 = i_8;
                          i_9 = i_8;
                          n16 = i_26;
                          i_11 = _InterlockedExchange64(&n16, (__int64)&n16);
                          *(_QWORD *)(i_17 - 2071458) = i_9;
                          n372 = n372_1;
                          n16 = n16_2;
                          _InterlockedExchange64(&n16, (__int64)&p_i);
                          n16 = n372_3;
                          *(_QWORD *)(i_17 - 2071527) = n372_3 + n372_1;
                          i_10 = n16;
                          i_12 = (_QWORD *)(n16 + 177347139);
                          n16 = i_11;
                          i_4 = i_17 - 2071591;
                          n16 = *(_QWORD *)(i_17 - 2071575);
                          n16 ^= 0x7BFE264FuLL;
                          n16_3 = n16;
                          i_4 = i_10;
                          v96 = _InterlockedExchange64(&i_4, (__int64)&n372);
                          if ( (_QWORD *)(n16_3 ^ 0x7BFE264F) != i_12 )
                          {
                            i_4 = i_11;
                            _InterlockedExchange64(&i_4, (__int64)&i_4);
                            n16 = 16;
                            i_6 = (__int64)i_12;
                            n1158 = 1158;
                            i_4 = i_17 - 2071591;
                            v98 = _InterlockedExchange64(&i_4, (__int64)&i_4);
                            i_4 = (__int64)i_12;
                            n16 = (__int64)i_12;
                            while ( n1158 )
                            {
                              *i_12 += 1524557827LL;
                              *i_12 -= 1803496526LL;
                              i_4 = i_13;
                              i_6 = i_14;
                              i_15 = (_QWORD *)i_13;
                              *i_12 += v96;
                              i_13 = i_4;
                              *i_12 += 1803496526LL;
                              *i_12++ -= 1524557827LL;
                              n1158 = (unsigned int)(n1158 - 1);
                            }
                            i_12 = (_QWORD *)n16;
                            n16_1 = n16;
                            i_4 = i_16;
                            _InterlockedExchange64(&i_4, (__int64)&n372);
                            i_15 = i_12;
                            n2592574_9 = n2592574_8;
                            i_6 = (__int64)i_12 + 936334509;
                            *(_QWORD *)(n16_1 + v98) = (char *)i_12 + 936334509;
                            *(_QWORD *)(n16_1 + v98) -= 936334509LL;
                          }
                          i_6 = i_17;
                          i_15 = (_QWORD *)i_13;
                          _InterlockedExchange64((volatile __int64 *)&i_15, (__int64)&i_4);
                          __asm { jmp     qword ptr [rax] }
                        }
                        v75 = v123;
                        if ( *(int *)(i_5 + i_1 + 280) > 0 && !(_DWORD)v123
                          || *(int *)(i_5 + i_1 + 284) > 0 && !HIDWORD(v123) )
                        {
                          goto LABEL_99;
                        }
                        v76 = *((_QWORD *)i_18 + 649);
                        Formata = *(_DWORD *)(i_5 + i_1 + 276);
                        v114 = *(unsigned __int8 *)(i_1 + 16144);
                        v77 = v122;
                        v116 = *(unsigned __int8 *)(v122 + 20);
                        *(_BYTE *)(v76 + 31696) = 0;
                        v78 = (_QWORD *)(v76 + 31704);
                        *(_QWORD *)(v76 + 31720) = 0;
                        if ( *(_QWORD *)(v76 + 31728) > 0xFu )
                          v78 = (_QWORD *)*v78;
                        *(_BYTE *)v78 = 0;
                        *(_DWORD *)(v76 + 31736) = -1;
                        *(_QWORD *)(v76 + 31740) = 0;
                        v79 = v76;
                        *(_QWORD *)(v76 + 31748) = 0;
                        *(_QWORD *)(v76 + 31756) = 0;
                        *(_QWORD *)(v76 + 31764) = 0;
                        *(_OWORD *)(v76 + 31772) = 0;
                        *(_BYTE *)(v76 + 31696) = 1;
                        Size_4 = j_strlen((const char *)(v77 + 9));
                        sub_14001E3E0((void **)(v79 + 31704), v124, Size_4);
                        *(_DWORD *)(v79 + 31736) = v116;
                        *(_DWORD *)(v79 + 31740) = v114;
                        *(_DWORD *)(v79 + 31744) = Formata;
                        *(_QWORD *)(v79 + 31748) = n2592574_8;
                        *(_QWORD *)(v79 + 31756) = v75;
                        *(_QWORD *)(v79 + 31764) = n2592574_10;
                        v81 = v120;
                        *(_DWORD *)(v79 + 31772) = v120;
                        v82 = v121;
                        *(_DWORD *)(v79 + 31776) = v121;
                        v83 = v115;
                        *(_DWORD *)(v79 + 31780) = v115;
                        v84 = v113;
                        *(_DWORD *)(v79 + 31784) = v113;
                        v85 = *(unsigned int *)((char *)i_18 + 138);
                        if ( *(_BYTE *)(i_1 + 136) )
                        {
                          *(__m128i *)&v150[4] = _mm_load_si128(xmmword_14083FD90);
                          *(_OWORD *)&v150[20] = *(_OWORD *)&v150[4];
                          *(_OWORD *)&v150[36] = *(_OWORD *)&v150[4];
                          *(_OWORD *)&v150[52] = *(_OWORD *)&v150[4];
                          *(_OWORD *)&v150[68] = *(_OWORD *)&v150[4];
                          *(_OWORD *)&v150[84] = *(_OWORD *)&v150[4];
                          *(_OWORD *)&v150[100] = *(_OWORD *)&v150[4];
                          *(_OWORD *)&v150[113] = *(_OWORD *)&v150[4];
                          n2094006466 = 2094006466;
                          LOBYTE(v143[0]) = 32;
                          *(_QWORD *)((char *)v143 + 1) = *(_QWORD *)((char *)i_18 + 131);
                          v143[2] = v85;
                          *(_QWORD *)v144 = *(_QWORD *)((char *)i_18 + 142);
                          *(_DWORD *)&v144[7] = *(unsigned int *)((char *)i_18 + 149);
                          v145 = *i_18;
                          v146 = *((_QWORD *)i_18 + 1);
                          v147 = *((_QWORD *)i_18 + 2);
                          *(_QWORD *)v148 = *(_QWORD *)v124;
                          *(_DWORD *)&v148[7] = *(_DWORD *)(v124 + 7);
                          v149 = *(_BYTE *)(i_1 + 16144);
                          *(_OWORD *)v150 = *(_OWORD *)(i_5 + i_1 + 144);
                          *(_OWORD *)&v150[16] = *(_OWORD *)(i_5 + i_1 + 160);
                          *(_OWORD *)&v150[32] = *(_OWORD *)(i_5 + i_1 + 176);
                          *(_OWORD *)&v150[48] = *(_OWORD *)(i_5 + i_1 + 192);
                          *(_OWORD *)&v150[64] = *(_OWORD *)(i_5 + i_1 + 208);
                          *(_OWORD *)&v150[80] = *(_OWORD *)(i_5 + i_1 + 224);
                          *(_OWORD *)&v150[96] = *(_OWORD *)(i_5 + i_1 + 240);
                          *(_OWORD *)&v150[112] = *(_OWORD *)(i_5 + i_1 + 256);
                          *(_OWORD *)&v150[128] = *(_OWORD *)(i_5 + i_1 + 272);
                          sub_1404DF4C0(&unk_1493C47F0, &n2094006466, 208);
                        }
                        else
                        {
                          n2086142146 = 2086142146;
                          n4_1 = 4;
                          *(_QWORD *)v130 = *(_QWORD *)((char *)i_18 + 131);
                          *(_DWORD *)&v130[7] = v85;
                          *(_QWORD *)v131 = *(_QWORD *)((char *)i_18 + 142);
                          *(_DWORD *)&v131[7] = *(unsigned int *)((char *)i_18 + 149);
                          v132 = *i_18;
                          n2592574_12[0] = *((_QWORD *)i_18 + 1);
                          n2592574_12[1] = *((_QWORD *)i_18 + 2);
                          *(_QWORD *)v134 = *(_QWORD *)v124;
                          *(_DWORD *)&v134[7] = *(_DWORD *)(v124 + 7);
                          v135 = *(unsigned __int8 *)(v122 + 20);
                          n2592574_16 = n2592574_10;
                          i_27 = i_24;
                          v138 = v81;
                          v139 = v82;
                          v140 = v83;
                          v141 = v84;
                          sub_1404DF4C0(&unk_1493C47F0, &n2086142146, 88);
                        }
LABEL_101:
                        LeaveCriticalSection(&lpCriticalSection__0);
                      }
                      else
                      {
                        sub_14AD874A8();
                      }
                      return;
                    }
                  }
                }
              }
            }
          }
        }
      }
    }
  }
}
