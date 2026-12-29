
// ===== 0x140009bb0 =====
char __fastcall sub_140009BB0(__int64 a1, __int64 a2, int a3)
{
  int v3; // r14d
  unsigned int v5; // ebx
  _QWORD *v6; // rsi
  __int64 v7; // r8
  char v8; // al
  void *StatementHandle; // rcx
  int v10; // edx
  __int64 v11; // rax
  __int64 v12; // rcx
  __int64 i; // rbx
  __int64 v14; // rax
  __int64 v15; // rcx
  char n56; // [rsp+40h] [rbp-49h] BYREF
  unsigned int n112; // [rsp+41h] [rbp-48h]
  char v19; // [rsp+45h] [rbp-44h]
  int n16252986; // [rsp+46h] [rbp-43h]
  char v21; // [rsp+4Ah] [rbp-3Fh]
  __int64 v22; // [rsp+4Ch] [rbp-3Dh]
  _BYTE v23[4]; // [rsp+54h] [rbp-35h]
  _QWORD v24[2]; // [rsp+58h] [rbp-31h]
  char v25; // [rsp+68h] [rbp-21h]
  __int64 v26; // [rsp+6Ch] [rbp-1Dh]
  __int64 v27; // [rsp+74h] [rbp-15h]
  char v28; // [rsp+7Ch] [rbp-Dh]
  __int64 v29; // [rsp+80h] [rbp-9h]
  __int64 v30; // [rsp+88h] [rbp-1h]
  char v31; // [rsp+90h] [rbp+7h]
  __int64 v32; // [rsp+94h] [rbp+Bh]
  __int64 v33; // [rsp+9Ch] [rbp+13h]
  char v34; // [rsp+A4h] [rbp+1Bh]
  __int64 v35; // [rsp+A8h] [rbp+1Fh]

  v3 = *(unsigned __int8 *)(a2 + 10);
  v5 = 0;
  if ( *(_BYTE *)(a2 + 10) )
  {
    v6 = &qword_1401B6790 + 279193 * a3;
    while ( 1 )
    {
      v7 = v5 + 4 * (v5 + 1LL);
      v8 = sub_140061E40(
             v6,
             "WZ_ArcaBattleWinGuildInsert '%s', %d, %d, %d, %d",
             (const char *)(a2 + 4 * v7),
             *(_DWORD *)(a2 + 4 * v7 + 12),
             *(unsigned __int16 *)(a2 + 4 * v7 + 16),
             *(unsigned __int16 *)(a2 + 4 * v7 + 18),
             100);
      StatementHandle = (void *)v6[3];
      if ( !v8 )
        break;
      SQLCloseCursor(StatementHandle);
      SQLFreeStmt((SQLHSTMT)v6[3], 2u);
      if ( (int)++v5 >= v3 )
      {
        LOBYTE(v3) = *(_BYTE *)(a2 + 10);
        goto LABEL_6;
      }
    }
    SQLCloseCursor(StatementHandle);
    SQLFreeStmt((SQLHSTMT)v6[3], 2u);
    sub_140066D20(
      1,
      "error-L3 : [ArcaBattle] WZ_ArcaBattleWinGuildInsert #1 %s %d",
      aDGithubMuonlin,                          // "D:\\GitHub\\MuOnline-MultiVersion\\SourceCode\\eMU\\DataServer\\DataServer\\ArcaBattle.cpp"
      267);
    LOBYTE(v14) = sub_140066D20(1, aArcabattleErro_3);// "[ArcaBattle] Error GDReqArcaBattleInfo()"
  }
  else
  {
LABEL_6:
    n56 = 56;
    v19 = -7;
    v10 = 0;
    v22 = 0;
    v23[0] = 0;
    v24[0] = 0;
    v24[1] = 0;
    v25 = 0;
    v26 = 0;
    v27 = 0;
    v28 = 0;
    v29 = 0;
    v30 = 0;
    v31 = 0;
    v32 = 0;
    v33 = 0;
    v34 = 0;
    v35 = 0;
    n16252986 = 16252986;
    n112 = 112;
    v21 = v3;
    if ( (_BYTE)v3 )
    {
      do
      {
        v11 = (unsigned int)v10++;
        v12 = 5 * v11;
        LOBYTE(v11) = *(_BYTE *)(a2 + 20 * v11 + 24);
        *(_QWORD *)&v23[4 * v12 - 8] = *(_QWORD *)(a2 + 4 * v12 + 16);
        v23[4 * v12] = v11;
        *((_DWORD *)v24 + v12) = *(_DWORD *)(a2 + 4 * v12 + 28);
        *((_WORD *)v24 + 2 * v12 + 3) = *(_WORD *)(a2 + 4 * v12 + 34);
        *((_WORD *)v24 + 2 * v12 + 2) = *(_WORD *)(a2 + 4 * v12 + 32);
      }
      while ( v10 < (unsigned __int8)v3 );
    }
    for ( i = 0; i != 20; ++i )
    {
      v14 = 120 * i;
      if ( *((_DWORD *)&qword_142E71C00 + 30 * i + 2) <= 0x13u )
      {
        if ( *(_DWORD *)((char *)&qword_142E71C00 + v14 + 12) )
        {
          v15 = *(_QWORD *)((char *)&qword_142E71C00 + v14 + 48);
          if ( v15 )
          {
            if ( *(_WORD *)((char *)&qword_142E71C00 + v14 + 110) == *(_WORD *)(a2 + 12) )
              LOBYTE(v14) = sub_1400772F0(v15, &n56, n112);
          }
        }
      }
    }
  }
  return v14;
}

