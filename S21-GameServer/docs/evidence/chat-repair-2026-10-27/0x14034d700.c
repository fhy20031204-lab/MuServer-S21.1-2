// Source: ida_pseudo\GameServer_pseudo\shard_014.json key 0x14034d700
__int64 __fastcall sub_14034D700(__int16 a1, char a2, __int64 a3, __int128 *a4, char a5)
{
  __int128 v5; // xmm0
  int v6; // eax
  __int128 v7; // xmm1
  __int128 v8; // xmm0
  __int128 v9; // xmm1
  char n56; // [rsp+20h] [rbp-88h] BYREF
  int n120; // [rsp+21h] [rbp-87h]
  char v13; // [rsp+25h] [rbp-83h]
  int n0x200000; // [rsp+26h] [rbp-82h]
  __int16 v15; // [rsp+2Ah] [rbp-7Eh]
  __int16 n0x12B; // [rsp+2Ch] [rbp-7Ch]
  __int128 v17; // [rsp+2Eh] [rbp-7Ah]
  __int128 v18; // [rsp+3Eh] [rbp-6Ah]
  char v19; // [rsp+4Eh] [rbp-5Ah]
  char v20; // [rsp+4Fh] [rbp-59h]
  _BYTE v21[11]; // [rsp+50h] [rbp-58h]
  __int128 v22; // [rsp+5Bh] [rbp-4Dh]
  __int128 v23; // [rsp+6Bh] [rbp-3Dh]
  _OWORD v24[2]; // [rsp+7Bh] [rbp-2Dh]

  v17 = *(_OWORD *)xmmword_1444D4240;
  n0x12B = ::n0x12B;
  *(_QWORD *)v21 = *(_QWORD *)a3;
  v5 = *a4;
  v20 = a5;
  v6 = *(_DWORD *)(a3 + 7);
  v18 = xmmword_1444D4250;
  v15 = a1;
  v7 = a4[1];
  v22 = v5;
  v19 = a2;
  v8 = a4[2];
  n56 = 56;
  v23 = v7;
  v13 = -7;
  v9 = *(__int128 *)((char *)a4 + 44);
  n0x200000 = 0x200000;
  v24[0] = v8;
  n120 = 120;
  *(_OWORD *)((char *)v24 + 12) = v9;
  *(_DWORD *)&v21[7] = v6;
  return sub_1404CA2E0(qword_144829228, &n56);
}
