char __fastcall sub_140001550(__int64 a1, const char *a2, __int64 a3, unsigned int n0xFF)
{
  unsigned int v8; // r9d
  __int64 v9; // r8
  int v10; // eax
  __int64 n16; // rax
  _OWORD v13[2]; // [rsp+20h] [rbp-28h]

  v13[0] = 0;
  if ( n0xFF <= 0xFF )
  {
    v8 = j_strlen(a2);
    v9 = (int)(4 * n0xFF);
    v10 = dword_1400220B0[v9 + 2];
    *(_DWORD *)(a1 + 52) = dword_1400220B0[v9];
    *(_DWORD *)(a1 + 56) = dword_1400220B0[v9 + 1];
    *(_DWORD *)(a1 + 60) = v10;
    *(_DWORD *)(a1 + 64) = dword_1400220B0[v9 + 3];
    sub_1400016E0(a1, a2, v8);
    sub_140001810(a1);
    v13[0] = *(_OWORD *)(a1 + 140);
    *(_BYTE *)(a1 + 156) = 0;
    *(_QWORD *)(a1 + 68) = 0;
    *(_DWORD *)(a1 + 52) = 1732584193;
    *(_DWORD *)(a1 + 56) = -271733879;
    *(_DWORD *)(a1 + 60) = -1732584194;
    *(_DWORD *)(a1 + 64) = 271733878;
  }
  n16 = 0;
  while ( *(_BYTE *)(n16 + a3) == *((_BYTE *)v13 + n16) )
  {
    n16 = (unsigned int)(n16 + 1);
    if ( (int)n16 >= 16 )
      return 1;
  }
  return 0;
}
