// Hidden C++ exception states: #wind=1
unsigned __int64 __fastcall sub_1404E21C0(__int64 a1)
{
  unsigned __int64 result; // rax
  __int64 v2; // rdx
  _QWORD *i_1; // r8
  int i; // [rsp+24h] [rbp-34h]
  __int64 v5; // [rsp+28h] [rbp-30h]
  unsigned __int64 j; // [rsp+30h] [rbp-28h]
  void *v7; // [rsp+38h] [rbp-20h]

  result = byte_14478EB98[0];
  if ( !byte_14478EB98[0] )
  {
    v5 = sub_1404FFDD8(0x16B0u);
    if ( v5 )
    {
      sub_1403DF210(v5 + 3468);
      sub_1403CF690((_QWORD *)(v5 + 3584), v2, i_1);
      v7 = (void *)v5;
    }
    else
    {
      v7 = nullptr;
    }
    result = (unsigned __int64)v7;
    qword_14A0FAE30 = v7;
    for ( i = 0; i < 26000; ++i )
    {
      n0x658F_30[i] = (__int64)qword_14A0FAE30;
      result = (unsigned int)(i + 1);
    }
  }
  for ( j = 0; j < 0xC7; ++j )
  {
    *(_DWORD *)(a1 + 60 * j + 1048792) = 0;
    result = j + 1;
  }
  return result;
}
