// ==== ds_recv_path in ds_recv_path @ 14001d267 ====

undefined8 ds_recv_path(longlong param_1)

{
  void *_Dst;
  char cVar1;
  undefined1 uVar2;
  int iVar3;
  uint uVar4;
  longlong lVar5;
  uint uVar6;
  
  iVar3 = recv(*(SOCKET *)(param_1 + 0x10),
               (char *)(param_1 + 0x18 + (longlong)*(int *)(param_1 + 0x80018)),
               0x80000 - *(int *)(param_1 + 0x80018),0);
  if (iVar3 == -1) {
    iVar3 = WSAGetLastError();
    if (iVar3 != 0x2733) {
      iVar3 = WSAGetLastError();
      S_s__04d__02d__02d_txt(&DAT_1400b2470,0,s__Connection__recv___failed_with_e_140093bf8,iVar3);
code_r0x00014001d3c0:
      if (*(SOCKET *)(param_1 + 0x10) != 0xffffffffffffffff) {
        closesocket(*(SOCKET *)(param_1 + 0x10));
        *(undefined8 *)(param_1 + 0x10) = 0xffffffffffffffff;
      }
      return 0;
    }
  }
  else {
    *(int *)(param_1 + 0x80018) = *(int *)(param_1 + 0x80018) + iVar3;
    uVar4 = *(uint *)(param_1 + 0x80018);
    if (2 < (int)uVar4) {
      iVar3 = 0;
      _Dst = (void *)(param_1 + 0x18);
      do {
        lVar5 = (longlong)iVar3;
        cVar1 = *(char *)(lVar5 + (longlong)_Dst);
        if ((cVar1 + 0x3fU & 0xfd) == 0) {
          uVar6 = (uint)*(byte *)(lVar5 + 0x19 + param_1);
          uVar2 = *(undefined1 *)(lVar5 + 0x1a + param_1);
        }
        else {
          if ((cVar1 + 0x3eU & 0xfd) != 0) {
            S_s__04d__02d__02d_txt
                      (&DAT_1400b2470,0,s__Connection__Protocol__GG__heade_140093c28,cVar1);
            goto code_r0x00014001d3c0;
          }
          uVar6 = (uint)CONCAT11(*(undefined1 *)(lVar5 + 0x19 + param_1),
                                 *(undefined1 *)(lVar5 + 0x1a + param_1));
          uVar2 = *(undefined1 *)(lVar5 + 0x1b + param_1);
        }
        if (uVar6 < 3) {
          S_s__04d__02d__02d_txt
                    (&DAT_1400b2470,0,s__Connection__Protocol_size_error_140093c60,cVar1,uVar6,uVar2
                    );
          goto code_r0x00014001d3c0;
        }
        if (uVar4 < uVar6) {
          if (iVar3 < 1) {
            return 1;
          }
          if (uVar4 == 0) {
            return 1;
          }
          if (0x80000 - iVar3 < (int)uVar4) {
            return 1;
          }
          memcpy(_Dst,(void *)(lVar5 + (longlong)_Dst),(ulonglong)uVar4);
          return 1;
        }
        (**(code **)(param_1 + 0x100020))(uVar2,(void *)(lVar5 + (longlong)_Dst),uVar6);
        *(int *)(param_1 + 0x80018) = *(int *)(param_1 + 0x80018) - uVar6;
        uVar4 = *(uint *)(param_1 + 0x80018);
        if ((int)uVar4 < 1) {
          return 1;
        }
        iVar3 = iVar3 + uVar6;
      } while( true );
    }
  }
  return 1;
}



// ==== ds_send_path in ds_send_path @ 14001d5b7 ====

undefined8 ds_send_path(longlong param_1)

{
  int iVar1;
  char *buf;
  int iVar2;
  
  EnterCriticalSection((LPCRITICAL_SECTION)(param_1 + 0x100030));
  iVar1 = *(int *)(param_1 + 0x10001c);
  if (0 < iVar1) {
    iVar2 = 0;
    do {
      buf = (char *)((longlong)iVar2 + param_1 + 0x8001c);
      iVar1 = send(*(SOCKET *)(param_1 + 0x10),buf,iVar1,0);
      if (iVar1 == -1) {
        iVar1 = WSAGetLastError();
        if (iVar1 != 0x2733) {
          iVar1 = WSAGetLastError();
          S_s__04d__02d__02d_txt
                    (&DAT_1400b2470,0,s__Connection__send___failed_with_e_140093d08,iVar1);
          if (*(SOCKET *)(param_1 + 0x10) != 0xffffffffffffffff) {
            closesocket(*(SOCKET *)(param_1 + 0x10));
            *(undefined8 *)(param_1 + 0x10) = 0xffffffffffffffff;
          }
          LeaveCriticalSection((LPCRITICAL_SECTION)(param_1 + 0x100030));
          return 0;
        }
        memcpy((void *)(param_1 + 0x8001c),buf,(longlong)*(int *)(param_1 + 0x10001c));
        break;
      }
      *(int *)(param_1 + 0x10001c) = *(int *)(param_1 + 0x10001c) - iVar1;
      iVar2 = iVar2 + iVar1;
      iVar1 = *(int *)(param_1 + 0x10001c);
    } while (0 < iVar1);
  }
  LeaveCriticalSection((LPCRITICAL_SECTION)(param_1 + 0x100030));
  return 1;
}



