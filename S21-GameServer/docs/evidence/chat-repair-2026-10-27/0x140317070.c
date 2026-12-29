// Source: ida_pseudo\GameServer_pseudo\shard_013.json key 0x140317070
__int64 __fastcall sub_140317070(__int64 a1, unsigned int *a2)
{
  __int128 *v2; // rcx
  __int64 n2; // r8
  char *v4; // rax
  __int128 v5; // xmm0
  __int128 v6; // xmm1
  __int128 v7; // xmm0
  __int128 v8; // xmm1
  __int128 v9; // xmm0
  __int128 v10; // xmm1
  __int128 v11; // xmm0
  __int128 v12; // xmm1
  __int64 v13; // rdx
  __int128 v14; // xmm1
  __int128 v15; // xmm0
  int v17; // [rsp+20h] [rbp-148h] BYREF
  char n32; // [rsp+24h] [rbp-144h]
  char v19; // [rsp+25h] [rbp-143h]
  char v20; // [rsp+26h] [rbp-142h]
  char v21; // [rsp+27h] [rbp-141h] BYREF

  v2 = (__int128 *)(a2 + 1175);
  v19 = *((_BYTE *)a2 + 5000);
  n2 = 2;
  v4 = &v21;
  v17 = -46988862;
  n32 = 32;
  v20 = 0;
  do
  {
    v4 += 128;
    v5 = *v2;
    v6 = v2[1];
    v2 += 8;
    *((_OWORD *)v4 - 8) = v5;
    v7 = *(v2 - 6);
    *((_OWORD *)v4 - 7) = v6;
    v8 = *(v2 - 5);
    *((_OWORD *)v4 - 6) = v7;
    v9 = *(v2 - 4);
    *((_OWORD *)v4 - 5) = v8;
    v10 = *(v2 - 3);
    *((_OWORD *)v4 - 4) = v9;
    v11 = *(v2 - 2);
    *((_OWORD *)v4 - 3) = v10;
    v12 = *(v2 - 1);
    *((_OWORD *)v4 - 2) = v11;
    *((_OWORD *)v4 - 1) = v12;
    --n2;
  }
  while ( n2 );
  v13 = *a2;
  v14 = v2[1];
  *(_OWORD *)v4 = *v2;
  v15 = *(__int128 *)((char *)v2 + 28);
  *((_OWORD *)v4 + 1) = v14;
  *(_OWORD *)(v4 + 28) = v15;
  return sub_14048E280(v2, v13, &v17, 307);
}
