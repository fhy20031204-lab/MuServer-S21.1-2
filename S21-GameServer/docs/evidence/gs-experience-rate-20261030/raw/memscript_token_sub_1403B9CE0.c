// 0x1403b9ce0  (shard_015.json, 一手伪码直出 2026-10-30)
__int64 __fastcall sub_1403B9CE0(__int64 a1)
{
  int v1; // ebx
  __int64 v3; // rdx
  unsigned __int64 C; // rbx
  __int64 v5; // rcx
  unsigned int v6; // r8d
  __int64 v7; // rcx
  int v8; // eax
  int v9; // esi
  unsigned int v10; // eax
  __int64 v11; // rdx
  int n42; // ebx
  __int64 v13; // rax
  __int64 v14; // r9
  unsigned int v15; // ecx
  char n10; // dl
  float v17; // xmm0_4
  int i; // r9d
  __int64 v20; // rdx
  char n34; // r8
  __int64 i_1; // rax
  int j; // esi
  __int64 v24; // rdx
  int n46; // ebx
  __int64 j_1; // rax
  int v27; // ecx
  unsigned int v28; // ecx
  int pExceptionObject; // [rsp+40h] [rbp+8h] BYREF

  v1 = *(_DWORD *)(a1 + 540);
  if ( GetTickCount() - v1 > 0x3E8 )
  {
    sub_1403BA000(a1, 4);
    pExceptionObject = 1;
    throw (int *)&pExceptionObject;
  }
  *(_DWORD *)(a1 + 280) = 0;
  j_memset((void *)(a1 + 284), 0, 0x100u);
  do
  {
    do
    {
LABEL_3:
      v3 = *(unsigned int *)(a1 + 276);
      if ( (unsigned int)v3 < *(_DWORD *)(a1 + 16) )
      {
        C = (unsigned int)*(char *)(v3 + *(_QWORD *)(a1 + 8));
        *(_DWORD *)(a1 + 276) = v3 + 1;
        if ( (_BYTE)C != 0xFF )
          continue;
      }
      return 2;
    }
    while ( isspace(C) );
    if ( (_BYTE)C == 47 )
    {
      v5 = *(unsigned int *)(a1 + 276);
      v6 = *(_DWORD *)(a1 + 16);
      if ( (unsigned int)v5 < v6 )
      {
        v14 = *(_QWORD *)(a1 + 8);
        C = *(unsigned __int8 *)(v5 + v14);
        v15 = v5 + 1;
        *(_DWORD *)(a1 + 276) = v15;
        if ( (_BYTE)C == 47 )
        {
          while ( v15 < v6 )
          {
            n10 = *(_BYTE *)(v15++ + v14);
            *(_DWORD *)(a1 + 276) = v15;
            if ( n10 == -1 )
              break;
            if ( n10 == 10 )
              goto LABEL_3;
          }
          return 2;
        }
      }
      else
      {
        LOBYTE(C) = -1;
      }
      if ( (_BYTE)C == 0xFF )
        return 2;
    }
  }
  while ( (_BYTE)C == 10 );
  if ( (unsigned __int8)C <= 0x39u && (v7 = 0x3FF640000000000LL, _bittest64(&v7, C)) )
  {
    v8 = *(_DWORD *)(a1 + 276);
    v9 = 0;
    if ( v8 )
    {
      v10 = v8 - 1;
      *(_DWORD *)(a1 + 276) = v10;
      *(_BYTE *)(v10 + *(_QWORD *)(a1 + 8)) = C;
    }
    while ( 1 )
    {
      v11 = *(unsigned int *)(a1 + 276);
      if ( (unsigned int)v11 >= *(_DWORD *)(a1 + 16) )
        break;
      n42 = *(char *)(v11 + *(_QWORD *)(a1 + 8));
      *(_DWORD *)(a1 + 276) = v11 + 1;
      if ( (_BYTE)n42 == 0xFF || (unsigned __int8)(n42 - 45) > 1u && (_BYTE)n42 != 42 && !isdigit(n42) )
        break;
      v13 = v9++;
      *(_BYTE *)(v13 + a1 + 284) = n42;
    }
    if ( *(_BYTE *)(a1 + 284) != 42 || *(_BYTE *)(a1 + 285) )
      v17 = atof((const char *)(a1 + 284));
    else
      v17 = *(float *)&dword_14083FA28;
    *(float *)(a1 + 280) = v17;
    *(_BYTE *)(v9 + a1 + 284) = 0;
    return 0;
  }
  else if ( (_BYTE)C == 34 )
  {
    for ( i = 0; ; ++i )
    {
      v20 = *(unsigned int *)(a1 + 276);
      if ( (unsigned int)v20 >= *(_DWORD *)(a1 + 16) )
        break;
      n34 = *(_BYTE *)(v20 + *(_QWORD *)(a1 + 8));
      LODWORD(v20) = v20 + 1;
      *(_DWORD *)(a1 + 276) = v20;
      if ( n34 == -1 )
        break;
      if ( n34 == 34 )
        goto LABEL_39;
      i_1 = i;
      *(_BYTE *)(i_1 + a1 + 284) = n34;
    }
    if ( (_DWORD)v20 )
    {
      *(_DWORD *)(a1 + 276) = v20 - 1;
      *(_BYTE *)((unsigned int)(v20 - 1) + *(_QWORD *)(a1 + 8)) = -1;
    }
LABEL_39:
    *(_BYTE *)(i + a1 + 284) = 0;
    return 1;
  }
  else if ( isalpha((char)C) )
  {
    *(_BYTE *)(a1 + 284) = C;
    for ( j = 1; ; ++j )
    {
      v24 = *(unsigned int *)(a1 + 276);
      if ( (unsigned int)v24 >= *(_DWORD *)(a1 + 16) )
        break;
      n46 = *(char *)(v24 + *(_QWORD *)(a1 + 8));
      *(_DWORD *)(a1 + 276) = v24 + 1;
      if ( (_BYTE)n46 == 0xFF || (_BYTE)n46 != 46 && (_BYTE)n46 != 95 && !isalnum(n46) )
        goto LABEL_50;
      j_1 = j;
      *(_BYTE *)(j_1 + a1 + 284) = n46;
    }
    LOBYTE(n46) = -1;
LABEL_50:
    v27 = *(_DWORD *)(a1 + 276);
    if ( v27 )
    {
      v28 = v27 - 1;
      *(_DWORD *)(a1 + 276) = v28;
      *(_BYTE *)(v28 + *(_QWORD *)(a1 + 8)) = n46;
    }
    *(_BYTE *)(j + a1 + 284) = 0;
    return 1;
  }
  else
  {
    return 3;
  }
}
