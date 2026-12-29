// ==== live_WSARecv_path in FUN_140077e20 @ 140077e20 (site 140077fd0) ====

/* WARNING: Function: __security_check_cookie replaced with injection: security_check_cookie */

void FUN_140077e20(longlong param_1,longlong *param_2,undefined8 *param_3,undefined4 param_4,
                  undefined8 *param_5,ulonglong param_6)

{
  longlong *plVar1;
  undefined4 uVar2;
  undefined4 uVar3;
  undefined4 uVar4;
  undefined8 uVar5;
  longlong lVar6;
  int iVar7;
  int iVar8;
  undefined8 *puVar9;
  longlong *plVar10;
  int *piVar11;
  longlong *plVar12;
  undefined1 auStack_d8 [32];
  undefined4 *local_b8;
  undefined8 *local_b0;
  undefined8 local_a8;
  undefined4 local_88 [2];
  ulonglong local_80;
  undefined4 local_78 [2];
  undefined8 local_70;
  longlong local_68;
  ulonglong local_48;
  
  local_48 = DAT_1400b2080 ^ (ulonglong)auStack_d8;
  local_80 = param_6;
  local_88[0] = param_4;
  puVar9 = (undefined8 *)FUN_14006df60(0xb8,param_5 + 2);
  plVar1 = (longlong *)param_2[3];
  plVar10 = (longlong *)0x0;
  plVar12 = plVar10;
  if (plVar1 != (longlong *)0x0) {
    plVar10 = (longlong *)param_2[2];
    LOCK();
    *(int *)((longlong)plVar1 + 0xc) = *(int *)((longlong)plVar1 + 0xc) + 1;
    UNLOCK();
    plVar12 = plVar1;
  }
  lVar6 = param_2[1];
  puVar9[4] = 0;
  puVar9[5] = FUN_140078710;
  *puVar9 = 0;
  puVar9[1] = 0;
  puVar9[2] = 0;
  puVar9[3] = 0;
  *(undefined4 *)(puVar9 + 6) = 0;
  *(char *)(puVar9 + 7) = (char)lVar6;
  puVar9[8] = 0;
  puVar9[9] = 0;
  if (plVar12 == (longlong *)0x0) {
    piVar11 = (int *)0xc;
  }
  else {
    puVar9[8] = plVar10;
    puVar9[9] = plVar12;
    piVar11 = (int *)((longlong)plVar12 + 0xc);
    LOCK();
    *piVar11 = *piVar11 + 1;
    UNLOCK();
  }
  uVar5 = param_3[1];
  puVar9[10] = *param_3;
  puVar9[0xb] = uVar5;
  uVar5 = param_5[1];
  puVar9[0xc] = *param_5;
  puVar9[0xd] = uVar5;
  uVar2 = *(undefined4 *)((longlong)param_5 + 0x14);
  uVar3 = *(undefined4 *)(param_5 + 3);
  uVar4 = *(undefined4 *)((longlong)param_5 + 0x1c);
  *(undefined4 *)(puVar9 + 0xe) = *(undefined4 *)(param_5 + 2);
  *(undefined4 *)((longlong)puVar9 + 0x74) = uVar2;
  *(undefined4 *)(puVar9 + 0xf) = uVar3;
  *(undefined4 *)((longlong)puVar9 + 0x7c) = uVar4;
  FUN_1400738c0(puVar9 + 0x10,FUN_140078710,0,local_80);
  if (plVar12 != (longlong *)0x0) {
    LOCK();
    iVar7 = *piVar11;
    *piVar11 = *piVar11 + -1;
    UNLOCK();
    if (iVar7 == 1) {
      (**(code **)(*plVar12 + 8))(plVar12);
    }
  }
  local_70 = *param_3;
  local_78[0] = *(undefined4 *)(param_3 + 1);
  local_68 = param_3[1];
  if (((*(byte *)(param_2 + 1) & 0x10) == 0) || (local_68 != 0)) {
    LOCK();
    piVar11 = (int *)(*(longlong *)(param_1 + 8) + 0x30);
    *piVar11 = *piVar11 + 1;
    UNLOCK();
    if (*param_2 == -1) {
      FUN_14006e480(*(undefined8 *)(param_1 + 8),puVar9,0x2719,0);
    }
    else {
      local_80 = local_80 & 0xffffffff00000000;
      local_a8 = 0;
      local_b8 = local_88;
      local_b0 = puVar9;
      iVar7 = WSARecv(*param_2,local_78,1,&local_80);
      iVar8 = WSAGetLastError();
      if (iVar8 == 0x40) {
        iVar8 = 0x2746;
      }
      else if (iVar8 == 0x4d2) {
        iVar8 = 0x274d;
      }
      if ((iVar7 == 0) || (iVar8 == 0x3e5)) {
        FUN_14006e3f0(*(undefined8 *)(param_1 + 8),puVar9);
      }
      else {
        FUN_14006e480(*(undefined8 *)(param_1 + 8),puVar9,iVar8,local_80 & 0xffffffff);
      }
    }
  }
  else {
    LOCK();
    piVar11 = (int *)(*(longlong *)(param_1 + 8) + 0x30);
    *piVar11 = *piVar11 + 1;
    UNLOCK();
    FUN_14006e480(*(undefined8 *)(param_1 + 8),puVar9,0,0);
  }
  return;
}



