void __fastcall sub_140313F60(__int64 a1, __int64 a2)
{
  __int64 n0x6590; // rbx
  _DWORD *v4; // rdi
  __int64 v5; // rax
  __int64 v6; // rcx
  char n2; // al
  int v8; // ebx
  char *Format; // rax
  char *Format_1; // rax
  char *Format_2; // rax
  __int64 v12; // rbx
  __int64 v13; // rcx
  SOCKET s; // rcx
  int Error; // eax
  int v16; // [rsp+20h] [rbp-98h]
  char v17; // [rsp+48h] [rbp-70h]
  char v18; // [rsp+A8h] [rbp-10h]

  n0x6590 = *(unsigned __int16 *)(a2 + 10);
  if ( (unsigned __int16)n0x6590 < 0x6590u )
  {
    v4 = *(&qword_14A0FAE30 + n0x6590 + 1);
    if ( v4[6]
      && *(_BYTE *)(a2 + 12)
      && !j_strcmp((const char *)v4 + 131, (const char *)(a2 + 12))
      && (v5 = *((_QWORD *)v4 + 1), v5 != -1)
      && ((v6 = *(_QWORD *)(a2 + 24), v6 == -2) || v5 == v6) )
    {
      n2 = *(_BYTE *)(a2 + 32);
      if ( n2 )
      {
        if ( n2 == 1 )
        {
          Format_1 = (char *)sub_1403BBE00(&off_14421A090, *((unsigned __int8 *)v4 + 3776), 735);
          LOBYTE(v16) = 0;
          sub_1403EB490((int)&off_14433FE70, *v4, 1, 0, v16, 0, 4, 0, Format_1, v17);
        }
        else if ( n2 == 2 )
        {
          Format_2 = (char *)sub_1403BBE00(&off_14421A090, *((unsigned __int8 *)v4 + 3776), 736);
          LOBYTE(v16) = 0;
          sub_1403EB490((int)&off_14433FE70, *v4, 1, 0, v16, 0, 4, 0, Format_2, v17);
        }
      }
      else
      {
        v8 = *(_DWORD *)(a2 + 36);
        Format = (char *)sub_1403BBE00(&off_14421A090, *((unsigned __int8 *)v4 + 3776), 734);
        LOBYTE(v16) = 0;
        sub_1403EB490((int)&off_14433FE70, *v4, 1, 0, v16, 0, 0, 0, Format, v8);
        v18 = 0;
        sub_14034CF90(
          *v4,
          235,
          0,
          0,
          dword_1444D4D4C,
          0,
          0,
          0,
          0,
          0,
          -1,
          0,
          0,
          0,
          0,
          0,
          255,
          0,
          *(_DWORD *)(a2 + 36),
          0,
          0,
          v18);
      }
    }
    else
    {
      sub_1404B48B0(
        1,
        "[DGCommandMakeCointRecv] Invalid Account [%d](%s)(%I64d)",
        n0x6590,
        (const char *)(a2 + 12),
        *(_QWORD *)(a2 + 24));
      v12 = *(unsigned __int16 *)(a2 + 10);
      sub_1404B48B0(
        0,
        "[CloseClient] [fName:%s,line:%d]",
        aCitemcointvalu,                        // "CItemCointValue::DGCommandMakeCointRecv"
        114);
      if ( (unsigned int)(v12 - 23000) <= 0xBB7 )
      {
        EnterCriticalSection(&lpCriticalSection__11);
        v13 = (__int64)*(&qword_14A0FAE30 + v12 + 1);
        if ( *(_DWORD *)(v13 + 24) )
        {
          s = *(_QWORD *)(v13 + 48);
          if ( s != -1 )
          {
            if ( closesocket(s) != -1 || WSAGetLastError() == 10038 )
            {
              *((_QWORD *)*(&qword_14A0FAE30 + v12 + 1) + 6) = -1;
              sub_1404A8540(
                (unsigned int)v12,
                aCitemcointvalu,                // "CItemCointValue::DGCommandMakeCointRecv"
                114);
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
  else
  {
    sub_1404B48B0(1, aDgcommandmakec);          // "[DGCommandMakeCointRecv] Index Overflow"
  }
}
