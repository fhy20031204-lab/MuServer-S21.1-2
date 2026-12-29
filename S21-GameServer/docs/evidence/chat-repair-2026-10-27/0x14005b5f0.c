// Source: ida_pseudo\GameServer_pseudo\shard_003.json key 0x14005b5f0
__int64 __fastcall sub_14005B5F0(unsigned __int8 a1, __int64 Format_1)
{
  char *Format; // r8
  char v4; // [rsp+40h] [rbp-8h]

  Format = (char *)Format_1;
  if ( *(_QWORD *)(Format_1 + 24) > 0xFu )
    Format = *(char **)Format_1;
  return sub_1403EB5E0((int)&off_14433FE70, a1, 0, 0, 0, 0, 0, Format, v4);
}