// ==== live_WSASendWrapper_caller in FUN_14006f270 @ 14006f270 (site 14006f544) ====

/* WARNING: Function: __security_check_cookie replaced with injection: security_check_cookie */
/* WARNING: Removing unreachable block (ram,0x00014006f54f) */
/* WARNING: Removing unreachable block (ram,0x00014006f552) */

void FUN_14006f270(longlong param_1,ulonglong param_2,undefined8 param_3)

{
  undefined8 *puVar1;
  longlong lVar2;
  LPOVERLAPPED p_Var3;
  bool bVar4;
  bool bVar5;
  char cVar6;
  char cVar7;
  BOOL BVar8;
  longlong *plVar9;
  undefined8 *puVar10;
  LPOVERLAPPED lpOverlapped;
  undefined1 *puVar11;
  undefined1 auStack_a8 [32];
  undefined8 *local_88;
  undefined8 local_78;
  undefined8 uStack_70;
  undefined8 local_68;
  undefined1 local_60 [8];
  LPOVERLAPPED local_58;
  undefined1 *puStack_50;
  ulonglong local_48;
  
  local_48 = DAT_1400b2080 ^ (ulonglong)auStack_a8;
  local_58 = (LPOVERLAPPED)0x0;
  puStack_50 = (undefined1 *)0x0;
  if (*(ulonglong *)(param_1 + 0x98) != 0) {
    plVar9 = (longlong *)
             (*(longlong *)(param_1 + 0x90) + (param_2 % *(ulonglong *)(param_1 + 0x98)) * 0x10);
    puVar1 = (undefined8 *)*plVar9;
    if (puVar1 != *(undefined8 **)(param_1 + 0x70)) {
      for (; (puVar1 != *(undefined8 **)plVar9[1] && (puVar1[2] != param_2));
          puVar1 = (undefined8 *)*puVar1) {
      }
    }
  }
  cVar6 = S_list_too_long(param_1 + 0x68,0,&local_58,param_3);
  if (*(ulonglong *)(param_1 + 0xd0) == 0) {
LAB_14006f350:
    puVar10 = *(undefined8 **)(param_1 + 0xa8);
  }
  else {
    plVar9 = (longlong *)
             (*(longlong *)(param_1 + 200) + (param_2 % *(ulonglong *)(param_1 + 0xd0)) * 0x10);
    puVar1 = (undefined8 *)*plVar9;
    puVar10 = *(undefined8 **)(param_1 + 0xa8);
    if (puVar1 != puVar10) {
      for (puVar10 = puVar1; puVar10 != *(undefined8 **)plVar9[1]; puVar10 = (undefined8 *)*puVar10)
      {
        if (puVar10[2] == param_2) goto LAB_14006f357;
      }
      goto LAB_14006f350;
    }
  }
LAB_14006f357:
  cVar7 = S_list_too_long(param_1 + 0xa0,puVar10,&local_58,param_3);
  if ((cVar7 != '\0') || (bVar4 = false, cVar6 != '\0')) {
    bVar4 = true;
  }
  if (*(ulonglong *)(param_1 + 0x108) == 0) {
LAB_14006f3c3:
    puVar10 = *(undefined8 **)(param_1 + 0xe0);
  }
  else {
    plVar9 = (longlong *)
             (*(longlong *)(param_1 + 0x100) + (param_2 % *(ulonglong *)(param_1 + 0x108)) * 0x10);
    puVar1 = (undefined8 *)*plVar9;
    puVar10 = *(undefined8 **)(param_1 + 0xe0);
    if (puVar1 != puVar10) {
      for (puVar10 = puVar1; puVar10 != *(undefined8 **)plVar9[1]; puVar10 = (undefined8 *)*puVar10)
      {
        if (puVar10[2] == param_2) goto LAB_14006f3c7;
      }
      goto LAB_14006f3c3;
    }
  }
LAB_14006f3c7:
  cVar6 = S_list_too_long(param_1 + 0xd8,puVar10,&local_58,param_3);
  if ((cVar6 != '\0') || (bVar5 = false, bVar4)) {
    bVar5 = true;
  }
  if (*(ulonglong *)(param_1 + 0x140) != 0) {
    plVar9 = (longlong *)
             (*(longlong *)(param_1 + 0x138) + (param_2 % *(ulonglong *)(param_1 + 0x140)) * 0x10);
    puVar1 = (undefined8 *)*plVar9;
    puVar10 = *(undefined8 **)(param_1 + 0x118);
    if (puVar1 == puVar10) goto LAB_14006f432;
    for (puVar10 = puVar1; puVar10 != *(undefined8 **)plVar9[1]; puVar10 = (undefined8 *)*puVar10) {
      if (puVar10[2] == param_2) goto LAB_14006f432;
    }
  }
  puVar10 = *(undefined8 **)(param_1 + 0x118);
LAB_14006f432:
  cVar6 = S_list_too_long(param_1 + 0x110,puVar10,&local_58,param_3);
  if ((cVar6 != '\0') || (bVar5)) {
    bVar4 = true;
  }
  else {
    bVar4 = false;
  }
  if (local_58 != (LPOVERLAPPED)0x0) {
    lVar2 = *(longlong *)(param_1 + 0x28);
    lpOverlapped = local_58;
    puVar11 = puStack_50;
    do {
      p_Var3 = (LPOVERLAPPED)lpOverlapped[1].Internal;
      if (p_Var3 == (LPOVERLAPPED)0x0) {
        puVar11 = (undefined1 *)0;
      }
      lpOverlapped[1].Internal = 0;
      lpOverlapped[1].u.s.Offset = 1;
      BVar8 = PostQueuedCompletionStatus(*(HANDLE *)(lVar2 + 0x28),0,0,lpOverlapped);
      if (BVar8 == 0) {
        EnterCriticalSection((LPCRITICAL_SECTION)(lVar2 + 0x60));
        lpOverlapped[1].Internal = 0;
        if (*(longlong *)(lVar2 + 0x98) == 0) {
          *(LPOVERLAPPED *)(lVar2 + 0x90) = lpOverlapped;
        }
        else {
          *(LPOVERLAPPED *)(*(longlong *)(lVar2 + 0x98) + 0x20) = lpOverlapped;
        }
        *(LPOVERLAPPED *)(lVar2 + 0x98) = lpOverlapped;
        if (p_Var3 != (LPOVERLAPPED)0x0) {
          lpOverlapped[1].Internal = (ULONG_PTR)p_Var3;
          *(undefined1 **)(lVar2 + 0x98) = puVar11;
        }
        LOCK();
        *(undefined4 *)(lVar2 + 0x58) = 1;
        UNLOCK();
        LeaveCriticalSection((LPCRITICAL_SECTION)(lVar2 + 0x60));
        break;
      }
      lpOverlapped = p_Var3;
    } while (p_Var3 != (LPOVERLAPPED)0x0);
  }
  if (bVar4) {
    local_60[0] = 0;
    puStack_50 = local_60;
    local_58 = (LPOVERLAPPED)CONCAT44(local_58._4_4_,1);
    local_78 = 0;
    uStack_70 = 0;
    local_68 = 0;
    local_88 = &local_78;
    ws2_32_WSASend(*(undefined8 *)(param_1 + 0x60),&local_58);
  }
  return;
}



