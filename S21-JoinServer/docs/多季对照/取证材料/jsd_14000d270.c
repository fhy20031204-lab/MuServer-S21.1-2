__int64 __fastcall sub_14000D270(__int64 a1, unsigned int n0x18F)
{
  __int16 v2; // bx
  __int64 result; // rax
  __int64 v6; // xmm0_8
  int v7; // eax
  __int64 v8; // rcx
  int v9; // eax
  __int64 v10; // rcx
  int v11; // eax
  __int64 v12; // [rsp+20h] [rbp-E0h] BYREF
  __int16 v13; // [rsp+28h] [rbp-D8h]
  char v14; // [rsp+2Ah] [rbp-D6h]
  __int64 v15; // [rsp+30h] [rbp-D0h]
  __int128 v16; // [rsp+38h] [rbp-C8h]
  __int128 v17; // [rsp+48h] [rbp-B8h]
  __int128 v18; // [rsp+58h] [rbp-A8h]
  __int128 v19; // [rsp+68h] [rbp-98h]
  __int128 v20; // [rsp+78h] [rbp-88h]
  _BYTE v21[26]; // [rsp+88h] [rbp-78h] BYREF
  __int16 v22; // [rsp+A2h] [rbp-5Eh]
  int v23; // [rsp+A4h] [rbp-5Ch]
  __int16 v24; // [rsp+A8h] [rbp-58h]
  char v25; // [rsp+AAh] [rbp-56h]
  int v26; // [rsp+ACh] [rbp-54h]
  __int64 v27; // [rsp+B0h] [rbp-50h]
  __int64 v28; // [rsp+B8h] [rbp-48h]
  __int64 v29; // [rsp+C0h] [rbp-40h]
  __int64 v30; // [rsp+C8h] [rbp-38h]
  __int16 n255; // [rsp+D0h] [rbp-30h]
  char v32; // [rsp+D2h] [rbp-2Eh]
  __int16 n14529; // [rsp+E0h] [rbp-20h] BYREF
  char n5; // [rsp+E2h] [rbp-1Eh]
  __int16 v35; // [rsp+E4h] [rbp-1Ch]
  _WORD v36[13]; // [rsp+E6h] [rbp-1Ah]
  __int16 v37; // [rsp+100h] [rbp+0h]
  char Destination[16]; // [rsp+102h] [rbp+2h] BYREF
  int v39; // [rsp+112h] [rbp+12h]

  v25 = 0;
  v26 = 0;
  v2 = -1;
  v12 = 0;
  v13 = 0;
  v14 = 0;
  v15 = -1;
  v22 = -1;
  memset(v21, 0, sizeof(v21));
  v24 = -1;
  v23 = -1;
  v16 = 0;
  v27 = -1;
  v17 = 0;
  v28 = -1;
  v18 = 0;
  v29 = -1;
  v19 = 0;
  v30 = 0;
  v20 = 0;
  n255 = 255;
  v32 = 0;
  result = sub_140002750(a1, (__int64)&v12, (const char *)(a1 + 6));
  if ( (_BYTE)result )
  {
    v6 = *(_QWORD *)(a1 + 6);
    v35 = *(_WORD *)(a1 + 4);
    v7 = *(_DWORD *)(a1 + 13);
    *(_QWORD *)v36 = v6;
    *(_DWORD *)((char *)&v36[3] + 1) = v7;
    *(_QWORD *)&v36[9] = *(_QWORD *)(a1 + 24);
    n14529 = 14529;
    n5 = 5;
    if ( !(unsigned __int8)sub_140016EA0(&off_14002C910, "EXEC WZ_GetAccountLevel '%s'", (const char *)(a1 + 6))
      || SQLFetch(Handle) == 100 )
    {
      SQLCloseCursor(Handle);
      SQLFreeStmt(Handle, 2u);
      v37 = 0;
    }
    else
    {
      v9 = sub_1400171B0(v8, aAccountlevel_0);  // "AccountLevel"
      if ( v9 != -1 )
        v2 = atoi(&byte_14002D552[0x2000 * (__int64)v9]);
      v37 = v2;
      v11 = sub_1400171B0(v10, aAccountexpired_0);// "AccountExpireDate"
      if ( v11 == -1 )
      {
        *(_OWORD *)Destination = 0;
        v39 = 0;
      }
      else
      {
        strncpy_s(Destination, 0x14u, &byte_14002D552[0x2000 * (__int64)v11], 0x13u);
      }
      SQLCloseCursor(Handle);
      SQLFreeStmt(Handle, 2u);
    }
    return sub_140018B50(&qword_1443155E0, n0x18F, &n14529, HIBYTE(n14529));
  }
  return result;
}
