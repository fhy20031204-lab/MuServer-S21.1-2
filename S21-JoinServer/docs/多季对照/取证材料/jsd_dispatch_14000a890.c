void __fastcall sub_14000A890(unsigned int n0x18F, unsigned __int8 a2, __int64 a3, unsigned int a4)
{
  __int64 v6; // r12
  unsigned int v8; // ebx
  DWORD TickCount; // eax
  __int64 v10; // rcx
  int v11; // r8d
  int v12; // r9d
  bool v13; // zf
  int v14; // ebx
  int v15; // edi
  int v16; // r8d
  __int64 *i_2; // rdx
  unsigned __int8 n93; // r8
  __int64 *i_1; // rbx
  _QWORD *v20; // rax
  bool v21; // cc
  __int128 v22; // xmm0
  __int64 *v23; // rax
  __int128 v24; // xmm1
  __int128 v25; // xmm0
  __int128 v26; // xmm1
  __int128 v27; // xmm0
  __int64 **v28; // rcx
  __int64 *i; // rax
  __int64 *j; // rcx
  __int64 v31; // rcx
  __int64 v32; // rcx
  DWORD v33; // edi
  __int64 n400; // rbx
  __int64 v35; // rcx
  __int64 n0x18F_1; // rdx
  unsigned int v37; // ebx
  __int64 v38; // rcx
  char *v39; // rax
  __int64 n0x18F_2; // rdx
  int k; // ebx
  __int64 v42; // rcx
  __int64 n0x18F_3; // rdx
  __int128 v44; // xmm0
  __int128 v45; // xmm1
  __int128 v46; // xmm0
  __int128 v47; // xmm1
  __int128 v48; // xmm0
  __int128 v49; // xmm1
  unsigned int n0x18F_4; // [rsp+20h] [rbp-E0h]
  __int64 n16779457; // [rsp+30h] [rbp-D0h] BYREF
  __int16 v52; // [rsp+38h] [rbp-C8h]
  char v53; // [rsp+3Ah] [rbp-C6h]
  char v54; // [rsp+3Bh] [rbp-C5h]
  __int16 n10433; // [rsp+40h] [rbp-C0h] BYREF
  char n66; // [rsp+42h] [rbp-BEh]
  __int16 v57; // [rsp+44h] [rbp-BCh]
  _QWORD v58[3]; // [rsp+46h] [rbp-BAh]
  char v59; // [rsp+60h] [rbp-A0h]
  _OWORD v60[11]; // [rsp+70h] [rbp-90h] BYREF
  __int64 v61; // [rsp+120h] [rbp+20h]
  _BYTE v62[144]; // [rsp+130h] [rbp+30h] BYREF
  __int128 v63; // [rsp+1C0h] [rbp+C0h]
  __int128 v64; // [rsp+1D0h] [rbp+D0h]
  __int64 v65; // [rsp+1E0h] [rbp+E0h]

  v6 = 136LL * (int)n0x18F;
  v8 = a2;
  TickCount = GetTickCount();
  v13 = dword_1402F7E64 == 0;
  *(_DWORD *)&byte_1443081CE[v6 + 6] = TickCount;
  if ( !v13 )
  {
    n0x18F_4 = n0x18F;
    sub_140019BF0(
      1,
      aRecordpacketHe,                          // "[RecordPacket] Head:%X, size:%d, sIndex:%"
      v8,
      a4);
  }
  switch ( v8 )
  {
    case 0u:
      n16779457 = 16779457;
      sub_140018B50(&qword_1443155E0, n0x18F, &n16779457, 8);
      v14 = *(unsigned __int16 *)(a3 + 56);
      v15 = *(unsigned __int16 *)(a3 + 4);
      strcpy_s(&byte_144308198[v6], 0x32u, (const char *)(a3 + 6));
      v16 = *(_DWORD *)((char *)&unk_144308168 + v6);
      *(_WORD *)&byte_144308198[v6 + 50] = v15;
      *(_WORD *)((char *)&unk_1443081CC + v6) = v14;
      sub_140019BF0(0, "[ServerManager][%d] ServerInfo (%s) (%d) (%d)", v16, &byte_144308198[v6], v15, v14);
      i_2 = (__int64 *)::i;
      n93 = 93;
      *(_WORD *)v62 = 24001;
      v62[2] = 80;
      i_1 = *(__int64 **)::i;
      if ( *(void **)::i != ::i )
      {
        do
        {
          if ( *((_BYTE *)i_1 + 128) )
          {
            v20 = i_1 + 8;
            if ( (unsigned __int64)i_1[11] > 0xF )
              v20 = (_QWORD *)*v20;
            v21 = (unsigned __int64)i_1[15] <= 0xF;
            v22 = *(_OWORD *)v20;
            v23 = i_1 + 12;
            *(_OWORD *)&v62[3] = v22;
            if ( !v21 )
              v23 = (__int64 *)*v23;
            v24 = *((_OWORD *)v23 + 1);
            *(_OWORD *)&v62[19] = *(_OWORD *)v23;
            v25 = *((_OWORD *)v23 + 2);
            *(_OWORD *)&v62[35] = v24;
            v26 = *((_OWORD *)v23 + 3);
            *(_OWORD *)&v62[51] = v25;
            v27 = *(_OWORD *)((char *)v23 + 58);
            *(_OWORD *)&v62[67] = v26;
            *(_OWORD *)&v62[77] = v27;
            sub_140018B50(&qword_1443155E0, n0x18F, v62, n93);
            n93 = v62[1];
            i_2 = (__int64 *)::i;
          }
          v28 = (__int64 **)i_1[2];
          if ( *((_BYTE *)v28 + 25) )
          {
            for ( i = (__int64 *)i_1[1]; !*((_BYTE *)i + 25); i = (__int64 *)i[1] )
            {
              if ( i_1 != (__int64 *)i[2] )
                break;
              i_1 = i;
            }
            i_1 = i;
          }
          else
          {
            i_1 = (__int64 *)i_1[2];
            for ( j = *v28; !*((_BYTE *)j + 25); j = (__int64 *)*j )
              i_1 = j;
          }
        }
        while ( i_1 != i_2 );
      }
      break;
    case 1u:
      sub_14000B0D0(a3, n0x18F, v11, v12, n0x18F_4);
      break;
    case 2u:
      sub_14000C3F0(a3, n0x18F);
      break;
    case 3u:
      sub_14000C710(a3, n0x18F);
      break;
    case 4u:
      sub_14000CCD0(a3, n0x18F);
      break;
    case 5u:
      sub_14000D270(a3, n0x18F);
      break;
    case 0x10u:
      *(_QWORD *)&v62[16] = -1;
      *(_DWORD *)&v62[132] = -1;
      *(_QWORD *)v62 = 0;
      *(_WORD *)&v62[8] = 0;
      v62[10] = 0;
      *(_WORD *)&v62[130] = -1;
      *(_WORD *)&v62[136] = -1;
      v62[138] = 0;
      memset(&v62[24], 0, 106);
      *(_DWORD *)&v62[140] = 0;
      *(_QWORD *)&v63 = -1;
      *((_QWORD *)&v63 + 1) = -1;
      v64 = 0xFFFFFFFFFFFFFFFFuLL;
      LOWORD(v65) = 255;
      BYTE2(v65) = 0;
      if ( (unsigned __int8)sub_140002750(v10, (__int64)v62, (const char *)(a3 + 6)) )
      {
        sub_1400060D0(v31, &v62[56], v62, v63, WORD1(v63));
        v60[0] = *(_OWORD *)v62;
        v62[138] = 0;
        v60[2] = *(_OWORD *)&v62[32];
        *(_DWORD *)&v62[140] = 0;
        v60[1] = *(_OWORD *)&v62[16];
        v63 = 0xFFFFFFFF;
        v60[4] = *(_OWORD *)&v62[64];
        v60[3] = *(_OWORD *)&v62[48];
        v60[6] = *(_OWORD *)&v62[96];
        *(_QWORD *)&v64 = 0;
        v60[5] = *(_OWORD *)&v62[80];
        v61 = v65;
        v60[8] = *(_OWORD *)&v62[128];
        v60[7] = *(_OWORD *)&v62[112];
        v60[10] = v64;
        v60[9] = 0xFFFFFFFF;
        sub_1400029C0(v32, (const char *)v60);
      }
      break;
    case 0x11u:
      sub_140016EA0(
        &off_14002C910,
        "EXEC WZ_SetAccountLevel '%s','%d','%d'",
        (const char *)(a3 + 6),
        *(unsigned __int16 *)(a3 + 18),
        *(_DWORD *)(a3 + 20));
      SQLFetch(Handle);
      SQLCloseCursor(Handle);
      SQLFreeStmt(Handle, 2u);
      break;
    case 0x20u:
      *(_DWORD *)&byte_1443081CE[v6 + 10] = *(unsigned __int16 *)(a3 + 4);
      *(_DWORD *)&byte_1443081CE[v6 + 14] = *(unsigned __int16 *)(a3 + 6);
      byte_1443081CE[v6] = *(_BYTE *)(a3 + 8);
      byte_1443081CE[v6 + 1] = *(_BYTE *)(a3 + 9);
      v33 = GetTickCount();
      if ( v33 - *(_DWORD *)&byte_1443081CE[v6 + 18] >= 0x1770 )
      {
        n400 = 0;
        WORD2(n16779457) = *(_WORD *)((char *)&unk_1443081CC + v6);
        HIWORD(n16779457) = *(_WORD *)&byte_1443081CE[v6 + 10];
        v52 = *(_WORD *)&byte_1443081CE[v6 + 14];
        v53 = byte_1443081CE[v6];
        v54 = byte_1443081CE[v6 + 1];
        LOWORD(n16779457) = 3265;
        BYTE2(n16779457) = 64;
        do
        {
          v35 = 136 * n400;
          n0x18F_1 = *((unsigned int *)&unk_144308168 + 34 * n400);
          if ( (unsigned int)n0x18F_1 <= 0x18F
            && *(_DWORD *)((char *)&unk_14430816C + v35)
            && *(_QWORD *)((char *)&unk_144308180 + v35) != -1
            && *(_WORD *)&byte_144308198[v35 + 50] != word_1402F7E60 )
          {
            sub_140018B50(&qword_1443155E0, n0x18F_1, &n16779457, 12);
          }
          ++n400;
        }
        while ( n400 != 400 );
        *(_DWORD *)&byte_1443081CE[v6 + 18] = v33;
      }
      break;
    case 0x30u:
      *(_QWORD *)&v62[16] = -1;
      *(_DWORD *)&v62[132] = -1;
      *(_QWORD *)v62 = 0;
      *(_WORD *)&v62[8] = 0;
      v37 = 0;
      v62[10] = 0;
      *(_WORD *)&v62[130] = -1;
      *(_WORD *)&v62[136] = -1;
      v62[138] = 0;
      memset(&v62[24], 0, 106);
      *(_DWORD *)&v62[140] = 0;
      *(_QWORD *)&v63 = -1;
      *((_QWORD *)&v63 + 1) = -1;
      v64 = 0xFFFFFFFFFFFFFFFFuLL;
      LOWORD(v65) = 255;
      BYTE2(v65) = 0;
      if ( (unsigned __int8)sub_140002750(v10, (__int64)v62, (const char *)(a3 + 3)) )
      {
        while ( 1 )
        {
          v38 = 136LL * v37;
          v39 = (char *)&unk_144308160 + v38;
          n0x18F_2 = *(unsigned int *)((char *)&unk_144308160 + v38 + 8);
          if ( (unsigned int)n0x18F_2 <= 0x18F
            && *((_DWORD *)v39 + 3)
            && *((_QWORD *)v39 + 4) != -1
            && *(_WORD *)((char *)&unk_1443081CC + v38) == *(_WORD *)&v62[136] )
          {
            break;
          }
          if ( (int)++v37 >= 400 )
            return;
        }
        if ( v39 )
        {
          v57 = *(_WORD *)&v62[130];
          v58[0] = *(_QWORD *)v62;
          *(_DWORD *)((char *)v58 + 7) = *(_DWORD *)&v62[7];
          n10433 = 10433;
          n66 = 66;
          v59 = 0;
          sub_140018B50(&qword_1443155E0, n0x18F_2, &n10433, 40);
        }
      }
      break;
    case 0x40u:
      sub_14000D480(a3, n0x18F);
      break;
    case 0x50u:
      sub_140008120(v10, (char *)(a3 + 3), (char *)(a3 + 19));
      for ( k = 0; k < 400; ++k )
      {
        v42 = 136LL * (unsigned int)k;
        n0x18F_3 = *(unsigned int *)((char *)&unk_144308168 + v42);
        if ( (unsigned int)n0x18F_3 <= 0x18F
          && *(_DWORD *)((char *)&unk_14430816C + v42)
          && *(_QWORD *)((char *)&unk_144308180 + v42) != -1
          && k != n0x18F )
        {
          v44 = *(_OWORD *)(a3 + 3);
          v45 = *(_OWORD *)(a3 + 19);
          *(_WORD *)v62 = 24001;
          *(_OWORD *)&v62[3] = v44;
          v62[2] = 80;
          v46 = *(_OWORD *)(a3 + 35);
          *(_OWORD *)&v62[19] = v45;
          v47 = *(_OWORD *)(a3 + 51);
          *(_OWORD *)&v62[35] = v46;
          v48 = *(_OWORD *)(a3 + 67);
          *(_OWORD *)&v62[51] = v47;
          v49 = *(_OWORD *)(a3 + 77);
          *(_OWORD *)&v62[67] = v48;
          *(_OWORD *)&v62[77] = v49;
          sub_140018B50(&qword_1443155E0, n0x18F_3, v62, 93);
        }
      }
      break;
    default:
      sub_140019BF0(1, "TEST %X", v8);
      break;
  }
}
