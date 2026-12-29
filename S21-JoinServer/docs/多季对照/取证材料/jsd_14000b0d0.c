// positive sp value has been detected, the output may be wrong!
// Hidden C++ exception states: #wind=8
__int64 __fastcall sub_14000B0D0(
        __int64 n147724720_4,
        int n0x18F,
        __int64 a3,
        __int64 a4,
        unsigned int n0x18Fa,
        int a6,
        int a7,
        int a8,
        int a9,
        int a10,
        __int64 a11,
        int a12,
        int a13,
        __int64 a14,
        __int64 a15,
        __int64 a16,
        int a17,
        __int64 a18)
{
  __int64 n0x18F_1; // r15
  __int64 n147724720_2; // r13
  __int64 n32_4; // rbx
  _QWORD *v21; // rsi
  size_t v22; // rax
  unsigned __int8 *v23; // r14
  unsigned __int8 *v24; // rdi
  unsigned __int8 v25; // bl
  __int64 v26; // rax
  void (__fastcall ***v27)(_QWORD, __int64); // rax
  size_t n0xB; // rax
  int n11; // ecx
  __int64 v30; // r8
  unsigned __int64 n0x27; // rdx
  int v32; // eax
  unsigned __int64 v33; // rcx
  unsigned int v34; // r8d
  __int64 v35; // r10
  int v36; // edx
  _QWORD *v37; // rax
  __int64 n147735342_6; // rax
  __int64 n147735342_5; // rbx
  int v40; // eax
  _OWORD *v41; // rdx
  unsigned __int64 v42; // r8
  __int64 n32_3; // rax
  unsigned __int64 i; // rcx
  __int64 n147735342_4; // rbx
  void *v46; // rcx
  __int64 v47; // rcx
  __int64 n147735342_3; // rax
  int v49; // edx
  int v50; // ecx
  int v51; // r8d
  int v52; // r9d
  __int64 v53; // rcx
  int v54; // eax
  char *v55; // r9
  int n16; // edx
  int v57; // r8d
  char n65; // al
  char v59; // al
  char v60; // al
  int j_1; // eax
  char v62; // r9
  unsigned int j; // r8d
  __int64 v64; // r9
  __int64 n400; // rcx
  __int64 v66; // r8
  char *v67; // rdx
  int v68; // ecx
  unsigned __int64 n1022047056_7; // kr00_8
  __int64 n1022047056_2; // rax
  __int64 n147735342_1; // rbx
  __int64 n1022047056_3; // rbx
  int v73; // edx
  int v74; // r8d
  int v75; // r9d
  unsigned __int64 n1022047056_6; // kr08_8
  __int64 n147724720_1; // rax
  __int64 n32_2; // rbx
  unsigned __int64 n1022047056_5; // kr10_8
  __int64 n47497_4; // r8
  int v82; // edx
  int v83; // ecx
  int v84; // r9d
  __int64 n1022047056_4; // [rsp+0h] [rbp-148h] BYREF
  __int64 n0x18F_2; // [rsp+8h] [rbp-140h] BYREF
  __int64 n1022047056; // [rsp+10h] [rbp-138h] BYREF
  __int64 n32_1; // [rsp+18h] [rbp-130h] BYREF
  __int64 n147735342; // [rsp+20h] [rbp-128h] BYREF
  __int64 n147724720; // [rsp+28h] [rbp-120h]
  __int64 n32; // [rsp+30h] [rbp-118h]
  __int64 n1022047056_1; // [rsp+38h] [rbp-110h]
  __int64 n147724720_3; // [rsp+40h] [rbp-108h]
  __int64 n147735342_2; // [rsp+98h] [rbp-B0h] BYREF
  _QWORD v95[2]; // [rsp+A0h] [rbp-A8h] BYREF
  _QWORD v96[4]; // [rsp+B0h] [rbp-98h] BYREF
  char *_[0_9A_F]_8_(_[0_9A_F]_8_)_7_$; // [rsp+D0h] [rbp-78h] BYREF
  _QWORD v98[2]; // [rsp+D8h] [rbp-70h] BYREF
  __int64 v99; // [rsp+E8h] [rbp-60h] BYREF
  __int128 v100; // [rsp+F0h] [rbp-58h] BYREF
  __int64 v101; // [rsp+100h] [rbp-48h]
  _QWORD *v102; // [rsp+108h] [rbp-40h]
  _QWORD *v103; // [rsp+110h] [rbp-38h] BYREF
  __int64 v104; // [rsp+118h] [rbp-30h]
  _QWORD *v105; // [rsp+120h] [rbp-28h]
  _QWORD *v106; // [rsp+128h] [rbp-20h]
  __int64 n71020283; // [rsp+130h] [rbp-18h]
  __int64 v108; // [rsp+138h] [rbp-10h]
  int v109; // [rsp+140h] [rbp-8h] BYREF
  char v110; // [rsp+144h] [rbp-4h]
  __int128 v111; // [rsp+150h] [rbp+8h]
  __int64 v112; // [rsp+160h] [rbp+18h]
  _QWORD v113[7]; // [rsp+168h] [rbp+20h] BYREF
  char v114; // [rsp+1A8h] [rbp+60h]
  unsigned int v115; // [rsp+1ACh] [rbp+64h]
  char v116; // [rsp+1C0h] [rbp+78h]
  int n10000000; // [rsp+1C4h] [rbp+7Ch]
  int n600; // [rsp+1C8h] [rbp+80h]
  __int16 n20673; // [rsp+1E0h] [rbp+98h] BYREF
  char v120; // [rsp+1E2h] [rbp+9Ah]
  __int16 v121; // [rsp+1E4h] [rbp+9Ch]
  _BYTE v122[11]; // [rsp+1E6h] [rbp+9Eh]
  char n2; // [rsp+20Eh] [rbp+C6h]
  _QWORD v124[2]; // [rsp+230h] [rbp+E8h] BYREF
  __int64 v125; // [rsp+240h] [rbp+F8h]
  _BYTE Str2[106]; // [rsp+248h] [rbp+100h] BYREF
  __int16 v127; // [rsp+2B2h] [rbp+16Ah]
  int v128; // [rsp+2B4h] [rbp+16Ch]
  unsigned __int16 v129; // [rsp+2B8h] [rbp+170h]
  __int16 v130; // [rsp+2BAh] [rbp+172h]
  int v131; // [rsp+2BCh] [rbp+174h]
  __int64 v132; // [rsp+2C0h] [rbp+178h]
  __int64 v133; // [rsp+2C8h] [rbp+180h]
  __int64 v134; // [rsp+2D0h] [rbp+188h]
  __int64 v135; // [rsp+2D8h] [rbp+190h]
  __int16 n255; // [rsp+2E0h] [rbp+198h]
  char v137; // [rsp+2E2h] [rbp+19Ah]
  _DWORD v138[17]; // [rsp+2F0h] [rbp+1A8h] BYREF
  __int64 v139; // [rsp+334h] [rbp+1ECh]
  char v140; // [rsp+38Ch] [rbp+244h]
  _BYTE v141[17]; // [rsp+390h] [rbp+248h] BYREF
  __int64 v142; // [rsp+3A8h] [rbp+260h]
  int v143; // [rsp+3B8h] [rbp+270h]
  __int64 n47497_3; // [rsp+3E8h] [rbp+2A0h] BYREF
  __int64 n47497_2; // [rsp+3F0h] [rbp+2A8h]
  __int64 n47497; // [rsp+3F8h] [rbp+2B0h] BYREF
  __int64 n47497_1; // [rsp+410h] [rbp+2C8h]

  n0x18F_1 = n0x18F;
  n147724720_2 = n147724720_4;
  n20673 = 20673;
  v120 = 1;
  v121 = *(_WORD *)(n147724720_4 + 4);
  LOBYTE(n147724720_4) = 1;
  n32_4 = std::locale::_Init(n147724720_4);
  *(_QWORD *)&v141[8] = n32_4;
  v21 = (_QWORD *)(n147724720_2 + 6);
  v22 = j_strlen((const char *)(n147724720_2 + 6));
  v23 = (unsigned __int8 *)(v22 + n147724720_2 + 6);
  v24 = (unsigned __int8 *)(n147724720_2 + 6);
  if ( v21 != (_QWORD *)((char *)v21 + v22) )
  {
    do
    {
      v25 = *v24;
      v26 = sub_140003BC0((__int64)v141);
      *v24++ = std::ctype<unsigned short>::is(v26, v25);
    }
    while ( v24 != v23 );
    n32_4 = *(_QWORD *)&v141[8];
  }
  if ( n32_4 )
  {
    v27 = (void (__fastcall ***)(_QWORD, __int64))(*(__int64 (__fastcall **)(__int64))(*(_QWORD *)n32_4 + 16LL))(n32_4);
    if ( v27 )
      (**v27)(v27, 1);
  }
  n0xB = j_strlen((const char *)(n147724720_2 + 6));
  if ( n0xB < 0xB )
    j_memset((char *)v21 + n0xB, 0, 11 - n0xB);
  *(_QWORD *)v122 = *v21;
  *(_DWORD *)&v122[7] = *(_DWORD *)(n147724720_2 + 13);
  n2 = 1;
  n11 = 0;
  v30 = 0x8500000000LL;
  do
  {
    n0x27 = *((char *)v21 + (unsigned int)n11);
    if ( (unsigned __int8)n0x27 <= 0x27u && _bittest64(&v30, n0x27) )
      goto LABEL_26;
    ++n11;
  }
  while ( n11 < 11 );
  v32 = j_strlen((const char *)(n147724720_2 + 6));
  v34 = 0;
  if ( v32 > 0 )
  {
    v35 = 0x7FFFFFE03FFLL;
    while ( 1 )
    {
      v36 = *((unsigned __int8 *)v21 + v34);
      v33 = (unsigned int)(v36 - 48);
      if ( ((unsigned __int8)(v36 - 48) > 0x2Au || !_bittest64(&v35, v33)) && (unsigned __int8)(v36 - 97) > 0x19u )
        break;
      if ( (int)++v34 >= v32 )
        goto LABEL_19;
    }
    sub_140019BF0(
      1,
      "[AntiDup]warning the [Account:%s] tries to combine invalid characters",
      (const char *)(n147724720_2 + 6));
LABEL_26:
    n2 = 2;
    n32_3 = sub_140018B50(&qword_1443155E0, (unsigned int)n0x18F_1, &n20673, HIBYTE(n20673));
    v68 = v143;
    n1022047056_7 = __readeflags();
    n1022047056_1 = n1022047056_7;
    n32 = 32;
    n147724720 = n147724720_2;
    n147735342 = 147735342;
    n32_1 = n32_3;
    n1022047056 = 1022047056;
    n0x18F_2 = n0x18F_1;
    _InterlockedExchange64(&n0x18F_2, (__int64)&n0x18F_2);
    n32_1 = n32_4;
    n1022047056 = n1022047056_1;
    n0x18F_2 = n1022047056_1;
    n1022047056_2 = n1022047056_1;
    n1022047056_4 = (__int64)&v109;
    _InterlockedExchange64(&n1022047056_4, (__int64)&n1022047056);
    n147735342_1 = n147735342;
    n147735342 = n1022047056_2;
    n32 = n147735342_1;
    n0x18F_2 = n1022047056;
    n1022047056_3 = n1022047056;
    n1022047056_4 = 1;
    _InterlockedExchange64(&n1022047056_4, (__int64)&n1022047056);
    n1022047056_4 = n1022047056;
    n0x18F_2 = n1022047056_3;
    n1022047056 = 47497;
    return sub_1486C3595(v68, v73, v74, v75, n0x18Fa, a6, a7, a8, a9, a10, a11, a12, a13, a14, a15, a16, a17, a18);
  }
LABEL_19:
  n147735342_2 = 0;
  v96[3] = v95;
  LOBYTE(v33) = 1;
  v96[1] = std::locale::_Init(v33);
  v95[0] = ((__int64 (__fastcall *)(_QWORD *))sub_14000E440)(v96);
  v95[1] = sub_140003BC0((__int64)v96);
  _[0_9A_F]_8_(_[0_9A_F]_8_)_7_$ = a09aF809aF87;// "^[0-9A-F]{8}(-[0-9A-F]{8}){7}$"
  v98[0] = &a09aF809aF87[30];                   // "^[0-9A-F]{8}(-[0-9A-F]{8}){7}$"
  v98[1] = 0;
  v99 = 0;
  v100 = 0;
  v101 = 0;
  v37 = (_QWORD *)sub_14001CBC8(0x30u);
  v37[1] = 20;
  v37[2] = 0;
  v37[3] = 0;
  *v37 = &std::_Root_node::`vftable';
  v37[4] = 0;
  v37[5] = 0;
  v102 = v37;
  v103 = v37;
  LODWORD(v104) = 1;
  v105 = v95;
  v106 = v95;
  LODWORD(v108) = 1;
  v110 = 0;
  n71020283 = 71020283;
  ((void (__fastcall *)(char **))sub_14000F0E0)(&_[0_9A_F]_8_(_[0_9A_F]_8_)_7_$);
  n147735342_6 = ((__int64 (__fastcall *)(char **))sub_14000DF00)(&_[0_9A_F]_8_(_[0_9A_F]_8_)_7_$);
  n147735342_5 = n147735342_6;
  if ( n147735342_6 )
    _InterlockedIncrement((volatile signed __int32 *)(n147735342_6 + 44));
  ((void (__fastcall *)(__int64 *))sub_14000DD60)(&n147735342_2);
  n147735342_2 = n147735342_5;
  ((void (__fastcall *)(__int64 *))sub_140012400)(&v99);
  v40 = j_strlen((const char *)(n147724720_2 + 44));
  if ( !n147735342_2 )
    goto LABEL_42;
  sub_14000E1B0(
    (unsigned int)&_[0_9A_F]_8_(_[0_9A_F]_8_)_7_$,
    n147724720_2 + 44,
    v40 + n147724720_2 + 44,
    (unsigned int)v95,
    n147735342_2,
    *(_DWORD *)(n147735342_2 + 40),
    *(_DWORD *)(n147735342_2 + 32),
    16);
  _[0_9A_F]_8_(_[0_9A_F]_8_)_7_$ = (char *)v113[4];
  if ( v115 > 1 )
  {
    ((void (__fastcall *)(_QWORD *, _QWORD))sub_14000F860)(v98, v115);
    v41 = (_OWORD *)v101;
    v42 = (v101 - *((_QWORD *)&v100 + 1)) >> 4;
    if ( v115 >= v42 )
    {
      if ( v115 > v42 )
      {
        if ( v115 <= (unsigned __int64)(((__int64)v102 - *((_QWORD *)&v100 + 1)) >> 4) )
        {
          for ( i = v115 - v42; i; --i )
            *v41++ = 0;
          v101 = (__int64)v41;
        }
        else
        {
          ((void (__fastcall *)(char *, _QWORD))sub_140010B70)((char *)&v100 + 8, v115);
        }
      }
    }
    else
    {
      v101 = *((_QWORD *)&v100 + 1) + 16LL * v115;
    }
  }
  v116 = 1;
  n10000000 = 10000000;
  n600 = 600;
  v113[3] = 0;
  v114 = 0;
  n147735342_4 = (unsigned __int8)((__int64 (__fastcall *)(char **, _QWORD))sub_14000E620)(
                                    &_[0_9A_F]_8_(_[0_9A_F]_8_)_7_$,
                                    v113[6]);
  ((void (__fastcall *)(_QWORD *))sub_14000E120)(v113);
  v46 = (void *)v111;
  if ( (_QWORD)v111 )
  {
    if ( ((v112 - (_QWORD)v111) & 0xFFFFFFFFFFFFFFF0uLL) >= 0x1000 )
    {
      if ( (unsigned __int64)(v111 - *(_QWORD *)(v111 - 8) - 8) > 0x1F )
        __fastfail(5u);
      v46 = *(void **)(v111 - 8);
    }
    j_j_j_free(v46);
    v111 = 0;
    v112 = 0;
  }
  ((void (__fastcall *)(_QWORD **))sub_14000DE80)(&v103);
  ((void (__fastcall *)(char **))sub_14000DE80)(&_[0_9A_F]_8_(_[0_9A_F]_8_)_7_$);
  if ( !(_BYTE)n147735342_4 )
    goto LABEL_42;
  pcbValue = -3;
  SQLBindParameter(Handle, 1u, 1, 1, 12, 0x4Au, 0, (SQLPOINTER)(n147724720_2 + 44), 0, &pcbValue);
  if ( (unsigned __int8)sub_140016EA0(&off_14002C910, aSelectAccountF) && SQLFetch(Handle) != 100 )// "SELECT Account FROM BanMacInfo WHERE HardwareId=?"
  {
    SQLCloseCursor(Handle);
    SQLFreeStmt(Handle, 2u);
LABEL_42:
    n2 = 97;
LABEL_43:
    sub_140018B50(&qword_1443155E0, (unsigned int)n0x18F_1, &n20673, HIBYTE(n20673));
    n1022047056_5 = __readeflags();
    n1022047056_1 = n1022047056_5;
    n32 = 32;
    n147724720 = 147724720;
    n147735342 = n147735342_2;
    n32_1 = -1;
    _InterlockedExchange64(&n32_1, (__int64)&n32_1);
    n47497 = n47497_1;
    n47497_2 = n47497_1;
    n47497_3 = n47497_4;
    LODWORD(n47497_4) = _InterlockedExchange64(&n47497_3, (__int64)&n47497);
    n47497_3 = n47497;
    n47497_2 = n147724720_2;
    n47497 = 47497;
    return sub_1486C3595(v83, v82, n47497_4, v84, n0x18Fa, a6, a7, a8, a9, a10, a11, a12, a13, a14, a15, a16, a17, a18);
  }
  SQLCloseCursor(Handle);
  SQLFreeStmt(Handle, 2u);
  v140 = 0;
  v139 = 0;
  v138[13] = 1732584193;
  v138[14] = -271733879;
  v138[15] = -1732584194;
  v138[16] = 271733878;
  memset(v124, 0, 11);
  v125 = -1;
  memset(Str2, 0, sizeof(Str2));
  v127 = -1;
  v128 = -1;
  v129 = -1;
  LOBYTE(v130) = 0;
  v131 = 0;
  v132 = -1;
  v133 = -1;
  v134 = -1;
  v135 = 0;
  n255 = 255;
  v137 = 0;
  n147735342_3 = sub_140002750(v47, (__int64)v124, (const char *)(n147724720_2 + 6));
  if ( !(_BYTE)n147735342_3 || *(_BYTE *)(n147724720_2 + 118) )
  {
    n1022047056_6 = __readeflags();
    n1022047056_1 = n1022047056_6;
    n32 = 27;
    n147724720 = 147703982;
    n32_1 = n147735342_3;
    n147735342 = n147735342_3;
    n1022047056 = (__int64)&v109;
    _InterlockedExchange64(&n1022047056, (__int64)&n1022047056);
    n147735342 = n147735342_4;
    n147724720_1 = n147724720_3;
    n32_1 = n32;
    n32_2 = n32;
    n1022047056 = 0;
    _InterlockedExchange64(&n1022047056, (__int64)&n147735342);
    n147724720 = n147724720_1;
    n1022047056_1 = n32_2;
    n1022047056 = n147724720_2 + 44;
    n1022047056_4 = _InterlockedExchange64(&n1022047056, (__int64)&n147735342);
    n1022047056 = 47497;
    return sub_1486C3595(v50, v49, v51, v52, n0x18Fa, a6, a7, a8, a9, a10, a11, a12, a13, a14, a15, a16, a17, a18);
  }
  else
  {
    if ( dword_1402F7E80 )
    {
      if ( !(unsigned __int8)sub_140016EA0(
                               &off_14002C910,
                               "SELECT memb__pwd FROM MEMB_INFO WHERE memb___id='%s'",
                               (const char *)(n147724720_2 + 6))
        || SQLFetch(Handle) == 100 )
      {
        SQLCloseCursor(Handle);
        SQLFreeStmt(Handle, 2u);
        n2 = 2;
        goto LABEL_43;
      }
      v54 = ((__int64 (__fastcall *)(__int64, char *))sub_1400171B0)(v53, aMembPwd);// "memb__pwd"
      *(_OWORD *)v141 = 0;
      if ( v54 != -1 )
      {
        v55 = (char *)&unk_14002D552 + 0x2000 * (__int64)v54;
        n16 = 0;
        v57 = 0;
        do
        {
          n65 = v55[v57];
          if ( !n65 )
            break;
          if ( (v57 & 1) != 0 )
          {
            v60 = n65 < 65 ? n65 - 48 : n65 - 55;
            v141[n16++] |= v60;
          }
          else
          {
            v59 = n65 < 65 ? n65 - 48 : n65 - 55;
            v141[n16] = 16 * v59;
          }
          ++v57;
        }
        while ( n16 < 16 );
      }
      SQLCloseCursor(Handle);
      SQLFreeStmt(Handle, 2u);
      j_1 = j_strlen((const char *)(n147724720_2 + 6));
      v62 = 0;
      for ( j = 0; (int)j < j_1; ++j )
        v62 += *((_BYTE *)v21 + j) + 17;
      if ( !sub_140001550(
              (__int64)v138,
              (const char *)(n147724720_2 + 17),
              (__int64)v141,
              (unsigned __int8)(v62 - 17 * j_1 - 86)) )
      {
        n2 = 0;
        goto LABEL_43;
      }
    }
    else if ( j_strcmp((const char *)(n147724720_2 + 17), Str2) )
    {
      n2 = 0;
      goto LABEL_43;
    }
    n2 = 3;
    sub_140018B50(&qword_1443155E0, (unsigned int)n0x18F_1, &n20673, HIBYTE(n20673));
    v64 = v129;
    n400 = 0;
    while ( 1 )
    {
      v66 = 136LL * (unsigned int)n400;
      v67 = (char *)&unk_144308160 + v66;
      if ( *(_DWORD *)((char *)&unk_144308160 + v66 + 8) <= 0x18Fu
        && *((_DWORD *)v67 + 3)
        && *((_QWORD *)v67 + 4) != -1
        && *(_WORD *)((char *)&unk_144308160 + v66 + 108) == v129 )
      {
        break;
      }
      n400 = (unsigned int)(n400 + 1);
      if ( (int)n400 >= 400 )
        return ((__int64 (__fastcall *)(__int64, char *, __int64, __int64))sub_148CD29D4)(n400, v67, v66, v64);
    }
    if ( v67 )
    {
      *(_WORD *)v141 = 8385;
      v141[2] = 48;
      *(_WORD *)&v141[4] = v127;
      *(_QWORD *)&v141[6] = v124[0];
      *(_DWORD *)&v141[13] = *(_DWORD *)((char *)v124 + 7);
      v142 = v125;
      sub_140018B50(&qword_1443155E0, *((unsigned int *)v67 + 2), v141, 32);
    }
    return ((__int64 (__fastcall *)(__int64, char *, __int64, __int64))sub_148CD29D4)(n400, v67, v66, v64);
  }
}