// ===== 0x14000a880 =====
char __fastcall sub_14000A880(__int64 a1, __int64 a2, unsigned int a3)
{
  __int64 v4; // rax
  unsigned int n71; // r8d
  __int64 n20; // rbx
  __int64 v7; // rcx
  char n56; // [rsp+20h] [rbp-39h] BYREF
  int n71_1; // [rsp+21h] [rbp-38h]
  char v11; // [rsp+25h] [rbp-34h]
  int n16252994; // [rsp+26h] [rbp-33h]
  char v13; // [rsp+2Ah] [rbp-2Fh]
  __int64 v14; // [rsp+2Bh] [rbp-2Eh]
  __int16 v15; // [rsp+33h] [rbp-26h]
  __int64 v16; // [rsp+35h] [rbp-24h]
  __int16 v17; // [rsp+3Dh] [rbp-1Ch]
  __int64 v18; // [rsp+3Fh] [rbp-1Ah]
  __int16 v19; // [rsp+47h] [rbp-12h]
  __int64 v20; // [rsp+49h] [rbp-10h]
  __int16 v21; // [rsp+51h] [rbp-8h]
  __int64 v22; // [rsp+53h] [rbp-6h]
  __int16 v23; // [rsp+5Bh] [rbp+2h]
  __int64 v24; // [rsp+5Dh] [rbp+4h]
  __int16 v25; // [rsp+65h] [rbp+Ch]
  __int64 v26; // [rsp+70h] [rbp+17h] BYREF
  __int16 v27; // [rsp+78h] [rbp+1Fh]
  __int64 v28; // [rsp+7Ah] [rbp+21h]
  __int16 v29; // [rsp+82h] [rbp+29h]
  __int64 v30; // [rsp+84h] [rbp+2Bh]
  __int16 v31; // [rsp+8Ch] [rbp+33h]
  __int64 v32; // [rsp+8Eh] [rbp+35h]
  __int16 v33; // [rsp+96h] [rbp+3Dh]
  __int64 v34; // [rsp+98h] [rbp+3Fh]
  __int16 v35; // [rsp+A0h] [rbp+47h]
  __int64 v36; // [rsp+A2h] [rbp+49h]
  __int16 v37; // [rsp+AAh] [rbp+51h]
  __int64 v38; // [rsp+C0h] [rbp+67h] BYREF

  v38 = a1;
  LOBYTE(v38) = 0;
  if ( (unsigned __int8)sub_14000A9E0(a1, &v26, &v38, a3) )
  {
    n71 = 71;
    v13 = v38;
    v15 = v27;
    v14 = v26;
    v17 = v29;
    v16 = v28;
    v19 = v31;
    v18 = v30;
    v21 = v33;
    v20 = v32;
    n20 = 0;
    v23 = v35;
    v22 = v34;
    v25 = v37;
    n56 = 56;
    v11 = -7;
    n16252994 = 16252994;
    n71_1 = 71;
    v24 = v36;
    do
    {
      v4 = 120 * n20;
      if ( *((_DWORD *)&qword_142E71C00 + 30 * n20 + 2) <= 0x13u )
      {
        if ( *(_DWORD *)((char *)&qword_142E71C00 + v4 + 12) )
        {
          v7 = *(_QWORD *)((char *)&qword_142E71C00 + v4 + 48);
          if ( v7 )
          {
            if ( *(_WORD *)((char *)&qword_142E71C00 + v4 + 110) == *(_WORD *)(a2 + 10) )
            {
              LOBYTE(v4) = sub_1400772F0(v7, &n56, n71);
              n71 = n71_1;
            }
          }
        }
      }
      ++n20;
    }
    while ( n20 != 20 );
  }
  else
  {
    LOBYTE(v4) = sub_140066D20(1, aArcabattleErro_6);// "[ArcaBattle] Error GDReqArcaBattleJoinMemberUnder()"
  }
  return v4;
}

