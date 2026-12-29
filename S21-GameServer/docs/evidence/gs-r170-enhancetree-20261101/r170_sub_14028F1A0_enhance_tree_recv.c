// Hidden C++ exception states: #wind=1
void __fastcall sub_14028F1A0(__int64 a1, __int64 a2)
{
  __int64 n0x6590; // rsi
  unsigned int *p_n26000; // rdi
  __int64 v5; // rax
  __int64 v6; // rcx
  __int64 i; // rbp
  char v8; // si
  __int64 v9; // rcx
  __int64 v10; // rax
  __int64 v11; // rcx
  __int64 v12; // rax
  unsigned __int8 v13; // al
  unsigned __int16 v14; // bx
  __int64 v15; // rax
  int v16; // r11d
  __int64 n0x10; // rax
  __int64 v18; // rcx
  __int64 v19; // rax
  __int64 v20; // rdx
  __int64 v21; // r8
  __int64 v22; // rax
  __int64 j; // rsi
  char v24; // bp
  __int64 v25; // rcx
  __int64 v26; // rax
  __int64 v27; // rcx
  __int64 v28; // rax
  unsigned __int8 v29; // al
  unsigned __int16 n1138; // bx
  __int64 v31; // rax
  __int64 v32; // rcx
  __int64 v33; // rcx
  __int64 v34; // rbx
  __int64 v35; // rdi
  __int64 v36; // rcx
  SOCKET s; // rcx
  int Error; // eax

  n0x6590 = *(unsigned __int16 *)(a2 + 10);
  if ( (unsigned __int16)n0x6590 < 0x6590u
    && (p_n26000 = (unsigned int *)qword_14A0FAE38[n0x6590], p_n26000[6])
    && *(_BYTE *)(a2 + 12)
    && !j_strcmp((const char *)p_n26000 + 131, (const char *)(a2 + 12))
    && (v5 = *((_QWORD *)p_n26000 + 1), v5 != -1)
    && ((v6 = *(_QWORD *)(a2 + 24), v6 == -2) || v5 == v6) )
  {
    if ( !p_n26000[1092] )
    {
      p_n26000[1092] = 1;
      p_n26000[1093] = *(_DWORD *)(a2 + 44);
      for ( i = 0; i != 120; ++i )
      {
        v8 = -1;
        v9 = 32 * i;
        v10 = *((_QWORD *)p_n26000 + 547);
        *(_BYTE *)(v9 + v10 + 8) = 0;
        *(_DWORD *)(v9 + v10 + 10) = -1;
        *(_BYTE *)(v9 + v10 + 14) = -1;
        *(_QWORD *)(v9 + v10 + 20) = 0;
        *(_WORD *)(v9 + v10 + 16) = -1;
        v11 = *(unsigned __int8 *)(a2 + 4 * i + 48);
        v12 = a2 + 4 * i;
        if ( (_BYTE)v11 != 0xFF || *(_BYTE *)(v12 + 50) )
          v13 = *(_BYTE *)(v12 + 50);
        else
          v13 = -1;
        v14 = v11 | (v13 << 8);
        if ( v14 == 0xFFFF )
        {
          v14 = -1;
        }
        else
        {
          v8 = *(_BYTE *)(a2 + 4 * i + 51);
          sub_140464BA0(v11, (_DWORD)p_n26000, v14, *(unsigned __int8 *)(a2 + 4 * i + 49), v8);
        }
        v15 = sub_140464860(v11, p_n26000, v14);
        if ( v15 )
          *(_BYTE *)(v15 + 14) = v8;
        n0x10 = *((unsigned __int16 *)p_n26000 + 90);
        if ( (unsigned int)n0x10 < 0x10 )
        {
          v18 = 3 * n0x10;
          v19 = qword_14482EE58[3 * n0x10];
          v20 = qword_14482EE60[v18];
          if ( v19 != v20 )
          {
            while ( *(_DWORD *)(v19 + 12) != v16 )
            {
              v19 += 32;
              if ( v19 == v20 )
                goto LABEL_27;
            }
            v21 = *(unsigned int *)(v19 + 16);
            if ( (_DWORD)v21 )
            {
              v22 = sub_140464860(v18, p_n26000, v21);
              if ( v22 )
                *(_BYTE *)(v22 + 14) = v8;
            }
          }
        }
LABEL_27:
        ;
      }
      for ( j = 0; j != 40; ++j )
      {
        v24 = -1;
        v25 = 32 * j;
        v26 = *((_QWORD *)p_n26000 + 548);
        *(_BYTE *)(v25 + v26 + 8) = 0;
        *(_DWORD *)(v25 + v26 + 10) = -1;
        *(_BYTE *)(v25 + v26 + 14) = -1;
        *(_QWORD *)(v25 + v26 + 20) = 0;
        *(_WORD *)(v25 + v26 + 16) = -1;
        v27 = *(unsigned __int8 *)(a2 + 4 * j + 528);
        v28 = a2 + 4 * j;
        if ( (_BYTE)v27 != 0xFF || *(_BYTE *)(v28 + 530) )
          v29 = *(_BYTE *)(v28 + 530);
        else
          v29 = -1;
        n1138 = v27 | (v29 << 8);
        if ( n1138 == 0xFFFF )
        {
          n1138 = -1;
        }
        else
        {
          v24 = *(_BYTE *)(a2 + 4 * j + 531);
          sub_140464EB0(v27, (_DWORD)p_n26000, n1138, *(unsigned __int8 *)(a2 + 4 * j + 529), v24);
        }
        v31 = sub_140464860(v27, p_n26000, n1138);
        if ( v31 )
          *(_BYTE *)(v31 + 14) = v24;
      }
      sub_1404018B0(&off_144340B10, *p_n26000);
      sub_14028EBC0(v32, *p_n26000);
      sub_14028EE90(v33, *p_n26000);
    }
  }
  else
  {
    sub_1404B48B0(
      1,
      "[DGEnhanceSkillTreeRecv] Invalid Account [%d](%s)(%I64d)",
      n0x6590,
      (const char *)(a2 + 12),
      *(_QWORD *)(a2 + 24));
    v34 = *(unsigned __int16 *)(a2 + 10);
    sub_1404B48B0(
      0,
      "[CloseClient] [fName:%s,line:%d]",
      aCenhanceskillt_0,                        // "CEnhanceSkillTree::DGEnhanceSkillTreeRecv"
      2598);
    if ( (unsigned int)(v34 - 23000) <= 0xBB7 )
    {
      EnterCriticalSection(&lpCriticalSection__11);
      v35 = 8 * v34 + 168799800;
      v36 = *(_QWORD *)(v35 + 0x140000000LL);
      if ( *(_DWORD *)(v36 + 24) )
      {
        s = *(_QWORD *)(v36 + 48);
        if ( s != -1 )
        {
          if ( closesocket(s) != -1 || WSAGetLastError() == 10038 )
          {
            *(_QWORD *)(*(_QWORD *)(v35 + 0x140000000LL) + 48LL) = -1;
            sub_1404A8540(
              (unsigned int)v34,
              aCenhanceskillt_0,                // "CEnhanceSkillTree::DGEnhanceSkillTreeRecv"
              2598);
          }
          else
          {
            Error = WSAGetLastError();
            sub_1403AA500(&off_143263C20, 4, "[SocketManager] closesocket() failed with error: %d", Error);
          }
        }
      }
      LeaveCriticalSection(&lpCriticalSection__11);
    }
  }
}
