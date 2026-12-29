// Source: ida_pseudo\GameServer_pseudo\shard_013.json key 0x1402cea40
void __fastcall sub_1402CEA40(__int64 a1, __int64 a2, unsigned int n0x658F)
{
  __int64 v3; // rsi
  int v4; // ebp
  int n20_1; // r14d
  int n20; // ebx
  __int64 String1; // r15
  __int64 v8; // rdi
  __int64 v9; // rcx
  __int64 v10; // r8
  __int64 v11; // r9
  __int64 v12; // rdx
  __int64 v13; // rcx
  __int64 v14; // rcx
  int v15; // eax
  __int64 v16; // rax
  __int64 v17; // xmm0_8
  char *Format; // rax
  int v19; // [rsp+20h] [rbp-78h]
  char v20; // [rsp+48h] [rbp-50h]
  char n56; // [rsp+50h] [rbp-48h] BYREF
  int n48; // [rsp+51h] [rbp-47h]
  char v23; // [rsp+55h] [rbp-43h]
  int n15269889; // [rsp+56h] [rbp-42h]
  _BYTE v25[11]; // [rsp+5Ah] [rbp-3Eh]
  char n20_2; // [rsp+65h] [rbp-33h]
  _WORD v27[13]; // [rsp+66h] [rbp-32h]

  if ( n0x658F <= 0x658F )
  {
    v3 = n0x658F_30[n0x658F];
    if ( *(_DWORD *)(v3 + 24) == 3 )
    {
      v4 = 0;
      n20_1 = 0;
      n20 = 0;
      String1 = a2 + 4;
      do
      {
        v8 = 13LL * (unsigned int)n20;
        if ( !stricmp((const char *)String1, (const char *)(v8 + *(_QWORD *)(v3 + 4056) + 2LL)) )
        {
          Format = (char *)sub_1403BBE00(&off_14421A090, *(unsigned __int8 *)(v3 + 3776), 668);
          LOBYTE(v19) = 0;
          sub_1403EB490((int)&off_14433FE70, *(_DWORD *)v3, 1, 0, v19, 0, 0, 0, Format, v20);
          goto LABEL_12;
        }
        v12 = *(_QWORD *)(v3 + 4056);
        if ( !*(_BYTE *)(v8 + v12) && v4 != 1 )
        {
          n20_1 = n20;
          v4 = 1;
        }
        ++n20;
      }
      while ( n20 < 20 );
      if ( n20_1 != -1 )
      {
        LOBYTE(v11) = 1;
        v13 = 13LL * n20_1;
        LOBYTE(v10) = 2;
        *(_BYTE *)(v13 + v12) = 1;
        *(_BYTE *)(v13 + *(_QWORD *)(v3 + 4056) + 1) = n20_1;
        v14 = *(_QWORD *)(v3 + 4056) + v13;
        *(_QWORD *)(v14 + 2) = *(_QWORD *)String1;
        *(_DWORD *)(v14 + 9) = *(_DWORD *)(String1 + 7);
        sub_1402CED80(v14, v3, v10, v11);
        v15 = *(_DWORD *)(v3 + 149);
        *(_QWORD *)v25 = *(_QWORD *)(v3 + 142);
        *(_DWORD *)&v25[7] = v15;
        v16 = *(_QWORD *)(v3 + 4056);
        n56 = 56;
        v23 = -7;
        n15269889 = 15269889;
        v17 = *(_QWORD *)(13LL * (unsigned __int8)n20_1 + v16 + 2);
        LODWORD(v16) = *(_DWORD *)(13LL * (unsigned __int8)n20_1 + v16 + 9);
        *(_QWORD *)v27 = v17;
        *(_DWORD *)((char *)&v27[3] + 1) = v16;
        *(_QWORD *)&v27[9] = *(_QWORD *)(v3 + 16);
        n48 = 48;
        n20_2 = n20_1;
        sub_1404CA2E0(qword_144829228, &n56);
        sub_1404B48B0(0, aBlockchatGdreq);      // "[BlockChat][GDReqSaveNewBlockChat] Save New User In Block Data"
        sub_1404B48B0(
          0,
          "[BlockChat][CGBlockChatRegisterUser] User[%s] BlockIndex[%d] UserBlock[%s]",
          (const char *)(v3 + 142),
          n20_1,
          (const char *)String1);
        return;
      }
LABEL_12:
      sub_1402CED80(v9, v3, 0, 0);
    }
  }
}