// ===== 0x14000ac90 =====
char __fastcall sub_14000AC90(__int64 a1, __int64 a2, int a3)
{
  int v4; // r8d
  __int64 v6; // rax
  __int64 n20; // rbx
  __int64 v8; // rcx
  char n56; // [rsp+30h] [rbp-58h] BYREF
  unsigned int n65; // [rsp+31h] [rbp-57h]
  char v12; // [rsp+35h] [rbp-53h]
  int n16252996; // [rsp+36h] [rbp-52h]
  char v14; // [rsp+3Ah] [rbp-4Eh]
  __int64 v15; // [rsp+3Bh] [rbp-4Dh] BYREF
  char v16; // [rsp+43h] [rbp-45h]
  __int64 v17; // [rsp+44h] [rbp-44h]
  char v18; // [rsp+4Ch] [rbp-3Ch]
  __int64 v19; // [rsp+4Dh] [rbp-3Bh]
  char v20; // [rsp+55h] [rbp-33h]
  __int64 v21; // [rsp+56h] [rbp-32h]
  char v22; // [rsp+5Eh] [rbp-2Ah]
  __int64 v23; // [rsp+5Fh] [rbp-29h]
  char v24; // [rsp+67h] [rbp-21h]
  __int64 v25; // [rsp+68h] [rbp-20h]
  char v26; // [rsp+70h] [rbp-18h]
  __int64 v27; // [rsp+90h] [rbp+8h] BYREF

  v27 = a1;
  n56 = 56;
  v12 = -7;
  v15 = 0;
  v4 = *(unsigned __int8 *)(a2 + 10);
  v16 = 0;
  v17 = 0;
  v18 = 0;
  v19 = 0;
  v20 = 0;
  v21 = 0;
  v22 = 0;
  v23 = 0;
  v24 = 0;
  v25 = 0;
  v26 = 0;
  n16252996 = 16252996;
  n65 = 65;
  LOBYTE(v27) = 0;
  if ( (unsigned __int8)sub_14000ADB0(0, (unsigned int)&v15, v4, (unsigned int)&v27, a3) )
  {
    n20 = 0;
    v14 = v27;
    do
    {
      v6 = 120 * n20;
      if ( *((_DWORD *)&qword_142E71C00 + 30 * n20 + 2) <= 0x13u )
      {
        if ( *(_DWORD *)((char *)&qword_142E71C00 + v6 + 12) )
        {
          v8 = *(_QWORD *)((char *)&qword_142E71C00 + v6 + 48);
          if ( v8 )
          {
            if ( *(_WORD *)((char *)&qword_142E71C00 + v6 + 110) == *(_WORD *)(a2 + 12) )
              LOBYTE(v6) = sub_1400772F0(v8, &n56, n65);
          }
        }
      }
      ++n20;
    }
    while ( n20 != 20 );
  }
  else
  {
    LOBYTE(v6) = sub_140066D20(1, aArcabattleErro_7);// "[ArcaBattle] Error GDReqABLessGuildMemberCancel()"
  }
  return v6;
}

