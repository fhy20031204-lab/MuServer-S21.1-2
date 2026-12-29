// Source: ida_pseudo\GameServer_pseudo\shard_003.json key 0x14005b5a0
__int64 __fastcall sub_14005B5A0(int a1, unsigned __int8 a2, __int64 Format_1)
{
  char *Format; // r9
  int v5; // [rsp+20h] [rbp-38h]
  char v6; // [rsp+48h] [rbp-10h]

  Format = (char *)Format_1;
  if ( *(_QWORD *)(Format_1 + 24) > 0xFu )
    Format = *(char **)Format_1;
  LOBYTE(v5) = 0;
  return sub_1403EB490((int)&off_14433FE70, a1, a2, 0, v5, 0, 0, 0, Format, v6);
}
