// Hidden C++ exception states: #wind=2
__int64 __fastcall sub_14000D480(__int64 a1, int n0x18F)
{
  __int64 n0x18F_1; // r14
  __int64 v3; // r13
  __int64 v4; // rbx
  _QWORD *v5; // rsi
  size_t v6; // rax
  unsigned __int8 *v7; // r15
  unsigned __int8 *v8; // rdi
  unsigned __int8 v9; // bl
  __int64 v10; // rax
  void (__fastcall ***v11)(_QWORD, __int64); // rax
  int v12; // edi
  __int64 v13; // rcx
  int v14; // eax
  __int64 v15; // rcx
  int v16; // eax
  __int64 v17; // rcx
  unsigned int v18; // eax
  __int64 v19; // r15
  int v20; // r8d
  _QWORD *i_1; // rcx
  _BYTE *i; // rdx
  unsigned int v23; // ebx
  __int64 v24; // rcx
  int v25; // eax
  __int64 v26; // rcx
  int v27; // eax
  __int64 v28; // rcx
  int v29; // eax
  __int64 v30; // rcx
  int v31; // eax
  int v32; // eax
  char v33; // al
  __int64 v34; // rcx
  int v35; // eax
  __int64 v36; // rcx
  __int16 v37; // ax
  int v38; // eax
  __int64 v39; // rcx
  int v40; // eax
  __int64 v41; // rcx
  _BYTE v43[8]; // [rsp+30h] [rbp-D0h] BYREF
  __int64 v44; // [rsp+38h] [rbp-C8h]
  _OWORD v45[11]; // [rsp+40h] [rbp-C0h] BYREF
  __int64 v46; // [rsp+F0h] [rbp-10h]
  __int16 n20673; // [rsp+100h] [rbp+0h] BYREF
  char v48; // [rsp+102h] [rbp+2h]
  __int16 v49; // [rsp+104h] [rbp+4h]
  _QWORD v50[2]; // [rsp+106h] [rbp+6h]
  __int64 v51; // [rsp+118h] [rbp+18h]
  char Destination[8]; // [rsp+120h] [rbp+20h] BYREF
  int v53; // [rsp+128h] [rbp+28h]
  __int16 v54; // [rsp+12Ch] [rbp+2Ch]
  char n25; // [rsp+12Eh] [rbp+2Eh]
  char v56; // [rsp+12Fh] [rbp+2Fh]
  int v57; // [rsp+130h] [rbp+30h]
  __int16 v58; // [rsp+134h] [rbp+34h]
  char Destination_1[16]; // [rsp+136h] [rbp+36h] BYREF
  int v60; // [rsp+146h] [rbp+46h]
  char Destination_2[16]; // [rsp+150h] [rbp+50h] BYREF
  _BYTE v62[128]; // [rsp+160h] [rbp+60h] BYREF
  __int128 v63; // [rsp+1E0h] [rbp+E0h]
  __int128 v64; // [rsp+1F0h] [rbp+F0h]
  __int64 v65; // [rsp+200h] [rbp+100h]

  n0x18F_1 = n0x18F;
  v3 = a1;
  n20673 = 20673;
  v48 = 1;
  v49 = *(_WORD *)(a1 + 4);
  LOBYTE(a1) = 1;
  v4 = std::locale::_Init(a1);
  v44 = v4;
  v5 = (_QWORD *)(v3 + 6);
  v6 = j_strlen((const char *)(v3 + 6));
  v7 = (unsigned __int8 *)(v3 + 6 + v6);
  if ( v5 != (_QWORD *)((char *)v5 + v6) )
  {
    v8 = (unsigned __int8 *)(v3 + 6);
    do
    {
      v9 = *v8;
      v10 = sub_140003BC0((__int64)v43);
      *v8++ = std::ctype<unsigned short>::is(v10, v9);
    }
    while ( v8 != v7 );
    v4 = v44;
  }
  if ( v4 )
  {
    v11 = (void (__fastcall ***)(_QWORD, __int64))(*(__int64 (__fastcall **)(__int64))(*(_QWORD *)v4 + 16LL))(v4);
    if ( v11 )
      (**v11)(v11, 1);
  }
  v50[0] = *v5;
  *(_DWORD *)((char *)v50 + 7) = *(_DWORD *)(v3 + 13);
  n25 = 1;
  *(_QWORD *)Destination_2 = 0;
  *(_WORD *)&Destination_2[8] = 0;
  Destination_2[10] = 0;
  v12 = -1;
  *(_QWORD *)v62 = -1;
  memset(&v62[8], 0, 106);
  *(_WORD *)&v62[114] = -1;
  *(_DWORD *)&v62[116] = -1;
  *(_WORD *)&v62[120] = -1;
  v62[122] = 0;
  *(_DWORD *)&v62[124] = 0;
  *(_QWORD *)&v63 = -1;
  *((_QWORD *)&v63 + 1) = -1;
  v64 = 0xFFFFFFFFFFFFFFFFuLL;
  LOWORD(v65) = 255;
  BYTE2(v65) = 0;
  if ( (unsigned __int8)sub_140002750(0, (__int64)Destination_2, (const char *)(v3 + 6)) )
    goto LABEL_60;
  if ( !(unsigned __int8)sub_140016EA0(
                           &off_14002C910,
                           "SELECT IP,HWID FROM MEMB_STAT WHERE memb___id='%s'",
                           (const char *)(v3 + 6))
    || SQLFetch(Handle) == 100 )
  {
    goto LABEL_59;
  }
  v14 = sub_1400171B0(v13, aIp);                // "IP"
  if ( v14 == -1 )
    *(_OWORD *)&v62[24] = 0;
  else
    strncpy_s(&v62[24], 0x10u, &byte_14002D552[0x2000 * (__int64)v14], 0xFu);
  v16 = sub_1400171B0(v15, aHwid);              // "HWID"
  if ( v16 == -1 )
    memset(&v62[40], 0, 74);
  else
    strncpy_s(&v62[40], 0x4Au, &byte_14002D552[0x2000 * (__int64)v16], 0x49u);
  SQLCloseCursor(Handle);
  SQLFreeStmt(Handle, 2u);
  v18 = sub_140006730(v17, &v62[40]);
  v19 = 136 * n0x18F_1;
  v20 = *((unsigned __int16 *)&unk_144308160 + 68 * n0x18F_1 + 54);
  i_1 = *((_QWORD **)i_0 + 1);
  for ( i = i_0; !*((_BYTE *)i_1 + 25); i_1 = (_QWORD *)*i_1 )
  {
    if ( *((_DWORD *)i_1 + 7) >= v20 )
      i = i_1;
    else
      i_1 += 2;
  }
  if ( i[25] || v20 < *((_DWORD *)i + 7) )
    i = i_0;
  if ( (i == i_0 || !*((_DWORD *)i + 9)) && v18 >= dword_1483257C0 )
    goto LABEL_60;
  EnterCriticalSection(&CriticalSection);
  v23 = *((_DWORD *)&Block + 2);
  LeaveCriticalSection(&CriticalSection);
  if ( v23 >= dword_1402F7DB0 )
    goto LABEL_60;
  if ( !(unsigned __int8)sub_140016EA0(
                           &off_14002C910,
                           "SELECT sno__numb,memb__pwd,bloc_code,memb_guid,memb___id FROM MEMB_INFO WHERE memb___id='%s'",
                           (const char *)(v3 + 6))
    || SQLFetch(Handle) == 100 )
  {
    goto LABEL_59;
  }
  if ( byte_1402F7E63 == 1 )
  {
    v25 = sub_1400171B0(v24, aMembPwd_0);       // "memb__pwd"
    if ( v25 != -1 )
    {
LABEL_33:
      strncpy_s(Destination, 0xEu, &byte_14002D552[0x2000 * (__int64)v25], 0xDu);
      goto LABEL_34;
    }
  }
  else
  {
    v25 = sub_1400171B0(v24, aSnoNumb_0);       // "sno__numb"
    if ( v25 != -1 )
      goto LABEL_33;
  }
  *(_QWORD *)Destination = 0;
  v53 = 0;
  v54 = 0;
LABEL_34:
  v27 = sub_1400171B0(v26, aMembPwd_1);         // "memb__pwd"
  if ( v27 == -1 )
    *(_OWORD *)&v62[8] = 0;
  else
    strncpy_s(&v62[8], 0x10u, &byte_14002D552[0x2000 * (__int64)v27], 0xFu);
  v29 = sub_1400171B0(v28, aMembGuid);          // "memb_guid"
  if ( v29 == -1 )
    v31 = -1;
  else
    v31 = atoi(&byte_14002D552[0x2000 * (__int64)v29]);
  v57 = v31;
  v32 = sub_1400171B0(v30, aBlocCode_0);        // "bloc_code"
  if ( v32 == -1 )
    v33 = -1;
  else
    v33 = atoi(&byte_14002D552[0x2000 * (__int64)v32]);
  v56 = v33;
  SQLCloseCursor(Handle);
  SQLFreeStmt(Handle, 2u);
  if ( v56 == 1 )
    goto LABEL_60;
  if ( !(unsigned __int8)sub_140016EA0(&off_14002C910, "EXEC WZ_GetAccountLevel '%s'", (const char *)(v3 + 6))
    || SQLFetch(Handle) == 100 )
  {
    goto LABEL_59;
  }
  v35 = sub_1400171B0(v34, aAccountlevel_1);    // "AccountLevel"
  v37 = v35 == -1 ? -1 : atoi(&byte_14002D552[0x2000 * (__int64)v35]);
  v58 = v37;
  v38 = sub_1400171B0(v36, aAccountexpired_1);  // "AccountExpireDate"
  if ( v38 == -1 )
  {
    *(_OWORD *)Destination_1 = 0;
    v60 = 0;
  }
  else
  {
    strncpy_s(Destination_1, 0x14u, &byte_14002D552[0x2000 * (__int64)v38], 0x13u);
  }
  SQLCloseCursor(Handle);
  SQLFreeStmt(Handle, 2u);
  sub_140016EA0(
    &off_14002C910,
    "EXEC WZ_CONNECT_MEMB '%s','%s','%s','%s'",
    (const char *)(v3 + 6),
    &byte_144308198[v19],
    &v62[24],
    &v62[40]);
  SQLCloseCursor(Handle);
  SQLFreeStmt(Handle, 2u);
  if ( !(unsigned __int8)sub_140016EA0(
                           &off_14002C910,
                           "SELECT AccountIndex FROM AccountCharacter WHERE Id='%s'",
                           (const char *)(v3 + 6))
    || SQLFetch(Handle) == 100 )
  {
LABEL_59:
    SQLCloseCursor(Handle);
    SQLFreeStmt(Handle, 2u);
LABEL_60:
    n25 = 25;
    return sub_140018B50(&qword_1443155E0, (unsigned int)n0x18F_1, &n20673, HIBYTE(n20673));
  }
  v40 = sub_1400171B0(v39, aAccountindex);      // "AccountIndex"
  if ( v40 != -1 )
    v12 = atoi(&byte_14002D552[0x2000 * (__int64)v40]);
  v51 = v12;
  SQLCloseCursor(Handle);
  SQLFreeStmt(Handle, 2u);
  sub_140018B50(&qword_1443155E0, (unsigned int)n0x18F_1, &n20673, HIBYTE(n20673));
  strcpy_s(Destination_2, 0xBu, (const char *)(v3 + 6));
  *(_QWORD *)v62 = v51;
  *(_WORD *)&v62[114] = *(_WORD *)(v3 + 4);
  *(_DWORD *)&v62[116] = v57;
  *(_WORD *)&v62[120] = *(_WORD *)((char *)&unk_144308160 + v19 + 108);
  v62[122] = 0;
  *(_DWORD *)&v62[124] = 0;
  v63 = 0xFFFFFFFF;
  v64 = 0u;
  LOWORD(v65) = 255;
  BYTE2(v65) = -1;
  v45[0] = *(_OWORD *)Destination_2;
  v45[1] = *(_OWORD *)v62;
  v45[2] = *(_OWORD *)&v62[16];
  v45[3] = *(_OWORD *)&v62[32];
  v45[4] = *(_OWORD *)&v62[48];
  v45[5] = *(_OWORD *)&v62[64];
  v45[6] = *(_OWORD *)&v62[80];
  v45[7] = *(_OWORD *)&v62[96];
  v45[8] = *(_OWORD *)&v62[112];
  v45[9] = 0xFFFFFFFF;
  v45[10] = 0u;
  v46 = v65;
  sub_1400029C0(0, (const char *)v45);
  sub_140005070(v41, &v62[40], (const char *)(v3 + 6), *(_WORD *)((char *)&unk_144308160 + v19 + 108));
  return sub_1400162B0(
           &off_14002C190,
           1,
           "[AccountInfo][restore] Account connected (Account: %s, IpAddress: %s, GameServerCode: %d)",
           Destination_2,
           &v62[24],
           *(unsigned __int16 *)&v62[120]);
}
