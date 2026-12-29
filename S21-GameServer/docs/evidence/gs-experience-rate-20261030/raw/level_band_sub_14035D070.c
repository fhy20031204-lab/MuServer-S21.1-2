// 0x14035d070  (shard_014.json, 一手伪码直出 2026-10-30)
__int64 __fastcall sub_14035D070(__int64 a1, __int64 a2)
{
  int v2; // r8d
  __int64 v3; // rcx
  int v4; // r9d
  int v5; // r9d
  int v6; // eax
  int v7; // eax
  int v8; // eax
  int v9; // eax

  if ( dword_1492C4768 <= 0 )
    return 100;
  v2 = 0;
  while ( 1 )
  {
    v3 = 36LL * v2;
    v4 = *(_DWORD *)((char *)&qword_1492C3950[1] + v3);
    if ( v4 == -1 || v4 <= *(__int16 *)(a2 + 184) )
    {
      v5 = *(_DWORD *)((char *)&qword_1492C3950[1] + v3 + 4);
      if ( v5 == -1 || v5 >= *(__int16 *)(a2 + 184) )
      {
        v6 = *(_DWORD *)((char *)&qword_1492C3950[3] + v3);
        if ( v6 == -1 || v6 <= *(_DWORD *)(a2 + 2320) )
        {
          v7 = *(_DWORD *)((char *)&qword_1492C3950[3] + v3 + 4);
          if ( v7 == -1 || v7 >= *(_DWORD *)(a2 + 2320) )
          {
            v8 = *(_DWORD *)((char *)&qword_1492C3950[4] + v3);
            if ( v8 == -1 || v8 <= *(_DWORD *)(a2 + 2324) )
            {
              v9 = *(_DWORD *)((char *)&qword_1492C3950[4] + v3 + 4);
              if ( v9 == -1 || v9 >= *(_DWORD *)(a2 + 2324) )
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
