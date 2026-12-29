// R167: sub_1404AF330 = gObjSearchDuplicateItem (0x22 reject gate at 0x140396570)
// Hidden C++ exception states: #wind=1
__int64 __fastcall sub_1404AF330(__int64 a1)
{
  _QWORD *v2; // rax
  int i; // ebx
  __int64 v4; // rdx
  int j; // ebx
  __int64 v6; // rdx
  int k; // ebx
  __int64 v8; // rdx
  __int64 n4; // r14
  __int64 v10; // r15
  int n150; // ebp
  int v12; // edi
  unsigned __int8 *v13; // rbx
  __int64 v14; // rax
  __int64 v15; // rdi
  __int64 v16; // r14
  __int64 v17; // rcx
  __int64 v18; // rbp
  int v19; // eax
  __int64 v20; // rbx
  __int64 v21; // rdx
  __int64 v22; // rdi
  __int64 v23; // rbx
  __int64 v24; // rdx
  unsigned int v25; // ebx
  __int64 v26; // rdx
  unsigned int v27; // ebx
  __int64 v28; // rdx
  unsigned __int8 v29; // bl
  void *v31[9]; // [rsp+20h] [rbp-48h] BYREF

  v2 = (_QWORD *)sub_1404FFDD8(0x30u);
  *((_WORD *)v2 + 12) = 257;
  v31[0] = v2;
  v2[1] = v2;
  *v2 = v2;
  v2[2] = v2;
  v31[1] = nullptr;
  for ( i = 0; i < 239; ++i )
  {
    v4 = *(_QWORD *)(a1 + 1176) + 312LL * (unsigned int)i;
    if ( *(_WORD *)(v4 + 6) <= 0x2BFFu && !sub_1404AF180((unsigned int *)a1, (_DWORD *)v4, v31) )
      goto LABEL_67;
  }
  for ( j = 0; j < 32; ++j )
  {
    v6 = *(_QWORD *)(a1 + 1288) + 312LL * (unsigned int)j;
    if ( *(_WORD *)(v6 + 6) <= 0x2BFFu && !sub_1404AF180((unsigned int *)a1, (_DWORD *)v6, v31) )
      goto LABEL_67;
  }
  for ( k = 0; k < 103; ++k )
  {
    v8 = *(_QWORD *)(a1 + 1320) + 312LL * (unsigned int)k;
    if ( *(_WORD *)(v8 + 6) <= 0x2BFFu && !sub_1404AF180((unsigned int *)a1, (_DWORD *)v8, v31) )
      goto LABEL_67;
  }
  n4 = 0;
  while ( 1 )
  {
    v10 = a1 + 8 * n4;
    if ( !*(_QWORD *)(v10 + 3920) )
      goto LABEL_32;
    if ( (unsigned __int8)(n4 + 1) == 1 || (unsigned __int8)(n4 + 1) == 2 || (unsigned __int8)(n4 + 1) == 3 )
      break;
    if ( (unsigned __int8)(n4 + 1) == 4 )
    {
      n150 = 150;
      goto LABEL_22;
    }
    sub_1404B48B0(1, "[GetGremoryCaseTypeRange] Unk;%d", (unsigned __int8)(n4 + 1));
LABEL_32:
    n4 = (unsigned int)(n4 + 1);
    if ( (int)n4 >= 4 )
    {
      v14 = *(_QWORD *)(a1 + 5192);
      if ( v14 && *(_BYTE *)(v14 + 1) == 1 )
      {
        v15 = 0;
        v16 = v14 + 12;
        while ( 1 )
        {
          v17 = v16 + 1584 * v15;
          if ( *(_BYTE *)v17 )
          {
            v18 = v17 + 8;
            v19 = *(_WORD *)(v17 + 14) <= 0x2BFFu;
            if ( *(_WORD *)(v17 + 326) <= 0x2BFFu )
              ++v19;
            if ( *(_WORD *)(v17 + 638) <= 0x2BFFu )
              ++v19;
            if ( *(_WORD *)(v17 + 950) <= 0x2BFFu )
              ++v19;
            if ( *(_WORD *)(v17 + 1262) <= 0x2BFFu )
              ++v19;
            if ( v19 >= 1 )
              break;
          }
LABEL_50:
          if ( (unsigned __int64)++v15 >= 0x14 )
            goto LABEL_51;
        }
        v20 = 0;
        while ( 1 )
        {
          v21 = v18 + 312 * v20;
          if ( *(_WORD *)(v21 + 6) <= 0x2BFFu && !sub_1404AF180((unsigned int *)a1, (_DWORD *)v21, v31) )
            break;
          if ( (unsigned __int64)++v20 >= 5 )
            goto LABEL_50;
        }
      }
      else
      {
LABEL_51:
        v22 = *(_QWORD *)(a1 + 3968);
        if ( v22 && *(_BYTE *)(a1 + 3976) == 1 )
        {
          v23 = 0;
          while ( 1 )
          {
            v24 = v22 + 336 * v23 + 16;
            if ( *(_WORD *)(v24 + 6) <= 0x2BFFu && !sub_1404AF180((unsigned int *)a1, (_DWORD *)v24, v31) )
              break;
            if ( (unsigned __int64)++v23 >= 5 )
              goto LABEL_57;
          }
        }
        else
        {
LABEL_57:
          v25 = 0;
          while ( 1 )
          {
            v26 = *(_QWORD *)(a1 + 1192) + 312LL * v25;
            if ( *(_WORD *)(v26 + 6) <= 0x2BFFu && !sub_1404AF180((unsigned int *)a1, (_DWORD *)v26, v31) )
              break;
            if ( (int)++v25 >= 32 )
            {
              v27 = 0;
              while ( 1 )
              {
                v28 = *(_QWORD *)(a1 + 1248) + 312LL * v27;
                if ( *(_WORD *)(v28 + 6) <= 0x2BFFu && !sub_1404AF180((unsigned int *)a1, (_DWORD *)v28, v31) )
                  goto LABEL_67;
                if ( (int)++v27 >= 32 )
                {
                  v29 = 1;
                  goto LABEL_66;
                }
              }
            }
          }
        }
      }
      goto LABEL_67;
    }
  }
  n150 = 50;
LABEL_22:
  v12 = 0;
  while ( 1 )
  {
    v13 = (unsigned __int8 *)(*(_QWORD *)(v10 + 3920) + 352LL * v12);
    if ( v13
      && (*v13 == 1 || *v13 == 2 || (unsigned int)*v13 - 3 <= 1)
      && v13[328]
      && time64(nullptr) > *((_QWORD *)v13 + 43)
      && *((_WORD *)v13 + 7) <= 0x2BFFu
      && !sub_1404AF180((unsigned int *)a1, (_DWORD *)v13 + 2, v31) )
    {
      break;
    }
    if ( ++v12 >= n150 )
      goto LABEL_32;
  }
LABEL_67:
  v29 = 0;
LABEL_66:
  sub_1400296C0(v31);
  return v29;
}
