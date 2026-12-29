// Source: ida_pseudo\GameServer_pseudo\shard_013.json key 0x1402ced80
__int64 __fastcall sub_1402CED80(_BYTE *a1, unsigned int *a2, char a3, char a4)
{
  __int64 v4; // r10
  char v5; // r11
  __int64 n20; // r8
  __int64 n8; // r9
  char *v11; // rdx
  char v12; // bl
  __int64 v13; // xmm0_8
  __int64 n8_1; // rax
  __int64 v15; // rdx
  __int64 v16; // xmm0_8
  __int64 n8_2; // rax
  __int64 v18; // rdx
  __int64 v19; // xmm0_8
  __int64 n8_3; // rax
  __int64 v21; // rdx
  __int64 v22; // xmm0_8
  __int64 n8_4; // rax
  __int64 v24; // rdx
  __int64 v25; // xmm0_8
  __int64 n8_5; // rax
  __int64 v27; // rdx
  __int64 v28; // xmm0_8
  __int64 n8_6; // rax
  __int64 v30; // rdx
  __int64 v31; // xmm0_8
  __int64 n8_7; // rax
  __int64 v33; // rdx
  __int64 v34; // xmm0_8
  __int64 n8_8; // rax
  __int64 v36; // rdx
  __int64 v37; // xmm0_8
  __int64 n8_9; // rax
  __int64 v39; // rdx
  __int64 v40; // xmm0_8
  __int64 n8_10; // rax
  __int64 v42; // rdx
  _BYTE v44[3]; // [rsp+20h] [rbp-428h] BYREF
  __int16 n110; // [rsp+23h] [rbp-425h]
  char v46; // [rsp+25h] [rbp-423h]
  char v47; // [rsp+26h] [rbp-422h]
  char v48; // [rsp+27h] [rbp-421h]

  v4 = *((_QWORD *)a2 + 507);
  v5 = 0;
  n20 = 0;
  n8 = 8;
  do
  {
    v11 = (char *)(v4 + 13 * n20);
    v12 = *v11;
    if ( *v11 )
    {
      v13 = *(_QWORD *)(v11 + 2);
      n8_1 = (int)n8;
      n8 = (unsigned int)(n8 + 13);
      a1 = &v44[n8_1];
      ++v5;
      a1[1] = v11[1];
      LODWORD(n8_1) = *(_DWORD *)(v11 + 9);
      *(_QWORD *)(a1 + 2) = v13;
      *(_DWORD *)(a1 + 9) = n8_1;
      *a1 = v12;
    }
    v15 = v4 + 13 * (n20 + 1);
    if ( *(_BYTE *)v15 )
    {
      v16 = *(_QWORD *)(v15 + 2);
      n8_2 = (int)n8;
      n8 = (unsigned int)(n8 + 13);
      a1 = &v44[n8_2];
      LOBYTE(n8_2) = *(_BYTE *)(v15 + 1);
      ++v5;
      *a1 = *(_BYTE *)v15;
      a1[1] = n8_2;
      LODWORD(n8_2) = *(_DWORD *)(v15 + 9);
      *(_QWORD *)(a1 + 2) = v16;
      *(_DWORD *)(a1 + 9) = n8_2;
    }
    v18 = v4 + 13 * (n20 + 2);
    if ( *(_BYTE *)v18 )
    {
      v19 = *(_QWORD *)(v18 + 2);
      n8_3 = (int)n8;
      n8 = (unsigned int)(n8 + 13);
      a1 = &v44[n8_3];
      LOBYTE(n8_3) = *(_BYTE *)(v18 + 1);
      ++v5;
      *a1 = *(_BYTE *)v18;
      a1[1] = n8_3;
      LODWORD(n8_3) = *(_DWORD *)(v18 + 9);
      *(_QWORD *)(a1 + 2) = v19;
      *(_DWORD *)(a1 + 9) = n8_3;
    }
    v21 = v4 + 13 * (n20 + 3);
    if ( *(_BYTE *)v21 )
    {
      v22 = *(_QWORD *)(v21 + 2);
      n8_4 = (int)n8;
      n8 = (unsigned int)(n8 + 13);
      a1 = &v44[n8_4];
      LOBYTE(n8_4) = *(_BYTE *)(v21 + 1);
      ++v5;
      *a1 = *(_BYTE *)v21;
      a1[1] = n8_4;
      LODWORD(n8_4) = *(_DWORD *)(v21 + 9);
      *(_QWORD *)(a1 + 2) = v22;
      *(_DWORD *)(a1 + 9) = n8_4;
    }
    v24 = v4 + 13 * (n20 + 4);
    if ( *(_BYTE *)v24 )
    {
      v25 = *(_QWORD *)(v24 + 2);
      n8_5 = (int)n8;
      n8 = (unsigned int)(n8 + 13);
      a1 = &v44[n8_5];
      LOBYTE(n8_5) = *(_BYTE *)(v24 + 1);
      ++v5;
      *a1 = *(_BYTE *)v24;
      a1[1] = n8_5;
      LODWORD(n8_5) = *(_DWORD *)(v24 + 9);
      *(_QWORD *)(a1 + 2) = v25;
      *(_DWORD *)(a1 + 9) = n8_5;
    }
    v27 = v4 + 13 * (n20 + 5);
    if ( *(_BYTE *)v27 )
    {
      v28 = *(_QWORD *)(v27 + 2);
      n8_6 = (int)n8;
      n8 = (unsigned int)(n8 + 13);
      a1 = &v44[n8_6];
      LOBYTE(n8_6) = *(_BYTE *)(v27 + 1);
      ++v5;
      *a1 = *(_BYTE *)v27;
      a1[1] = n8_6;
      LODWORD(n8_6) = *(_DWORD *)(v27 + 9);
      *(_QWORD *)(a1 + 2) = v28;
      *(_DWORD *)(a1 + 9) = n8_6;
    }
    v30 = v4 + 13 * (n20 + 6);
    if ( *(_BYTE *)v30 )
    {
      v31 = *(_QWORD *)(v30 + 2);
      n8_7 = (int)n8;
      n8 = (unsigned int)(n8 + 13);
      a1 = &v44[n8_7];
      LOBYTE(n8_7) = *(_BYTE *)(v30 + 1);
      ++v5;
      *a1 = *(_BYTE *)v30;
      a1[1] = n8_7;
      LODWORD(n8_7) = *(_DWORD *)(v30 + 9);
      *(_QWORD *)(a1 + 2) = v31;
      *(_DWORD *)(a1 + 9) = n8_7;
    }
    v33 = v4 + 13 * (n20 + 7);
    if ( *(_BYTE *)v33 )
    {
      v34 = *(_QWORD *)(v33 + 2);
      n8_8 = (int)n8;
      n8 = (unsigned int)(n8 + 13);
      a1 = &v44[n8_8];
      LOBYTE(n8_8) = *(_BYTE *)(v33 + 1);
      ++v5;
      *a1 = *(_BYTE *)v33;
      a1[1] = n8_8;
      LODWORD(n8_8) = *(_DWORD *)(v33 + 9);
      *(_QWORD *)(a1 + 2) = v34;
      *(_DWORD *)(a1 + 9) = n8_8;
    }
    v36 = v4 + 13 * (n20 + 8);
    if ( *(_BYTE *)v36 )
    {
      v37 = *(_QWORD *)(v36 + 2);
      n8_9 = (int)n8;
      n8 = (unsigned int)(n8 + 13);
      a1 = &v44[n8_9];
      LOBYTE(n8_9) = *(_BYTE *)(v36 + 1);
      ++v5;
      *a1 = *(_BYTE *)v36;
      a1[1] = n8_9;
      LODWORD(n8_9) = *(_DWORD *)(v36 + 9);
      *(_QWORD *)(a1 + 2) = v37;
      *(_DWORD *)(a1 + 9) = n8_9;
    }
    v39 = v4 + 13 * (n20 + 9);
    if ( *(_BYTE *)v39 )
    {
      v40 = *(_QWORD *)(v39 + 2);
      n8_10 = (int)n8;
      n8 = (unsigned int)(n8 + 13);
      a1 = &v44[n8_10];
      LOBYTE(n8_10) = *(_BYTE *)(v39 + 1);
      ++v5;
      *a1 = *(_BYTE *)v39;
      a1[1] = n8_10;
      LODWORD(n8_10) = *(_DWORD *)(v39 + 9);
      *(_QWORD *)(a1 + 2) = v40;
      *(_DWORD *)(a1 + 9) = n8_10;
    }
    n20 += 10;
  }
  while ( n20 != 20 );
  v42 = *a2;
  v44[0] = -62;
  v44[1] = BYTE1(n8);
  v44[2] = n8;
  n110 = 110;
  v46 = a3;
  v47 = a4;
  v48 = v5;
  sub_14048E280(a1, v42, v44, n8);
  // "[BlockChat][GCBlockChatSendBlockedUsers] BlockChat List Send"
  return sub_1404B48B0(0, aBlockchatGcblo);
}
