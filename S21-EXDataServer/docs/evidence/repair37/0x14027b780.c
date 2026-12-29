// Hidden C++ exception states: #wind=9
void __fastcall sub_14027B780(__int64 a1, __int64 a2)
{
  char *v3; // r12
  char *v4; // rcx
  __int64 n20; // r15
  __int64 n20_1; // rdx
  __m128i si128; // xmm6
  int i; // r9d
  __int64 v9; // r8
  __int64 n0x13; // rax
  __int64 v11; // rcx
  char *v12; // rdx
  _OWORD *v13; // rax
  __int64 n3; // rcx
  __int64 v15; // rcx
  const char *v16; // rdi
  size_t Size_1; // rax
  __int64 i_2; // rbx
  __int64 i_1; // r14
  unsigned __int64 n0xF; // rax
  size_t Size_2; // rsi
  void **Buf2_2; // r8
  _QWORD *Buf1; // rcx
  void **Buf2_1; // rdx
  size_t Size_4; // rdi
  size_t Size_3; // r8
  int v27; // eax
  char v28; // al
  _QWORD *Buf2_4; // rdx
  size_t Size_6; // rbx
  void **Buf2_3; // rcx
  size_t Size_5; // r8
  int v33; // eax
  char v34; // al
  _BYTE *Src_1; // rcx
  size_t Size_7; // rax
  size_t Size_8; // rax
  size_t Size_9; // rax
  size_t Size_10; // rax
  void *Buf2[2]; // [rsp+30h] [rbp-D0h] BYREF
  size_t Size; // [rsp+40h] [rbp-C0h]
  unsigned __int64 n0xF_1; // [rsp+48h] [rbp-B8h]
  char v43[8]; // [rsp+50h] [rbp-B0h] BYREF
  __int128 v44; // [rsp+58h] [rbp-A8h] BYREF
  __int64 v45; // [rsp+68h] [rbp-98h]
  __int64 n15; // [rsp+70h] [rbp-90h]
  __int128 v47; // [rsp+78h] [rbp-88h] BYREF
  __int64 v48; // [rsp+88h] [rbp-78h]
  __int64 n15_1; // [rsp+90h] [rbp-70h]
  char v50; // [rsp+98h] [rbp-68h]
  _BYTE Src[16000]; // [rsp+A0h] [rbp-60h] BYREF
  char v52; // [rsp+3F20h] [rbp+3E20h]
  char *v53[4]; // [rsp+3F30h] [rbp+3E30h] BYREF
  char v54; // [rsp+3F50h] [rbp+3E50h] BYREF
  char *v55[4]; // [rsp+3F58h] [rbp+3E58h] BYREF
  char *v56[4]; // [rsp+3F78h] [rbp+3E78h] BYREF
  char v57; // [rsp+3F98h] [rbp+3E98h]
  _BYTE v58[16016]; // [rsp+3FA0h] [rbp+3EA0h] BYREF

  v3 = (char *)sub_1404FFF4C(0x3E80u);
  v4 = v3;
  n20 = 20;
  n20_1 = 20;
  si128 = _mm_load_si128(xmmword_14083FD90);
  do
  {
    *(_DWORD *)v4 = -1;
    *(__m128i *)(v4 + 4) = si128;
    *(__m128i *)(v4 + 20) = si128;
    *(__m128i *)(v4 + 36) = si128;
    *(__m128i *)(v4 + 52) = si128;
    *(__m128i *)(v4 + 68) = si128;
    *(__m128i *)(v4 + 84) = si128;
    *(__m128i *)(v4 + 100) = si128;
    *(__m128i *)(v4 + 113) = si128;
    *(_QWORD *)(v4 + 132) = 0;
    *((_DWORD *)v4 + 35) = 0;
    v4 += 800;
    --n20_1;
  }
  while ( n20_1 );
  if ( *(_BYTE *)(a2 + 5) == 1 )
  {
    for ( i = 0; i < *(_DWORD *)(a2 + 64); ++i )
    {
      v9 = a2 + 800LL * i;
      n0x13 = *(int *)(v9 + 68);
      if ( (unsigned int)n0x13 <= 0x13 )
      {
        v11 = 800 * n0x13;
        *(_OWORD *)&v3[v11] = *(_OWORD *)(v9 + 68);
        *(_OWORD *)&v3[v11 + 16] = *(_OWORD *)(v9 + 84);
        *(_OWORD *)&v3[v11 + 32] = *(_OWORD *)(v9 + 100);
        *(_OWORD *)&v3[v11 + 48] = *(_OWORD *)(v9 + 116);
        *(_OWORD *)&v3[v11 + 64] = *(_OWORD *)(v9 + 132);
        *(_OWORD *)&v3[v11 + 80] = *(_OWORD *)(v9 + 148);
        *(_OWORD *)&v3[v11 + 96] = *(_OWORD *)(v9 + 164);
        *(_OWORD *)&v3[v11 + 112] = *(_OWORD *)(v9 + 180);
        *(_OWORD *)&v3[v11 + 128] = *(_OWORD *)(v9 + 196);
        v12 = &v3[800 * *(int *)(v9 + 68) + 144];
        v13 = (_OWORD *)(v9 + 212);
        n3 = 3;
        do
        {
          *(_OWORD *)v12 = *v13;
          *((_OWORD *)v12 + 1) = v13[1];
          *((_OWORD *)v12 + 2) = v13[2];
          *((_OWORD *)v12 + 3) = v13[3];
          *((_OWORD *)v12 + 4) = v13[4];
          *((_OWORD *)v12 + 5) = v13[5];
          *((_OWORD *)v12 + 6) = v13[6];
          *((_OWORD *)v12 + 7) = v13[7];
          v12 += 128;
          v13 += 8;
          --n3;
        }
        while ( n3 );
        *(_OWORD *)v12 = *v13;
        *((_OWORD *)v12 + 1) = v13[1];
        *((_OWORD *)v12 + 2) = v13[2];
        *((_OWORD *)v12 + 3) = v13[3];
        *((_WORD *)v12 + 32) = *((_WORD *)v13 + 32);
        v15 = 800LL * *(int *)(v9 + 68);
        *(_OWORD *)&v3[v15 + 600] = *(_OWORD *)(v9 + 668);
        *(_OWORD *)&v3[v15 + 616] = *(_OWORD *)(v9 + 684);
        *(_OWORD *)&v3[v15 + 632] = *(_OWORD *)(v9 + 700);
        *(_OWORD *)&v3[v15 + 648] = *(_OWORD *)(v9 + 716);
        *(_OWORD *)&v3[v15 + 664] = *(_OWORD *)(v9 + 732);
        *(_OWORD *)&v3[v15 + 680] = *(_OWORD *)(v9 + 748);
        *(_OWORD *)&v3[v15 + 696] = *(_OWORD *)(v9 + 764);
        *(_OWORD *)&v3[v15 + 712] = *(_OWORD *)(v9 + 780);
        *(_OWORD *)&v3[v15 + 728] = *(_OWORD *)(v9 + 796);
        *(_OWORD *)&v3[v15 + 744] = *(_OWORD *)(v9 + 812);
        *(_OWORD *)&v3[v15 + 760] = *(_OWORD *)(v9 + 828);
        *(_OWORD *)&v3[v15 + 776] = *(_OWORD *)(v9 + 844);
        *(_QWORD *)&v3[v15 + 792] = *(_QWORD *)(v9 + 860);
      }
    }
  }
  EnterCriticalSection(&lpCriticalSection__0);
  v16 = (const char *)(a2 + 6);
  *(_OWORD *)Buf2 = 0;
  Size = 0;
  n0xF_1 = 0;
  Size_1 = j_strlen((const char *)(a2 + 6));
  sub_14017B510(Buf2, (const void *)(a2 + 6), Size_1);
  i_2 = *(_QWORD *)(i_40 + 8);
  i_1 = i_40;
  n0xF = n0xF_1;
  Size_2 = Size;
  Buf2_2 = (void **)Buf2[0];
  if ( !*(_BYTE *)(i_2 + 25) )
  {
    while ( 1 )
    {
      Buf1 = (_QWORD *)(i_2 + 32);
      Buf2_1 = Buf2;
      if ( n0xF > 0xF )
        Buf2_1 = Buf2_2;
      Size_4 = *(_QWORD *)(i_2 + 48);
      if ( *(_QWORD *)(i_2 + 56) > 0xFu )
        Buf1 = (_QWORD *)*Buf1;
      Size_3 = *(_QWORD *)(i_2 + 48);
      if ( Size_2 < Size_4 )
        Size_3 = Size_2;
      v27 = j_memcmp(Buf1, Buf2_1, Size_3);
      if ( v27 )
      {
        if ( v27 < 0 )
        {
          v28 = -1;
          goto LABEL_24;
        }
      }
      else
      {
        if ( Size_4 < Size_2 )
        {
          v28 = -1;
          goto LABEL_24;
        }
        if ( Size_4 <= Size_2 )
          goto LABEL_26;
      }
      v28 = 1;
LABEL_24:
      if ( v28 >= 0 )
      {
LABEL_26:
        i_1 = i_2;
        i_2 = *(_QWORD *)i_2;
        goto LABEL_27;
      }
      i_2 = *(_QWORD *)(i_2 + 16);
LABEL_27:
      n0xF = n0xF_1;
      Buf2_2 = (void **)Buf2[0];
      if ( *(_BYTE *)(i_2 + 25) )
      {
        v16 = (const char *)(a2 + 6);
        break;
      }
    }
  }
  if ( !*(_BYTE *)(i_1 + 25) )
  {
    Buf2_4 = (_QWORD *)(i_1 + 32);
    Size_6 = *(_QWORD *)(i_1 + 48);
    if ( *(_QWORD *)(i_1 + 56) > 0xFu )
      Buf2_4 = (_QWORD *)*Buf2_4;
    Buf2_3 = Buf2;
    if ( n0xF > 0xF )
      Buf2_3 = Buf2_2;
    Size_5 = Size_2;
    if ( Size_6 < Size_2 )
      Size_5 = *(_QWORD *)(i_1 + 48);
    v33 = j_memcmp(Buf2_3, Buf2_4, Size_5);
    if ( v33 )
    {
      if ( v33 < 0 )
      {
        v34 = -1;
        goto LABEL_43;
      }
    }
    else
    {
      if ( Size_2 < Size_6 )
      {
        v34 = -1;
        goto LABEL_43;
      }
      if ( Size_2 <= Size_6 )
        goto LABEL_45;
    }
    v34 = 1;
LABEL_43:
    if ( v34 >= 0 )
      goto LABEL_45;
  }
  i_1 = i_40;
LABEL_45:
  sub_14001E500((char **)Buf2);
  if ( i_1 == i_40 )
  {
    v44 = 0;
    v45 = 0;
    n15 = 15;
    LOBYTE(v44) = 0;
    v47 = 0;
    v48 = 0;
    n15_1 = 15;
    LOBYTE(v47) = 0;
    Src_1 = Src;
    do
    {
      *(_DWORD *)Src_1 = -1;
      *(__m128i *)(Src_1 + 4) = si128;
      *(__m128i *)(Src_1 + 20) = si128;
      *(__m128i *)(Src_1 + 36) = si128;
      *(__m128i *)(Src_1 + 52) = si128;
      *(__m128i *)(Src_1 + 68) = si128;
      *(__m128i *)(Src_1 + 84) = si128;
      *(__m128i *)(Src_1 + 100) = si128;
      *(__m128i *)(Src_1 + 113) = si128;
      *(_QWORD *)(Src_1 + 132) = 0;
      *((_DWORD *)Src_1 + 35) = 0;
      Src_1 += 800;
      --n20;
    }
    while ( n20 );
    sub_140275040((__int64)v43);
    sub_140275040((__int64)v43);
    v43[0] = *(_BYTE *)(a2 + 62);
    Size_7 = j_strlen(v16);
    sub_14001E3E0((void **)&v44, v16, Size_7);
    Size_8 = j_strlen((const char *)(a2 + 17));
    sub_14001E3E0((void **)&v47, (const void *)(a2 + 17), Size_8);
    v52 = *(_BYTE *)(a2 + 63);
    j_memcpy(Src, v3, sizeof(Src));
    sub_14017B610((__int64)v53, (__int64)&v44);
    Buf2[0] = &v54;
    v54 = v43[0];
    sub_14017B610((__int64)v55, (__int64)&v44);
    sub_14017B610((__int64)v56, (__int64)&v47);
    v57 = v50;
    j_memcpy(v58, Src, 0x3E80u);
    v58[16000] = v52;
    sub_14027E120(&i_40, Buf2, v53);
    sub_14001E500(v56);
    sub_14001E500(v55);
    sub_14001E500(v53);
    sub_14001E500((char **)&v47);
    sub_14001E500((char **)&v44);
  }
  else
  {
    *(_BYTE *)(i_1 + 64) = *(_BYTE *)(a2 + 62);
    Size_9 = j_strlen(v16);
    sub_14001E3E0((void **)(i_1 + 72), v16, Size_9);
    Size_10 = j_strlen((const char *)(a2 + 17));
    sub_14001E3E0((void **)(i_1 + 104), (const void *)(a2 + 17), Size_10);
    *(_BYTE *)(i_1 + 16144) = *(_BYTE *)(a2 + 63);
    if ( *(_BYTE *)(i_1 + 64) == 1 )
      j_memcpy((void *)(i_1 + 144), v3, 0x3E80u);
  }
  LeaveCriticalSection(&lpCriticalSection__0);
  j_j_j_free_0(v3);
}
