// 0x14035d130  (shard_014.json, 一手伪码直出 2026-10-30)
__int64 __fastcall sub_14035D130(unsigned __int64 n0xF5, _DWORD *a2)
{
  int v2; // r8d
  __int64 v3; // rax
  int v4; // ecx
  int v5; // ecx
  int v6; // ecx
  int v7; // ecx
  int v8; // ecx
  int v9; // ecx

  if ( dword_1492C4768 <= 0 )
    return 100;
  v2 = 0;
  while ( 1 )
  {
    v3 = 36LL * v2;
    v4 = *(_DWORD *)((char *)&qword_1492C3950[2] + v3);
    if ( v4 == -1 || v4 <= a2[481] )
    {
      v5 = *(_DWORD *)((char *)&qword_1492C3950[2] + v3 + 4);
      if ( v5 == -1 || v5 >= a2[481] )
      {
        v6 = *(_DWORD *)((char *)&qword_1492C3950[3] + v3);
        if ( v6 == -1 || v6 <= a2[580] )
        {
          v7 = *(_DWORD *)((char *)&qword_1492C3950[3] + v3 + 4);
          if ( v7 == -1 || v7 >= a2[580] )
          {
            v8 = *(_DWORD *)((char *)&qword_1492C3950[4] + v3);
            if ( v8 == -1 || v8 <= a2[581] )
            {
              v9 = *(_DWORD *)((char *)&qword_1492C3950[4] + v3 + 4);
              if ( v9 == -1 || v9 >= a2[581] )
                break;
            }
          }
        }
      }
    }
    if ( ++v2 >= dword_1492C4768 )
      return 100;
  }
  return *(unsigned int *)((char *)&qword_1492C3950[5] + v3);
}