// ==== live_WSASend_2 in FUN_140078050 @ 140078050 (site 1400781e2) ====

/* WARNING: Function: __security_check_cookie replaced with injection: security_check_cookie */

void FUN_140078050(longlong param_1,longlong *param_2,undefined8 *param_3,undefined4 param_4,
                  undefined8 *param_5,ulonglong param_6)

{
  longlong *plVar1;
  undefined4 uVar2;
  undefined4 uVar3;
  undefined4 uVar4;
  undefined8 uVar5;
  int iVar6;
  int iVar7;
  undefined8 *puVar8;
  longlong *plVar9;
  longlong *plVar10;
  int *piVar11;
  undefined1 auStack_d8 [32];
  undefined4 local_b8;
  undefined8 *local_b0;
  undefined8 local_a8;
  undefined4 local_98;
  ulonglong local_80;
  undefined4 local_78 [2];
  undefined8 local_70;
  longlong local_68;
  ulonglong local_48;
  
  local_48 = DAT_1400b2080 ^ (ulonglong)auStack_d8;
  local_80 = param_6;
  local_98 = param_4;
  puVar8 = (undefined8 *)FUN_14006df60(0xb0);
  plVar1 = (longlong *)param_2[3];
  plVar9 = (longlong *)0x0;
  plVar10 = plVar9;
  if (plVar1 != (longlong *)0x0) {
    plVar9 = (longlong *)param_2[2];
    LOCK();
    *(int *)((longlong)plVar1 + 0xc) = *(int *)((longlong)plVar1 + 0xc) + 1;
    UNLOCK();
    plVar10 = plVar1;
  }
  puVar8[4] = 0;
  puVar8[5] = FUN_140078490;
  *puVar8 = 0;
  puVar8[1] = 0;
  puVar8[2] = 0;
  puVar8[3] = 0;
  *(undefined4 *)(puVar8 + 6) = 0;
  puVar8[7] = 0;
  puVar8[8] = 0;
  if (plVar10 == (longlong *)0x0) {
    piVar11 = (int *)0xc;
  }
  else {
    puVar8[7] = plVar9;
    puVar8[8] = plVar10;
    piVar11 = (int *)((longlong)plVar10 + 0xc);
    LOCK();
    *piVar11 = *piVar11 + 1;
    UNLOCK();
  }
  uVar5 = param_3[1];
  puVar8[9] = *param_3;
  puVar8[10] = uVar5;
  uVar5 = param_5[1];
  puVar8[0xb] = *param_5;
  puVar8[0xc] = uVar5;
  uVar2 = *(undefined4 *)((longlong)param_5 + 0x14);
  uVar3 = *(undefined4 *)(param_5 + 3);
  uVar4 = *(undefined4 *)((longlong)param_5 + 0x1c);
  *(undefined4 *)(puVar8 + 0xd) = *(undefined4 *)(param_5 + 2);
  *(undefined4 *)((longlong)puVar8 + 0x6c) = uVar2;
  *(undefined4 *)(puVar8 + 0xe) = uVar3;
  *(undefined4 *)((longlong)puVar8 + 0x74) = uVar4;
  FUN_1400738c0(puVar8 + 0xf);
  if (plVar10 != (longlong *)0x0) {
    LOCK();
    iVar6 = *piVar11;
    *piVar11 = *piVar11 + -1;
    UNLOCK();
    if (iVar6 == 1) {
      (**(code **)(*plVar10 + 8))(plVar10);
    }
  }
  local_68 = param_3[1];
  local_70 = *param_3;
  local_78[0] = (undefined4)local_68;
  if (((*(byte *)(param_2 + 1) & 0x10) == 0) || (local_68 != 0)) {
    LOCK();
    piVar11 = (int *)(*(longlong *)(param_1 + 8) + 0x30);
    *piVar11 = *piVar11 + 1;
    UNLOCK();
    if (*param_2 == -1) {
      FUN_14006e480(*(undefined8 *)(param_1 + 8),puVar8,0x2719,0);
    }
    else {
      local_80 = local_80 & 0xffffffff00000000;
      local_a8 = 0;
      local_b8 = local_98;
      local_b0 = puVar8;
      iVar6 = WSASend(*param_2,local_78,1,&local_80);
      iVar7 = WSAGetLastError();
      if (iVar7 == 0x4d2) {
        iVar7 = 0x274d;
      }
      if ((iVar6 == 0) || (iVar7 == 0x3e5)) {
        FUN_14006e3f0(*(undefined8 *)(param_1 + 8),puVar8);
      }
      else {
        FUN_14006e480(*(undefined8 *)(param_1 + 8),puVar8,iVar7,local_80 & 0xffffffff);
      }
    }
  }
  else {
    LOCK();
    piVar11 = (int *)(*(longlong *)(param_1 + 8) + 0x30);
    *piVar11 = *piVar11 + 1;
    UNLOCK();
    FUN_14006e480(*(undefined8 *)(param_1 + 8),puVar8,0,0);
  }
  return;
}



