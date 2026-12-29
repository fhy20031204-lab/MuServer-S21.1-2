// 0x14035ccb0  (shard_014.json, 一手伪码直出 2026-10-30)
__int64 __fastcall sub_14035CCB0(__int64 a1, const char *a2)
{
  __int64 v3; // rax
  __int64 v4; // rbx
  unsigned __int64 n0x64; // rdx
  __int64 v6; // rcx
  __int64 v7; // rax
  __int64 n4; // rcx
  char v9; // al
  int v11; // edx
  __int64 v12; // rcx
  const char *v13; // rax
  const char *v14; // rax
  __int128 v15; // [rsp+20h] [rbp-38h]
  __int128 v16; // [rsp+30h] [rbp-28h]
  __int64 v17; // [rsp+60h] [rbp+8h]

  v17 = sub_1404FFDD8(0x320u);
  v3 = sub_1403B9AF0(v17);
  v4 = v3;
  if ( !v3 )
  {
    sub_1404B4820("[%s] Could not alloc memory for MemScript", a2);
    __debugbreak();
  }
  if ( !(unsigned __int8)sub_1403B9BB0(v3, a2) )
  {
    v13 = (const char *)sub_1403BA090(v4);
    sub_1404B4820(v13);
    JUMPOUT(0x14035D066LL);
  }
  n0x64 = 0;
  v6 = 0;
  do
  {
    v7 = 9 * n0x64;
    *(__int64 *)((char *)&qword_1492C3950[1] + 4 * v7) = -1;
    *(__int64 *)((char *)&qword_1492C3950[2] + 4 * v7) = -1;
    *(__int64 *)((char *)&qword_1492C3950[3] + 4 * v7) = -1;
    *(__int64 *)((char *)&qword_1492C3950[4] + 4 * v7) = -1;
    *((_DWORD *)&qword_1492C3950[5] + v7) = -1;
    *(__int64 *)((char *)&qword_1492C3950[v6 + 5] + 4) = -1;
    *(__int64 *)((char *)&qword_1492C3950[v6 + 6] + 4) = -1;
    *(__int64 *)((char *)&qword_1492C3950[v6 + 7] + 4) = -1;
    *(__int64 *)((char *)&qword_1492C3950[v6 + 8] + 4) = -1;
    *(__int64 *)((char *)&qword_1492C3950[v6 + 9] + 4) = -1;
    *(__int64 *)((char *)&qword_1492C3950[v6 + 10] + 4) = -1;
    *(__int64 *)((char *)&qword_1492C3950[v6 + 11] + 4) = -1;
    *(__int64 *)((char *)&qword_1492C3950[v6 + 12] + 4) = -1;
    *(__int64 *)((char *)&qword_1492C3950[v6 + 13] + 4) = -1;
    *(__int64 *)((char *)&qword_1492C3950[v6 + 14] + 4) = -1;
    *(__int64 *)((char *)&qword_1492C3950[v6 + 15] + 4) = -1;
    *(__int64 *)((char *)&qword_1492C3950[v6 + 16] + 4) = -1;
    *(__int64 *)((char *)&qword_1492C3950[v6 + 17] + 4) = -1;
    *(__int64 *)((char *)&qword_1492C3950[v6 + 18] + 4) = -1;
    *(__int64 *)((char *)&qword_1492C3950[v6 + 19] + 4) = -1;
    *(__int64 *)((char *)&qword_1492C3950[v6 + 20] + 4) = -1;
    *(__int64 *)((char *)&qword_1492C3950[v6 + 21] + 4) = -1;
    *(__int64 *)((char *)&qword_1492C3950[v6 + 22] + 4) = -1;
    *(__int64 *)((char *)&qword_1492C3950[v6 + 23] + 4) = -1;
    *(__int64 *)((char *)&qword_1492C3950[v6 + 24] + 4) = -1;
    *(__int64 *)((char *)&qword_1492C3950[v6 + 25] + 4) = -1;
    *(__int64 *)((char *)&qword_1492C3950[v6 + 26] + 4) = -1;
    *(__int64 *)((char *)&qword_1492C3950[v6 + 27] + 4) = -1;
    *(__int64 *)((char *)&qword_1492C3950[v6 + 28] + 4) = -1;
    *(__int64 *)((char *)&qword_1492C3950[v6 + 29] + 4) = -1;
    *(__int64 *)((char *)&qword_1492C3950[v6 + 30] + 4) = -1;
    *(__int64 *)((char *)&qword_1492C3950[v6 + 31] + 4) = -1;
    *(__int64 *)((char *)&qword_1492C3950[v6 + 32] + 4) = -1;
    *(__int64 *)((char *)&qword_1492C3950[v6 + 33] + 4) = -1;
    *(__int64 *)((char *)&qword_1492C3950[v6 + 34] + 4) = -1;
    *(__int64 *)((char *)&qword_1492C3950[v6 + 35] + 4) = -1;
    *(__int64 *)((char *)&qword_1492C3950[v6 + 36] + 4) = -1;
    *(__int64 *)((char *)&qword_1492C3950[v6 + 37] + 4) = -1;
    *(__int64 *)((char *)&qword_1492C3950[v6 + 38] + 4) = -1;
    *(__int64 *)((char *)&qword_1492C3950[v6 + 39] + 4) = -1;
    *(__int64 *)((char *)&qword_1492C3950[v6 + 40] + 4) = -1;
    *(__int64 *)((char *)&qword_1492C3950[v6 + 41] + 4) = -1;
    *(__int64 *)((char *)&qword_1492C3950[v6 + 42] + 4) = -1;
    *(__int64 *)((char *)&qword_1492C3950[v6 + 43] + 4) = -1;
    *(__int64 *)((char *)&qword_1492C3950[v6 + 44] + 4) = -1;
    HIDWORD(qword_1492C3950[v6 + 45]) = -1;
    n0x64 += 10LL;
    v6 += 45;
  }
  while ( n0x64 < 0x64 );
  dword_1492C4768 = 0;
  try
  {
    while ( (unsigned int)sub_1403B9CE0(v4) != 2 )
    {
      n4 = 0;
      while ( 1 )
      {
        v9 = aEnd_66[n4++];                     // "end"
        if ( v9 != *(_BYTE *)(v4 + n4 + 283) )
          break;
        if ( n4 == 4 )
          return (**(__int64 (__fastcall ***)(__int64, __int64))v4)(v4, 1);
      }
      LODWORD(v15) = (int)*(float *)(v4 + 280);
      sub_1403B9CE0(v4);
      DWORD1(v15) = (int)*(float *)(v4 + 280);
      sub_1403B9CE0(v4);
      DWORD2(v15) = (int)*(float *)(v4 + 280);
      sub_1403B9CE0(v4);
      HIDWORD(v15) = (int)*(float *)(v4 + 280);
      sub_1403B9CE0(v4);
      LODWORD(v16) = (int)*(float *)(v4 + 280);
      sub_1403B9CE0(v4);
      DWORD1(v16) = (int)*(float *)(v4 + 280);
      sub_1403B9CE0(v4);
      DWORD2(v16) = (int)*(float *)(v4 + 280);
      sub_1403B9CE0(v4);
      HIDWORD(v16) = (int)*(float *)(v4 + 280);
      sub_1403B9CE0(v4);
      v11 = (int)*(float *)(v4 + 280);
      v12 = 9LL * dword_1492C4768;
      *(_OWORD *)((char *)&qword_1492C3950[1] + 4 * v12) = v15;
      *(_OWORD *)((char *)&qword_1492C3950[3] + 4 * v12) = v16;
      *((_DWORD *)&qword_1492C3950[5] + v12) = v11;
      ++dword_1492C4768;
    }
  }
  catch ( ... )
  {
    v14 = (const char *)sub_1403BA090(v4);
    sub_1404B4820(v14);
    JUMPOUT(0x140509ECFLL);
  }
  return (**(__int64 (__fastcall ***)(__int64, __int64))v4)(v4, 1);
}
