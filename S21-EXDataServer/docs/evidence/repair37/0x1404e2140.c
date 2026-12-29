bool __fastcall sub_1404E2140(__int64 a1, int n0xC7)
{
  BOOL v3; // [rsp+4h] [rbp-14h]

  v3 = n0xC7 >= 0 && (unsigned __int64)n0xC7 < 0xC7;
  return v3 && *(_DWORD *)(a1 + 60LL * n0xC7 + 1048792) == n0xC7;
}
