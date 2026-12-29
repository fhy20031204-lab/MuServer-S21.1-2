// Source: ida_pseudo\GameServer_pseudo\shard_011.json key 0x140267890
__int64 __fastcall sub_140267890(__int64 a1, __int64 a2)
{
  __int64 n0x658F; // rax
  __int64 v4; // rbx
  int v5; // eax
  __int64 v6; // xmm0_8
  int v7; // eax
  int v8; // ecx
  __int64 v9; // rdx
  __int64 result; // rax
  int v11; // ecx
  int v12; // ecx
  int v13; // eax
  int n396635329; // [rsp+20h] [rbp-48h] BYREF
  _BYTE v15[11]; // [rsp+24h] [rbp-44h]
  _BYTE v16[11]; // [rsp+2Fh] [rbp-39h]
  int v17; // [rsp+3Ch] [rbp-2Ch]
  int v18; // [rsp+40h] [rbp-28h]
  char v19; // [rsp+44h] [rbp-24h]
  char v20; // [rsp+45h] [rbp-23h]
  int v21; // [rsp+48h] [rbp-20h]

  n0x658F = *(int *)(a2 + 28);
  if ( (unsigned int)n0x658F > 0x658F )
    return sub_1404B48B0(
             1,
             "error-L2 : Index %s %d",
             aDGithubMuonlin_172,               // "D:\\GitHub\\MuOnline-MultiVersion\\SourceCode\\eMU\\GameServer\\GameServer\\PartyMatching.cpp"
             1890);
  v4 = qword_14A0FAE38[n0x658F];
  if ( *(_DWORD *)(v4 + 24) != 3 )
    return sub_1404B48B0(
             1,
             "error-L2 : Index %s %d",
             aDGithubMuonlin_172,
             1890);
  v5 = *(_DWORD *)(a2 + 11);
  *(_QWORD *)v15 = *(_QWORD *)(a2 + 4);
  v6 = *(_QWORD *)(a2 + 15);
  *(_DWORD *)&v15[7] = v5;
  v7 = *(_DWORD *)(a2 + 22);
  *(_QWORD *)v16 = v6;
  *(_DWORD *)&v16[7] = v7;
  n396635329 = 396635329;
  v17 = *(_DWORD *)v4;
  v18 = *(_DWORD *)(v4 + 72);
  v19 = 0;
  v8 = *(unsigned __int16 *)(v4 + 358);
  if ( (unsigned __int16)(v8 - 40) <= 0x39u && (v9 = 0x207FC001F0027E1LL, _bittest64(&v9, (unsigned int)(v8 - 40)))
    || (unsigned __int16)(v8 - 18) <= 5u
    || (unsigned __int16)(v8 - 7000) <= 0xF9Fu
    || (unsigned __int16)(v8 - 5000) <= 0x3E7u
    || (unsigned __int16)(v8 - 6000) <= 0x3E7u )
  {
LABEL_23:
    v19 = 1;
LABEL_24:
    v20 = (*(_BYTE *)(v4 + 1077) >> 4)
        | (16 * ((*(_BYTE *)(v4 + 1077) & 8) != 0))
        | (32 * ((*(_BYTE *)(v4 + 1077) & 4) != 0))
        | (32 * ((4 * *(_BYTE *)(v4 + 1077)) | *(_BYTE *)(v4 + 1077) & 2));
    v21 = *(_DWORD *)(v4 + 1924) + *(__int16 *)(v4 + 184);
    return sub_1404DF4C0(&unk_1493C47F0, &n396635329, BYTE1(n396635329));
  }
  if ( !dword_1444D4A10 || (result = *(unsigned __int8 *)(a2 + 32), *(_DWORD *)(v4 + 2376) == (_DWORD)result) )
  {
    if ( (dword_1444D44BC != 1 || *(int *)(v4 + 344) <= 3)
      && (*(_BYTE *)(v4 + 1368) & 1) != 0
      && !(unsigned __int8)sub_1404E6E90(&unk_14478EC40, *(unsigned int *)(v4 + 692))
      && *(_DWORD *)(v4 + 2140) != 1 )
    {
      v11 = *(_DWORD *)(a2 + 36);
      if ( v11 == -1 )
        goto LABEL_22;
      v12 = v11 - *(__int16 *)(v4 + 184) - *(_DWORD *)(v4 + 1924);
      v13 = -v12;
      if ( v12 > 0 )
        v13 = v12;
      if ( v13 <= dword_1444D4B94 )
      {
LABEL_22:
        if ( ((*(_WORD *)(v4 + 358) - 92) & 0xFFFB) != 0 || !dword_1444D42BC || (unsigned __int8)byte_148AA2A48 > 1u )
          goto LABEL_24;
      }
    }
    goto LABEL_23;
  }
  return result;
}
