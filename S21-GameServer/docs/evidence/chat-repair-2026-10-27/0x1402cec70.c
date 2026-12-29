// Source: ida_pseudo\GameServer_pseudo\shard_013.json key 0x1402cec70
__int64 __fastcall sub_1402CEC70(__int64 a1, __int64 a2, unsigned int n0x658F)
{
  __int64 n0x658F_1; // rax
  __int64 v5; // rdi
  unsigned __int8 n0x14; // cl
  int v7; // eax
  __int64 v8; // rax
  __int64 v9; // rcx
  __int64 v10; // rax
  __int64 v11; // r9
  char n56; // [rsp+30h] [rbp-28h] BYREF
  int n32; // [rsp+31h] [rbp-27h]
  char v14; // [rsp+35h] [rbp-23h]
  int n15269890; // [rsp+36h] [rbp-22h]
  _BYTE v16[11]; // [rsp+3Ah] [rbp-1Eh]
  unsigned __int8 n0x14_1; // [rsp+45h] [rbp-13h]
  __int64 v18; // [rsp+48h] [rbp-10h]

  if ( n0x658F <= 0x658F )
  {
    n0x658F_1 = (int)n0x658F;
    v5 = n0x658F_30[n0x658F];
    if ( *(_DWORD *)(v5 + 24) == 3 )
    {
      n0x14 = *(_BYTE *)(a2 + 4);
      if ( n0x14 < 0x14u )
      {
        v7 = *(_DWORD *)(v5 + 149);
        *(_QWORD *)v16 = *(_QWORD *)(v5 + 142);
        *(_DWORD *)&v16[7] = v7;
        v8 = *(_QWORD *)(v5 + 16);
        n0x14_1 = n0x14;
        v18 = v8;
        n56 = 56;
        v14 = -7;
        n15269890 = 15269890;
        n32 = 32;
        sub_1404CA2E0(qword_144829228, &n56);
        sub_1404B48B0(0, aBlockchatGdreq_0);    // "[BlockChat][GDReqBlockChatDeleteUser] Save New User In Block Data"
        v9 = 13LL * *(unsigned __int8 *)(a2 + 4);
        v10 = *(_QWORD *)(v5 + 4056);
        LOBYTE(v11) = 1;
        *(_WORD *)(v9 + v10) = 0;
        *(_QWORD *)(v9 + v10 + 2) = 0;
        *(_WORD *)(v9 + v10 + 10) = 0;
        *(_BYTE *)(v9 + v10 + 12) = 0;
        sub_1402CED80(v9, v5, 1, v11);
        return sub_1404B48B0(
                 0,
                 "[BlockChat][CGBlockChatDeleteUser] User[%s] BlockIndex[%d] UserBlock[%s]",
                 (const char *)(v5 + 142),
                 *(unsigned __int8 *)(a2 + 4),
                 (const char *)(a2 + 5));
      }
    }
  }
  return n0x658F_1;
}