// ===== 0x14000c440 =====
// Hidden C++ exception states: #wind=1
void __fastcall sub_14000C440(__int64 a1, __int64 a2, int a3)
{
  __int64 v3; // r14
  _BYTE *v4; // rdi
  _OWORD *v5; // rcx
  __int64 n200; // rdx
  unsigned __int8 v7; // al
  signed int n11; // ebx
  int v9; // ebp
  unsigned int v10; // edx
  _OWORD v11[352]; // [rsp+20h] [rbp-1608h] BYREF
  __int64 v12; // [rsp+1638h] [rbp+10h] BYREF

  v12 = a2;
  v3 = a3;
  v4 = (_BYTE *)sub_14007F8A4(0x200000u);
  j_memset(v4, 0, 0x200000u);
  LOBYTE(v12) = 0;
  v5 = v11;
  n200 = 200;
  do
  {
    *(_QWORD *)v5 = 0;
    *((_BYTE *)v5 + 8) = 0;
    *((_DWORD *)v5 + 3) = 0;
    *((_QWORD *)v5 + 2) = 0;
    *((_WORD *)v5 + 12) = 0;
    *((_BYTE *)v5 + 26) = 0;
    v5 = (_OWORD *)((char *)v5 + 28);
    --n200;
  }
  while ( n200 );
  v7 = sub_14000C5B0(v5, v11, &v12, (unsigned int)v3);
  if ( v7 == 1 )
  {
    n11 = 11;
    v9 = (unsigned __int8)v12;
    sub_140066D20(0, "WZ_ArcaBattleAllJoinUserSelect Count %d", (unsigned __int8)v12);
    v10 = 0;
    if ( (_BYTE)v9 )
    {
      do
      {
        *(_OWORD *)&v4[n11] = *(_OWORD *)((char *)v11 + 28 * v10);
        *(_OWORD *)&v4[n11 + 12] = *(_OWORD *)((char *)v11 + 28 * v10 + 12);
        n11 += 28;
        ++v10;
      }
      while ( (int)v10 < v9 );
    }
    *v4 = 56;
    *(_DWORD *)(v4 + 1) = n11;
    v4[5] = -7;
    *(_DWORD *)(v4 + 6) = 16253157;
    v4[10] = v9;
    sub_1400772F0(qword_142E71C30[15 * v3], v4, n11);
    sub_140066D20(0, "WZ_ArcaBattleAllJoinUserSelect DataSend size : %d", n11);
  }
  else
  {
    sub_140066D20(1, "[ArcaBattle Error - GDReqArcaBattleAllJoinUser] Ret : %d", v7);
  }
  j_j_j_free(v4);
}

// ===== 0x14000c0f0 =====
// Hidden C++ exception states: #wind=1
void __fastcall sub_14000C0F0(__int64 a1, __int64 a2, int a3)
{
  __int64 v3; // rsi
  _BYTE *v4; // rdi
  signed int n12; // ebx
  _OWORD *v6; // rcx
  __int64 n250; // rdx
  unsigned __int64 v8; // r9
  unsigned __int64 v9; // rdx
  _OWORD v10[251]; // [rsp+20h] [rbp-FB8h] BYREF
  int v11; // [rsp+FF0h] [rbp+18h] BYREF

  v3 = a3;
  v4 = (_BYTE *)sub_14007F8A4(0x200000u);
  j_memset(v4, 0, 0x200000u);
  n12 = 12;
  v11 = 0;
  v6 = v10;
  n250 = 250;
  do
  {
    *((_DWORD *)v6 + 3) = 0;
    *(_QWORD *)v6 = 0;
    *((_BYTE *)v6++ + 8) = 0;
    --n250;
  }
  while ( n250 );
  sub_14000C200(v6, v10, &v11, (unsigned int)v3);
  v8 = v11;
  v9 = 0;
  if ( v11 )
  {
    do
    {
      *(_OWORD *)&v4[n12] = v10[v9];
      n12 += 16;
      ++v9;
    }
    while ( v9 < v8 );
  }
  *v4 = 56;
  *(_DWORD *)(v4 + 1) = n12;
  v4[5] = -7;
  *(_DWORD *)(v4 + 6) = 16253180;
  *((_WORD *)v4 + 5) = v8;
  sub_1400772F0(qword_142E71C30[15 * v3], v4, n12);
  j_j_j_free(v4);
}
