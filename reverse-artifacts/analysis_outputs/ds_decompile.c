// ==== GDReqArcaBattleGuildJoinSelect @ 1400095ab (site 1400095ab) ====

void GD_GDReqArcaBattleGuildJoinSelect(void)

{
  undefined4 unaff_ESI;
  
  FUN_140066d20(1,s__ArcaBattle__Error_GDReqArcaBatt_14008f2f0,unaff_ESI);
  return;
}



// ==== GDReqArcaBattleGuildJoin @ 1400097a6 (site 1400097a6) ====

void GD_GDReqArcaBattleGuildJoin(void)

{
  undefined4 unaff_EBP;
  
  FUN_140066d20(1,s__ArcaBattle__Error_GDReqArcaBatt_14008f460,unaff_EBP);
  return;
}



// ==== GDReqArcaBattleGuildMemberJoin @ 140009996 (site 140009996) ====

void GD_GDReqArcaBattleGuildMemberJoin(void)

{
  undefined4 unaff_EBP;
  
  FUN_140066d20(1,s__ArcaBattle__Error_GDReqArcaBatt_14008f580,unaff_EBP);
  return;
}



// ==== GDReqArcaBattleEnter @ 140009b83 (site 140009b83) ====

void GD_GDReqArcaBattleEnter(void)

{
  undefined4 unaff_EBP;
  
  FUN_140066d20(1,s__ArcaBattle__Error_GDReqArcaBatt_14008f6c0,unaff_EBP);
  return;
}



// ==== GDReqArcaBattleInfo @ 140009d90 (site 140009d90) ====

/* WARNING: Function: __chkstk replaced with injection: alloca_probe */

void GD_GDReqArcaBattleInfo
               (undefined8 param_1,undefined8 param_2,undefined8 param_3,undefined8 param_4)

{
  errno_t eVar1;
  undefined8 *puVar2;
  size_t sVar3;
  longlong lVar4;
  int iVar5;
  undefined8 in_stack_000000d0;
  undefined8 uStack00000000000000e0;
  char *pcStack00000000000000f8;
  undefined8 uStack0000000000000100;
  undefined8 uStack0000000000000108;
  __time64_t _Stack_2780;
  char acStack_2778 [32];
  tm tStack_2758;
  CHAR aCStack_2730 [9];
  undefined1 auStack_2727 [5111];
  undefined1 auStack_1330 [4912];
  
  pcStack00000000000000f8 = s__ArcaBattle__Error_GDReqArcaBatt_14008f7e0;
  uStack00000000000000e0 = in_stack_000000d0;
  uStack0000000000000100 = param_3;
  uStack0000000000000108 = param_4;
  _time64(&_Stack_2780);
  eVar1 = _localtime64_s(&tStack_2758,&_Stack_2780);
  if (eVar1 == 0) {
    eVar1 = asctime_s(acStack_2778,0x20,&tStack_2758);
    if (eVar1 == 0) {
      puVar2 = (undefined8 *)FUN_140004bc0();
      __stdio_common_vsprintf_s
                (*puVar2,auStack_1330,0x1400,pcStack00000000000000f8,0,&stack0x00000100);
      memset(aCStack_2730,0,0x1400);
      wsprintfA(aCStack_2730,s___8s__s_14009fe08);
      sVar3 = strlen(aCStack_2730);
      EnterCriticalSection((LPCRITICAL_SECTION)&DAT_1400b4408);
      lVar4 = (longlong)DAT_1400b4378;
      memset(&DAT_1400b28a8 + lVar4 * 0xb0,0,0xaa);
      iVar5 = (int)sVar3;
      if (0xa9 < iVar5) {
        iVar5 = 0xa9;
      }
      memcpy(&DAT_1400b28a8 + lVar4 * 0xb0,aCStack_2730,(longlong)iVar5);
      *(undefined4 *)(&DAT_1400b2954 + lVar4 * 0xb0) = 1;
      DAT_1400b4378 = DAT_1400b4378 + 1;
      if (0x26 < DAT_1400b4378) {
        DAT_1400b4378 = 0;
      }
      FUN_1400562f0(&DAT_1400b2470,0,&DAT_140098728,auStack_2727);
      LeaveCriticalSection((LPCRITICAL_SECTION)&DAT_1400b4408);
    }
  }
  return;
}



// ==== GDReqArcaBattleGuildGroupNum @ 14000a37c (site 14000a37c) ====

/* WARNING: Function: __chkstk replaced with injection: alloca_probe */

void GD_GDReqArcaBattleGuildGroupNum
               (undefined8 param_1,undefined8 param_2,undefined8 param_3,undefined8 param_4)

{
  errno_t eVar1;
  undefined8 *puVar2;
  size_t sVar3;
  longlong lVar4;
  int iVar5;
  undefined8 uStack0000000000000068;
  undefined8 in_stack_00000070;
  char *pcStack0000000000000088;
  undefined8 uStack0000000000000090;
  undefined8 uStack0000000000000098;
  __time64_t _Stack_27f0;
  char acStack_27e8 [32];
  tm tStack_27c8;
  CHAR aCStack_27a0 [9];
  undefined1 auStack_2797 [5111];
  undefined1 auStack_13a0 [5024];
  
  pcStack0000000000000088 = s__ArcaBattle__Error_GDReqArcaBatt_14008f920;
  uStack0000000000000068 = 0x140066d3a;
  uStack0000000000000090 = param_3;
  uStack0000000000000098 = param_4;
  _time64(&_Stack_27f0);
  eVar1 = _localtime64_s(&tStack_27c8,&_Stack_27f0);
  if (eVar1 == 0) {
    eVar1 = asctime_s(acStack_27e8,0x20,&tStack_27c8);
    if (eVar1 == 0) {
      uStack0000000000000068 = in_stack_00000070;
      puVar2 = (undefined8 *)FUN_140004bc0();
      __stdio_common_vsprintf_s
                (*puVar2,auStack_13a0,0x1400,pcStack0000000000000088,0,&stack0x00000090);
      memset(aCStack_27a0,0,0x1400);
      wsprintfA(aCStack_27a0,s___8s__s_14009fe08);
      sVar3 = strlen(aCStack_27a0);
      EnterCriticalSection((LPCRITICAL_SECTION)&DAT_1400b4408);
      lVar4 = (longlong)DAT_1400b4378;
      memset(&DAT_1400b28a8 + lVar4 * 0xb0,0,0xaa);
      iVar5 = (int)sVar3;
      if (0xa9 < iVar5) {
        iVar5 = 0xa9;
      }
      memcpy(&DAT_1400b28a8 + lVar4 * 0xb0,aCStack_27a0,(longlong)iVar5);
      *(undefined4 *)(&DAT_1400b2954 + lVar4 * 0xb0) = 1;
      DAT_1400b4378 = DAT_1400b4378 + 1;
      if (0x26 < DAT_1400b4378) {
        DAT_1400b4378 = 0;
      }
      FUN_1400562f0(&DAT_1400b2470,0,&DAT_140098728,auStack_2797);
      LeaveCriticalSection((LPCRITICAL_SECTION)&DAT_1400b4408);
    }
  }
  return;
}



// ==== GDReqArcaBattleInfoDelete @ 14000a450 (site 14000a507) ====

void GDReqArcaBattleInfoDelete(undefined8 param_1,undefined8 param_2,int param_3)

{
  char cVar1;
  short sVar2;
  longlong lVar3;
  
  lVar3 = (longlong)param_3 * 0x2214c8;
  cVar1 = FUN_140061e40(&DAT_1401b6790 + lVar3,s_WZ_ArcaBattleInfoDelete_14008fb28);
  if (cVar1 == '\0') {
    SQLCloseCursor();
    SQLFreeStmt(*(undefined8 *)(&DAT_1401b67a8 + lVar3),2);
    FUN_140066d20(1,s_error_L3____ArcaBattle__DBDelete_14008fb40,
                  s_D__GitHub_MuOnline_MultiVersion__14008f370,0x18c);
  }
  else {
    sVar2 = SQLFetch(*(undefined8 *)(&DAT_1401b67a8 + lVar3));
    if (sVar2 != 100) {
      atoi(&DAT_1401b73d2 + lVar3);
      SQLCloseCursor(*(undefined8 *)(&DAT_1401b67a8 + lVar3));
                    /* WARNING: Could not recover jumptable at 0x00014000a551. Too many branches */
                    /* WARNING: Treating indirect jump as call */
      SQLFreeStmt(*(undefined8 *)(&DAT_1401b67a8 + lVar3),2);
      return;
    }
    SQLCloseCursor(*(undefined8 *)(&DAT_1401b67a8 + lVar3));
    SQLFreeStmt(*(undefined8 *)(&DAT_1401b67a8 + lVar3),2);
    FUN_140066d20(1,s_error_L3____ArcaBattle__DBDelete_14008fb78,100,
                  s_D__GitHub_MuOnline_MultiVersion__14008f370,0x194);
  }
  FUN_140066d20(1,s__ArcaBattle__Error_GDReqArcaBatt_14008faf8);
  return;
}



// ==== GDReqArcaBattleJoinMemberUnder @ 14000a880 (site 14000a8b2) ====

void GDReqArcaBattleJoinMemberUnder(ulonglong param_1,longlong param_2,undefined4 param_3)

{
  char cVar1;
  longlong lVar2;
  undefined4 uVar3;
  ulonglong local_res8;
  undefined1 local_98;
  undefined4 local_97;
  undefined1 local_93;
  undefined4 local_92;
  undefined1 local_8e;
  undefined8 local_8d;
  undefined2 local_85;
  undefined8 local_83;
  undefined2 local_7b;
  undefined8 local_79;
  undefined2 local_71;
  undefined8 local_6f;
  undefined2 local_67;
  undefined8 local_65;
  undefined2 local_5d;
  undefined8 local_5b;
  undefined2 local_53;
  undefined8 local_48;
  undefined2 local_40;
  undefined8 local_3e;
  undefined2 local_36;
  undefined8 local_34;
  undefined2 local_2c;
  undefined8 local_2a;
  undefined2 local_22;
  undefined8 local_20;
  undefined2 local_18;
  undefined8 local_16;
  undefined2 local_e;
  
  local_res8 = param_1 & 0xffffffffffffff00;
  cVar1 = FUN_14000a9e0(param_1,&local_48,&local_res8,param_3);
  if (cVar1 == '\0') {
    FUN_140066d20(1,s__ArcaBattle__Error_GDReqArcaBatt_14008fce0);
    return;
  }
  uVar3 = 0x47;
  local_8e = (undefined1)local_res8;
  local_85 = local_40;
  local_8d = local_48;
  local_7b = local_36;
  local_83 = local_3e;
  local_71 = local_2c;
  local_79 = local_34;
  local_67 = local_22;
  local_6f = local_2a;
  lVar2 = 0;
  local_5d = local_18;
  local_65 = local_20;
  local_53 = local_e;
  local_98 = 0x38;
  local_93 = 0xf9;
  local_92 = 0xf80042;
  local_97 = 0x47;
  local_5b = local_16;
  do {
    if (((((uint)(&DAT_142e71c08)[lVar2 * 0x1e] < 0x14) && ((&DAT_142e71c0c)[lVar2 * 0x1e] != 0)) &&
        ((&DAT_142e71c30)[lVar2 * 0xf] != 0)) &&
       ((&DAT_142e71c6e)[lVar2 * 0x3c] == *(short *)(param_2 + 10))) {
      FUN_1400772f0((&DAT_142e71c30)[lVar2 * 0xf],&local_98,uVar3);
      uVar3 = local_97;
    }
    lVar2 = lVar2 + 1;
  } while (lVar2 != 0x14);
  return;
}



// ==== GDReqABLessGuildMemberCancel @ 14000ac90 (site 14000ad0f) ====

void GDReqABLessGuildMemberCancel(ulonglong param_1,longlong param_2,undefined4 param_3)

{
  char cVar1;
  longlong lVar2;
  ulonglong local_res8;
  undefined1 local_58;
  undefined4 local_57;
  undefined1 local_53;
  undefined4 local_52;
  undefined1 local_4e;
  undefined8 local_4d;
  undefined1 local_45;
  undefined8 local_44;
  undefined1 local_3c;
  undefined8 local_3b;
  undefined1 local_33;
  undefined8 local_32;
  undefined1 local_2a;
  undefined8 local_29;
  undefined1 local_21;
  undefined8 local_20;
  undefined1 local_18;
  
  local_58 = 0x38;
  local_53 = 0xf9;
  local_4d = 0;
  local_45 = 0;
  local_44 = 0;
  local_3c = 0;
  local_3b = 0;
  local_33 = 0;
  local_32 = 0;
  local_2a = 0;
  local_29 = 0;
  local_21 = 0;
  local_20 = 0;
  local_18 = 0;
  local_52 = 0xf80044;
  local_57 = 0x41;
  local_res8 = param_1 & 0xffffffffffffff00;
  cVar1 = FUN_14000adb0(0,&local_4d,*(undefined1 *)(param_2 + 10),&local_res8,param_3);
  if (cVar1 == '\0') {
    FUN_140066d20(1,s__ArcaBattle__Error_GDReqABLessGu_14008fe48);
    return;
  }
  lVar2 = 0;
  local_4e = (undefined1)local_res8;
  do {
    if (((((uint)(&DAT_142e71c08)[lVar2 * 0x1e] < 0x14) && ((&DAT_142e71c0c)[lVar2 * 0x1e] != 0)) &&
        ((&DAT_142e71c30)[lVar2 * 0xf] != 0)) &&
       ((&DAT_142e71c6e)[lVar2 * 0x3c] == *(short *)(param_2 + 0xc))) {
      FUN_1400772f0((&DAT_142e71c30)[lVar2 * 0xf],&local_58,local_57);
    }
    lVar2 = lVar2 + 1;
  } while (lVar2 != 0x14);
  return;
}



// ==== GDReqRegisteredMemberCnt @ 14000b3a1 (site 14000b3a1) ====

/* WARNING: Function: __chkstk replaced with injection: alloca_probe */

void GD_GDReqRegisteredMemberCnt
               (undefined8 param_1,undefined8 param_2,undefined8 param_3,undefined8 param_4)

{
  errno_t eVar1;
  undefined8 *puVar2;
  size_t sVar3;
  longlong lVar4;
  int iVar5;
  undefined8 uStack0000000000000058;
  undefined8 in_stack_00000060;
  char *pcStack0000000000000078;
  undefined8 uStack0000000000000080;
  undefined8 uStack0000000000000088;
  __time64_t _Stack_2800;
  char acStack_27f8 [32];
  tm tStack_27d8;
  CHAR aCStack_27b0 [9];
  undefined1 auStack_27a7 [5111];
  undefined1 auStack_13b0 [5040];
  
  pcStack0000000000000078 = s__ArcaBattle__Error_GDReqRegister_140090028;
  uStack0000000000000058 = 0x140066d3a;
  uStack0000000000000080 = param_3;
  uStack0000000000000088 = param_4;
  _time64(&_Stack_2800);
  eVar1 = _localtime64_s(&tStack_27d8,&_Stack_2800);
  if (eVar1 == 0) {
    eVar1 = asctime_s(acStack_27f8,0x20,&tStack_27d8);
    if (eVar1 == 0) {
      uStack0000000000000058 = in_stack_00000060;
      puVar2 = (undefined8 *)FUN_140004bc0();
      __stdio_common_vsprintf_s
                (*puVar2,auStack_13b0,0x1400,pcStack0000000000000078,0,&stack0x00000080);
      memset(aCStack_27b0,0,0x1400);
      wsprintfA(aCStack_27b0,s___8s__s_14009fe08);
      sVar3 = strlen(aCStack_27b0);
      EnterCriticalSection((LPCRITICAL_SECTION)&DAT_1400b4408);
      lVar4 = (longlong)DAT_1400b4378;
      memset(&DAT_1400b28a8 + lVar4 * 0xb0,0,0xaa);
      iVar5 = (int)sVar3;
      if (0xa9 < iVar5) {
        iVar5 = 0xa9;
      }
      memcpy(&DAT_1400b28a8 + lVar4 * 0xb0,aCStack_27b0,(longlong)iVar5);
      *(undefined4 *)(&DAT_1400b2954 + lVar4 * 0xb0) = 1;
      DAT_1400b4378 = DAT_1400b4378 + 1;
      if (0x26 < DAT_1400b4378) {
        DAT_1400b4378 = 0;
      }
      FUN_1400562f0(&DAT_1400b2470,0,&DAT_140098728,auStack_27a7);
      LeaveCriticalSection((LPCRITICAL_SECTION)&DAT_1400b4408);
    }
  }
  return;
}



// ==== GDReqArcaBattleMarkReg @ 14000b78d (site 14000b78d) ====

void GD_GDReqArcaBattleMarkReg(void)

{
  longlong unaff_RSI;
  longlong unaff_R12;
  longlong unaff_R15;
  undefined1 in_stack_00000030;
  undefined4 uStack0000000000000031;
  undefined1 uStack0000000000000035;
  undefined4 uStack0000000000000036;
  undefined2 uStack000000000000003a;
  undefined1 uStack000000000000003c;
  
  FUN_140066d20(1,s__ArcaBattle__Error_GDReqArcaBatt_140090150);
  uStack000000000000003a = *(undefined2 *)(unaff_RSI + 10);
  in_stack_00000030 = 0x38;
  uStack0000000000000035 = 0xf9;
  uStack0000000000000036 = 0xf80050;
  uStack0000000000000031 = 0xe;
  uStack000000000000003c = 0;
  FUN_1400772f0(*(undefined8 *)(unaff_R15 * 0x78 + 0x2e71c30 + unaff_R12),&stack0x00000030,0xe);
  return;
}



// ==== GDReqArcaBattleMarkRegDel @ 14000bdc6 (site 14000bdc6) ====

/* WARNING: Function: __chkstk replaced with injection: alloca_probe */

void GD_GDReqArcaBattleMarkRegDel
               (undefined8 param_1,undefined8 param_2,undefined8 param_3,undefined8 param_4)

{
  errno_t eVar1;
  undefined8 *puVar2;
  size_t sVar3;
  longlong lVar4;
  int iVar5;
  undefined8 uStack0000000000000048;
  undefined8 in_stack_00000050;
  char *pcStack0000000000000068;
  undefined8 uStack0000000000000070;
  undefined8 uStack0000000000000078;
  __time64_t _Stack_2810;
  char acStack_2808 [32];
  tm tStack_27e8;
  CHAR aCStack_27c0 [9];
  undefined1 auStack_27b7 [5111];
  undefined1 auStack_13c0 [5056];
  
  pcStack0000000000000068 = s__ArcaBattle__Error_GDReqArcaBatt_140090330;
  uStack0000000000000048 = 0x140066d3a;
  uStack0000000000000070 = param_3;
  uStack0000000000000078 = param_4;
  _time64(&_Stack_2810);
  eVar1 = _localtime64_s(&tStack_27e8,&_Stack_2810);
  if (eVar1 == 0) {
    eVar1 = asctime_s(acStack_2808,0x20,&tStack_27e8);
    if (eVar1 == 0) {
      uStack0000000000000048 = in_stack_00000050;
      puVar2 = (undefined8 *)FUN_140004bc0();
      __stdio_common_vsprintf_s
                (*puVar2,auStack_13c0,0x1400,pcStack0000000000000068,0,&stack0x00000070);
      memset(aCStack_27c0,0,0x1400);
      wsprintfA(aCStack_27c0,s___8s__s_14009fe08);
      sVar3 = strlen(aCStack_27c0);
      EnterCriticalSection((LPCRITICAL_SECTION)&DAT_1400b4408);
      lVar4 = (longlong)DAT_1400b4378;
      memset(&DAT_1400b28a8 + lVar4 * 0xb0,0,0xaa);
      iVar5 = (int)sVar3;
      if (0xa9 < iVar5) {
        iVar5 = 0xa9;
      }
      memcpy(&DAT_1400b28a8 + lVar4 * 0xb0,aCStack_27c0,(longlong)iVar5);
      *(undefined4 *)(&DAT_1400b2954 + lVar4 * 0xb0) = 1;
      DAT_1400b4378 = DAT_1400b4378 + 1;
      if (0x26 < DAT_1400b4378) {
        DAT_1400b4378 = 0;
      }
      FUN_1400562f0(&DAT_1400b2470,0,&DAT_140098728,auStack_27b7);
      LeaveCriticalSection((LPCRITICAL_SECTION)&DAT_1400b4408);
    }
  }
  return;
}



// ==== GDReqArcaBattleAllJoinUser @ 14000c440 (site 14000c4de) ====

/* WARNING: Function: __chkstk replaced with injection: alloca_probe */

void GDReqArcaBattleAllJoinUser(undefined8 param_1,ulonglong param_2,int param_3)

{
  undefined4 *puVar1;
  undefined4 uVar2;
  undefined4 uVar3;
  undefined4 uVar4;
  undefined8 uVar5;
  byte bVar6;
  char cVar7;
  undefined1 *_Dst;
  undefined8 *puVar8;
  uint uVar9;
  longlong lVar10;
  ulonglong uVar11;
  int iVar12;
  uint uVar13;
  ulonglong local_res10;
  undefined8 local_1608;
  undefined4 local_1600;
  undefined8 local_15fc [697];
  undefined8 uStack_30;
  
  uStack_30 = 0x14000c460;
  local_res10 = param_2;
  _Dst = (undefined1 *)thunk_FUN_14007f5fc(0x200000);
  memset(_Dst,0,0x200000);
  local_res10 = local_res10 & 0xffffffffffffff00;
  puVar8 = &local_1608;
  lVar10 = 200;
  do {
    *puVar8 = 0;
    *(undefined1 *)(puVar8 + 1) = 0;
    *(undefined4 *)((longlong)puVar8 + 0xc) = 0;
    puVar8[2] = 0;
    *(undefined2 *)(puVar8 + 3) = 0;
    *(undefined1 *)((longlong)puVar8 + 0x1a) = 0;
    puVar8 = (undefined8 *)((longlong)puVar8 + 0x1c);
    lVar10 = lVar10 + -1;
  } while (lVar10 != 0);
  cVar7 = FUN_14000c5b0(puVar8,&local_1608,&local_res10,param_3);
  if (cVar7 == '\x01') {
    iVar12 = 0xb;
    bVar6 = (byte)local_res10;
    uVar13 = (uint)(byte)local_res10;
    FUN_140066d20(0,s_WZ_ArcaBattleAllJoinUserSelect_C_140090660,uVar13);
    uVar11 = 0;
    if (bVar6 != 0) {
      do {
        lVar10 = uVar11 * 0x1c;
        uVar2 = *(undefined4 *)((longlong)&local_1608 + lVar10 + 4);
        uVar3 = (&local_1600)[uVar11 * 7];
        uVar4 = *(undefined4 *)((longlong)local_15fc + lVar10);
        puVar1 = (undefined4 *)(_Dst + iVar12);
        *puVar1 = *(undefined4 *)((longlong)&local_1608 + lVar10);
        puVar1[1] = uVar2;
        puVar1[2] = uVar3;
        puVar1[3] = uVar4;
        uVar5 = *(undefined8 *)((longlong)local_15fc + lVar10 + 8);
        *(undefined8 *)(_Dst + (longlong)iVar12 + 0xc) =
             *(undefined8 *)((longlong)local_15fc + lVar10);
        *(undefined8 *)((longlong)(_Dst + (longlong)iVar12 + 0xc) + 8) = uVar5;
        iVar12 = iVar12 + 0x1c;
        uVar9 = (int)uVar11 + 1;
        uVar11 = (ulonglong)uVar9;
      } while ((int)uVar9 < (int)uVar13);
    }
    *_Dst = 0x38;
    *(int *)(_Dst + 1) = iVar12;
    _Dst[5] = 0xf9;
    *(undefined4 *)(_Dst + 6) = 0xf800e5;
    _Dst[10] = bVar6;
    FUN_1400772f0((&DAT_142e71c30)[(longlong)param_3 * 0xf],_Dst,iVar12);
    FUN_140066d20(0,s_WZ_ArcaBattleAllJoinUserSelect_D_140090688,iVar12);
  }
  else {
    FUN_140066d20(1,s__ArcaBattle_Error___GDReqArcaBat_140090620,cVar7);
  }
  free(_Dst);
  return;
}



// ==== GDGlobalNoticeRecv @ 14002c747 (site 14002c747) ====

undefined8 GD_GDGlobalNoticeRecv(void)

{
  longlong unaff_RBP;
  undefined4 unaff_R15D;
  
  FUN_140066d20(unaff_R15D,s__GDGlobalNoticeRecv__CompleteArg_140094d60);
  if (*(void **)(unaff_RBP + 0xd0) != (void *)0x0) {
    free(*(void **)(unaff_RBP + 0xd0));
  }
  return 1;
}



// ==== GDPentagramJewelDeleteSaveRecv @ 14002ca32 (site 14002ca32) ====

undefined8 GD_GDPentagramJewelDeleteSaveRecv(void)

{
  undefined4 unaff_R15D;
  
  FUN_140066d20(unaff_R15D,s__GDPentagramJewelDeleteSaveRecv__14009e550);
  return 1;
}



// ==== GDReqMapSvrMsgMultiCastIndex @ 14002f820 (site 14002f820) ====

undefined8 GD_GDReqMapSvrMsgMultiCastIndex(void)

{
  longlong unaff_RBP;
  
  FUN_140066d20(1,s__GS_GDReqMapSvrMsgMultiCastIndex_140096150);
  if (*(void **)(unaff_RBP + 0xe0) != (void *)0x0) {
    free(*(void **)(unaff_RBP + 0xe0));
  }
  return 1;
}



// ==== GDEventEntryLimitSaveRecv @ 14004584e (site 14004584e) ====

void GD_GDEventEntryLimitSaveRecv(void)

{
  undefined8 *unaff_RSI;
  
  FUN_140066d20(1,s__GDEventEntryLimitSaveRecv__Even_140099030);
  SQLCloseCursor(*unaff_RSI);
                    /* WARNING: Could not recover jumptable at 0x00014004587f. Too many branches */
                    /* WARNING: Treating indirect jump as call */
  SQLFreeStmt(*unaff_RSI,2);
  return;
}



// ==== GDPersonalShopRenewalRegisterItemRecv @ 14005ffc0 (site 140060844) ====

/* WARNING: Globals starting with '_' overlap smaller symbols at the same address */

void GDPersonalShopRenewalRegisterItemRecv(undefined8 param_1,longlong param_2,int param_3)

{
  undefined *puVar1;
  uint uVar2;
  undefined4 uVar3;
  undefined4 uVar4;
  undefined8 uVar5;
  undefined8 uVar6;
  undefined8 uVar7;
  char cVar8;
  short sVar9;
  int iVar10;
  longlong lVar11;
  undefined8 uVar12;
  longlong lVar13;
  int iVar14;
  longlong lVar15;
  undefined8 extraout_XMM0_Qa;
  undefined8 in_stack_fffffffffffff448;
  undefined4 uVar16;
  undefined8 in_stack_fffffffffffff450;
  undefined4 uVar17;
  uint local_b88;
  undefined1 local_b84 [8];
  undefined1 auStack_b7c [8];
  undefined1 local_b74 [8];
  undefined1 auStack_b6c [8];
  undefined1 local_b64 [8];
  undefined1 auStack_b5c [8];
  undefined1 local_b54 [8];
  undefined1 auStack_b4c [8];
  undefined1 local_b44 [8];
  undefined1 auStack_b3c [8];
  undefined1 local_b34 [8];
  undefined1 auStack_b2c [8];
  undefined1 local_b24 [8];
  undefined8 uStack_b1c;
  undefined1 auStack_b14 [8];
  undefined4 uStack_b0c;
  undefined1 auStack_b08 [8];
  undefined8 uStack_b00;
  undefined4 local_af8;
  undefined8 local_af4;
  undefined8 uStack_aec;
  undefined8 local_ae4;
  undefined8 uStack_adc;
  undefined8 local_ad4;
  undefined8 uStack_acc;
  undefined8 local_ac4;
  undefined8 uStack_abc;
  undefined8 local_ab4;
  undefined8 uStack_aac;
  undefined8 local_aa4;
  undefined8 uStack_a9c;
  undefined8 local_a94;
  undefined5 uStack_a8c;
  undefined3 uStack_a87;
  undefined5 uStack_a84;
  undefined8 uStack_a7f;
  undefined8 local_a74;
  undefined4 local_a6c;
  undefined4 local_a68;
  undefined8 local_a64;
  undefined8 uStack_a5c;
  undefined8 local_a54;
  undefined8 uStack_a4c;
  undefined8 local_a44;
  undefined8 uStack_a3c;
  undefined8 local_a34;
  undefined8 uStack_a2c;
  undefined8 local_a24;
  undefined8 uStack_a1c;
  undefined8 local_a14;
  undefined8 uStack_a0c;
  undefined8 local_a04;
  undefined5 uStack_9fc;
  undefined3 uStack_9f7;
  undefined5 uStack_9f4;
  undefined8 uStack_9ef;
  undefined8 local_9e4;
  undefined4 local_9dc;
  undefined4 local_9d8;
  undefined8 local_9d4;
  undefined8 uStack_9cc;
  undefined8 local_9c4;
  undefined8 uStack_9bc;
  undefined8 local_9b4;
  undefined8 uStack_9ac;
  undefined8 local_9a4;
  undefined8 uStack_99c;
  undefined8 local_994;
  undefined8 uStack_98c;
  undefined8 local_984;
  undefined8 uStack_97c;
  undefined8 local_974;
  undefined5 uStack_96c;
  undefined3 uStack_967;
  undefined5 uStack_964;
  undefined8 uStack_95f;
  undefined8 local_954;
  undefined4 local_94c;
  undefined4 local_948;
  undefined8 local_944;
  undefined8 uStack_93c;
  undefined8 local_934;
  undefined8 uStack_92c;
  undefined8 local_924;
  undefined8 uStack_91c;
  undefined8 local_914;
  undefined8 uStack_90c;
  undefined8 local_904;
  undefined8 uStack_8fc;
  undefined8 local_8f4;
  undefined8 uStack_8ec;
  undefined8 local_8e4;
  undefined5 uStack_8dc;
  undefined3 uStack_8d7;
  undefined5 uStack_8d4;
  undefined8 uStack_8cf;
  undefined8 local_8c4;
  undefined4 local_8bc;
  undefined4 local_8b8;
  undefined8 local_8b4;
  undefined8 uStack_8ac;
  undefined8 local_8a4;
  undefined8 uStack_89c;
  undefined8 local_894;
  undefined8 uStack_88c;
  undefined8 local_884;
  undefined8 uStack_87c;
  undefined8 local_874;
  undefined8 uStack_86c;
  undefined8 local_864;
  undefined8 uStack_85c;
  undefined8 local_854;
  undefined5 uStack_84c;
  undefined3 uStack_847;
  undefined5 uStack_844;
  undefined8 uStack_83f;
  undefined8 local_834;
  undefined4 local_82c;
  undefined4 local_828;
  undefined8 local_824;
  undefined8 uStack_81c;
  undefined8 local_814;
  undefined8 uStack_80c;
  undefined8 local_804;
  undefined8 uStack_7fc;
  undefined8 local_7f4;
  undefined8 uStack_7ec;
  undefined8 local_7e4;
  undefined8 uStack_7dc;
  undefined8 local_7d4;
  undefined8 uStack_7cc;
  undefined8 local_7c4;
  undefined5 uStack_7bc;
  undefined3 uStack_7b7;
  undefined5 uStack_7b4;
  undefined8 uStack_7af;
  undefined8 local_7a4;
  undefined4 local_79c;
  undefined4 local_798;
  undefined8 local_794;
  undefined8 uStack_78c;
  undefined8 local_784;
  undefined8 uStack_77c;
  undefined8 local_774;
  undefined8 uStack_76c;
  undefined8 local_764;
  undefined8 uStack_75c;
  undefined8 local_754;
  undefined8 uStack_74c;
  undefined8 local_744;
  undefined8 uStack_73c;
  undefined8 local_734;
  undefined5 uStack_72c;
  undefined3 uStack_727;
  undefined5 uStack_724;
  undefined8 uStack_71f;
  undefined8 local_714;
  undefined4 local_70c;
  undefined4 local_708;
  undefined8 local_704;
  undefined8 uStack_6fc;
  undefined8 local_6f4;
  undefined8 uStack_6ec;
  undefined8 local_6e4;
  undefined8 uStack_6dc;
  undefined8 local_6d4;
  undefined8 uStack_6cc;
  undefined8 local_6c4;
  undefined8 uStack_6bc;
  undefined8 local_6b4;
  undefined8 uStack_6ac;
  undefined8 local_6a4;
  undefined5 uStack_69c;
  undefined3 uStack_697;
  undefined5 uStack_694;
  undefined8 uStack_68f;
  undefined8 local_684;
  undefined4 local_67c;
  undefined4 local_678;
  undefined8 local_674;
  undefined8 uStack_66c;
  undefined8 local_664;
  undefined8 uStack_65c;
  undefined8 local_654;
  undefined8 uStack_64c;
  undefined8 local_644;
  undefined8 uStack_63c;
  undefined8 local_634;
  undefined8 uStack_62c;
  undefined8 local_624;
  undefined8 uStack_61c;
  undefined8 local_614;
  undefined5 uStack_60c;
  undefined3 uStack_607;
  undefined5 uStack_604;
  undefined8 uStack_5ff;
  undefined8 local_5f4;
  undefined4 local_5ec;
  undefined4 local_5e8;
  undefined8 local_5e4;
  undefined8 uStack_5dc;
  undefined8 local_5d4;
  undefined8 uStack_5cc;
  undefined8 local_5c4;
  undefined8 uStack_5bc;
  undefined8 local_5b4;
  undefined8 uStack_5ac;
  undefined8 local_5a4;
  undefined8 uStack_59c;
  undefined8 local_594;
  undefined8 uStack_58c;
  undefined8 local_584;
  undefined5 uStack_57c;
  undefined3 uStack_577;
  undefined5 uStack_574;
  undefined8 uStack_56f;
  undefined8 local_564;
  undefined4 local_55c;
  undefined4 local_558;
  undefined8 local_554;
  undefined8 uStack_54c;
  undefined8 local_544;
  undefined8 uStack_53c;
  undefined8 local_534;
  undefined8 uStack_52c;
  undefined8 local_524;
  undefined8 uStack_51c;
  undefined8 local_514;
  undefined8 uStack_50c;
  undefined8 local_504;
  undefined8 uStack_4fc;
  undefined8 local_4f4;
  undefined5 uStack_4ec;
  undefined3 uStack_4e7;
  undefined5 uStack_4e4;
  undefined8 uStack_4df;
  undefined8 local_4d4;
  undefined4 local_4cc;
  undefined4 local_4c8;
  undefined8 local_4c4;
  undefined8 uStack_4bc;
  undefined8 local_4b4;
  undefined8 uStack_4ac;
  undefined8 local_4a4;
  undefined8 uStack_49c;
  undefined8 local_494;
  undefined8 uStack_48c;
  undefined8 local_484;
  undefined8 uStack_47c;
  undefined8 local_474;
  undefined8 uStack_46c;
  undefined8 local_464;
  undefined5 uStack_45c;
  undefined3 uStack_457;
  undefined5 uStack_454;
  undefined8 uStack_44f;
  undefined8 local_444;
  undefined4 local_43c;
  undefined4 local_438;
  undefined8 local_434;
  undefined8 uStack_42c;
  undefined8 local_424;
  undefined8 uStack_41c;
  undefined8 local_414;
  undefined8 uStack_40c;
  undefined8 local_404;
  undefined8 uStack_3fc;
  undefined8 local_3f4;
  undefined8 uStack_3ec;
  undefined8 local_3e4;
  undefined8 uStack_3dc;
  undefined8 local_3d4;
  undefined5 uStack_3cc;
  undefined3 uStack_3c7;
  undefined5 uStack_3c4;
  undefined8 uStack_3bf;
  undefined8 local_3b4;
  undefined4 local_3ac;
  undefined4 local_3a8;
  undefined8 local_3a4;
  undefined8 uStack_39c;
  undefined8 local_394;
  undefined8 uStack_38c;
  undefined8 local_384;
  undefined8 uStack_37c;
  undefined8 local_374;
  undefined8 uStack_36c;
  undefined8 local_364;
  undefined8 uStack_35c;
  undefined8 local_354;
  undefined8 uStack_34c;
  undefined8 local_344;
  undefined5 uStack_33c;
  undefined3 uStack_337;
  undefined5 uStack_334;
  undefined8 uStack_32f;
  undefined8 local_324;
  undefined4 local_31c;
  undefined4 local_318;
  undefined8 local_314;
  undefined8 uStack_30c;
  undefined8 local_304;
  undefined8 uStack_2fc;
  undefined8 local_2f4;
  undefined8 uStack_2ec;
  undefined8 local_2e4;
  undefined8 uStack_2dc;
  undefined8 local_2d4;
  undefined8 uStack_2cc;
  undefined8 local_2c4;
  undefined8 uStack_2bc;
  undefined8 local_2b4;
  undefined5 uStack_2ac;
  undefined3 uStack_2a7;
  undefined5 uStack_2a4;
  undefined8 uStack_29f;
  undefined8 local_294;
  undefined4 local_28c;
  undefined4 local_288;
  undefined8 local_284;
  undefined8 uStack_27c;
  undefined8 local_274;
  undefined8 uStack_26c;
  undefined8 local_264;
  undefined8 uStack_25c;
  undefined8 local_254;
  undefined8 uStack_24c;
  undefined8 local_244;
  undefined8 uStack_23c;
  undefined8 local_234;
  undefined8 uStack_22c;
  undefined8 local_224;
  undefined5 uStack_21c;
  undefined3 uStack_217;
  undefined5 uStack_214;
  undefined8 uStack_20f;
  undefined8 local_204;
  undefined4 local_1fc;
  undefined4 local_1f8;
  undefined8 local_1f4;
  undefined8 uStack_1ec;
  undefined8 local_1e4;
  undefined8 uStack_1dc;
  undefined8 local_1d4;
  undefined8 uStack_1cc;
  undefined8 local_1c4;
  undefined8 uStack_1bc;
  undefined8 local_1b4;
  undefined8 uStack_1ac;
  undefined8 local_1a4;
  undefined8 uStack_19c;
  undefined8 local_194;
  undefined5 uStack_18c;
  undefined3 uStack_187;
  undefined5 uStack_184;
  undefined8 uStack_17f;
  undefined8 local_174;
  undefined4 local_16c;
  undefined4 local_168;
  undefined8 local_164;
  undefined8 uStack_15c;
  undefined8 local_154;
  undefined8 uStack_14c;
  undefined8 local_144;
  undefined8 uStack_13c;
  undefined8 local_134;
  undefined8 uStack_12c;
  undefined8 local_124;
  undefined8 uStack_11c;
  undefined8 local_114;
  undefined8 uStack_10c;
  undefined8 local_104;
  undefined5 uStack_fc;
  undefined3 uStack_f7;
  undefined5 uStack_f4;
  undefined8 uStack_ef;
  undefined8 local_e4;
  undefined4 local_dc;
  undefined4 local_d8;
  undefined8 local_d4;
  undefined8 uStack_cc;
  undefined8 local_c4;
  undefined8 uStack_bc;
  undefined8 local_b4;
  undefined8 uStack_ac;
  undefined8 local_a4;
  undefined8 uStack_9c;
  undefined8 local_94;
  undefined8 uStack_8c;
  undefined8 local_84;
  undefined8 uStack_7c;
  undefined8 local_74;
  undefined5 uStack_6c;
  undefined3 uStack_67;
  undefined5 uStack_64;
  undefined8 uStack_5f;
  undefined8 local_54;
  undefined4 local_4c;
  
  uVar16 = (undefined4)((ulonglong)in_stack_fffffffffffff448 >> 0x20);
  iVar14 = 0;
  local_b24 = (undefined1  [8])_DAT_1400a1d30;
  uStack_b1c._0_5_ = (undefined5)uRam00000001400a1d38;
  local_b88 = 0xffffffff;
  local_a94 = _DAT_1400a1d30;
  stack0xfffffffffffff4fc = 0;
  local_a04 = _DAT_1400a1d30;
  uStack_b00._4_4_ = 0;
  local_974 = _DAT_1400a1d30;
  local_af8 = 0xffffffff;
  local_8e4 = _DAT_1400a1d30;
  local_a74 = 0;
  local_854 = _DAT_1400a1d30;
  local_a6c = 0;
  local_7c4 = _DAT_1400a1d30;
  local_a68 = 0xffffffff;
  uStack_b1c._5_3_ = (undefined3)_DAT_1400a1d30;
  auStack_b14._0_5_ = (undefined5)((ulonglong)_DAT_1400a1d30 >> 0x18);
  stack0xfffffffffffff4f1 = uRam00000001400a1d38;
  local_9e4 = 0;
  uStack_a7f = uRam00000001400a1d38;
  local_9dc = 0;
  uStack_9ef = uRam00000001400a1d38;
  local_9d8 = 0xffffffff;
  uStack_95f = uRam00000001400a1d38;
  local_954 = 0;
  uStack_8cf = uRam00000001400a1d38;
  local_94c = 0;
  uStack_83f = uRam00000001400a1d38;
  local_948 = 0xffffffff;
  uStack_7af = uRam00000001400a1d38;
  local_8c4 = 0;
  local_b84 = (undefined1  [8])_DAT_1400a1d30;
  auStack_b7c = (undefined1  [8])uRam00000001400a1d38;
  local_8bc = 0;
  local_b74 = (undefined1  [8])_DAT_1400a1d30;
  auStack_b6c = (undefined1  [8])uRam00000001400a1d38;
  local_8b8 = 0xffffffff;
  local_b64 = (undefined1  [8])_DAT_1400a1d30;
  auStack_b5c = (undefined1  [8])uRam00000001400a1d38;
  local_834 = 0;
  local_b54 = (undefined1  [8])_DAT_1400a1d30;
  auStack_b4c = (undefined1  [8])uRam00000001400a1d38;
  local_82c = 0;
  local_b44 = (undefined1  [8])_DAT_1400a1d30;
  auStack_b3c = (undefined1  [8])uRam00000001400a1d38;
  local_828 = 0xffffffff;
  local_b34 = (undefined1  [8])_DAT_1400a1d30;
  auStack_b2c = (undefined1  [8])uRam00000001400a1d38;
  local_7a4 = 0;
  local_af4 = _DAT_1400a1d30;
  uStack_aec = uRam00000001400a1d38;
  local_79c = 0;
  local_ae4 = _DAT_1400a1d30;
  uStack_adc = uRam00000001400a1d38;
  local_798 = 0xffffffff;
  local_ad4 = _DAT_1400a1d30;
  uStack_acc = uRam00000001400a1d38;
  local_ac4 = _DAT_1400a1d30;
  uStack_abc = uRam00000001400a1d38;
  local_ab4 = _DAT_1400a1d30;
  uStack_aac = uRam00000001400a1d38;
  local_aa4 = _DAT_1400a1d30;
  uStack_a9c = uRam00000001400a1d38;
  local_a64 = _DAT_1400a1d30;
  uStack_a5c = uRam00000001400a1d38;
  local_a54 = _DAT_1400a1d30;
  uStack_a4c = uRam00000001400a1d38;
  local_a44 = _DAT_1400a1d30;
  uStack_a3c = uRam00000001400a1d38;
  local_a34 = _DAT_1400a1d30;
  uStack_a2c = uRam00000001400a1d38;
  local_a24 = _DAT_1400a1d30;
  uStack_a1c = uRam00000001400a1d38;
  local_a14 = _DAT_1400a1d30;
  uStack_a0c = uRam00000001400a1d38;
  local_9d4 = _DAT_1400a1d30;
  uStack_9cc = uRam00000001400a1d38;
  local_9c4 = _DAT_1400a1d30;
  uStack_9bc = uRam00000001400a1d38;
  local_9b4 = _DAT_1400a1d30;
  uStack_9ac = uRam00000001400a1d38;
  local_9a4 = _DAT_1400a1d30;
  uStack_99c = uRam00000001400a1d38;
  local_994 = _DAT_1400a1d30;
  uStack_98c = uRam00000001400a1d38;
  local_984 = _DAT_1400a1d30;
  uStack_97c = uRam00000001400a1d38;
  local_944 = _DAT_1400a1d30;
  uStack_93c = uRam00000001400a1d38;
  local_934 = _DAT_1400a1d30;
  uStack_92c = uRam00000001400a1d38;
  local_924 = _DAT_1400a1d30;
  uStack_91c = uRam00000001400a1d38;
  local_914 = _DAT_1400a1d30;
  uStack_90c = uRam00000001400a1d38;
  local_904 = _DAT_1400a1d30;
  uStack_8fc = uRam00000001400a1d38;
  local_8f4 = _DAT_1400a1d30;
  uStack_8ec = uRam00000001400a1d38;
  local_8b4 = _DAT_1400a1d30;
  uStack_8ac = uRam00000001400a1d38;
  local_8a4 = _DAT_1400a1d30;
  uStack_89c = uRam00000001400a1d38;
  local_894 = _DAT_1400a1d30;
  uStack_88c = uRam00000001400a1d38;
  local_884 = _DAT_1400a1d30;
  uStack_87c = uRam00000001400a1d38;
  local_874 = _DAT_1400a1d30;
  uStack_86c = uRam00000001400a1d38;
  local_864 = _DAT_1400a1d30;
  uStack_85c = uRam00000001400a1d38;
  local_824 = _DAT_1400a1d30;
  uStack_81c = uRam00000001400a1d38;
  local_814 = _DAT_1400a1d30;
  uStack_80c = uRam00000001400a1d38;
  local_804 = _DAT_1400a1d30;
  uStack_7fc = uRam00000001400a1d38;
  local_7f4 = _DAT_1400a1d30;
  uStack_7ec = uRam00000001400a1d38;
  local_7e4 = _DAT_1400a1d30;
  uStack_7dc = uRam00000001400a1d38;
  local_7d4 = _DAT_1400a1d30;
  uStack_7cc = uRam00000001400a1d38;
  local_734 = _DAT_1400a1d30;
  local_714 = 0;
  local_6a4 = _DAT_1400a1d30;
  local_70c = 0;
  local_614 = _DAT_1400a1d30;
  local_708 = 0xffffffff;
  local_584 = _DAT_1400a1d30;
  local_684 = 0;
  local_4f4 = _DAT_1400a1d30;
  local_67c = 0;
  local_464 = _DAT_1400a1d30;
  local_678 = 0xffffffff;
  local_3d4 = _DAT_1400a1d30;
  local_5f4 = 0;
  uStack_71f = uRam00000001400a1d38;
  local_5ec = 0;
  uStack_68f = uRam00000001400a1d38;
  local_5e8 = 0xffffffff;
  uStack_5ff = uRam00000001400a1d38;
  local_564 = 0;
  uStack_56f = uRam00000001400a1d38;
  local_55c = 0;
  uStack_4df = uRam00000001400a1d38;
  local_558 = 0xffffffff;
  uStack_44f = uRam00000001400a1d38;
  local_4d4 = 0;
  uStack_3bf = uRam00000001400a1d38;
  local_4cc = 0;
  local_794 = _DAT_1400a1d30;
  uStack_78c = uRam00000001400a1d38;
  local_4c8 = 0xffffffff;
  local_784 = _DAT_1400a1d30;
  uStack_77c = uRam00000001400a1d38;
  local_444 = 0;
  local_774 = _DAT_1400a1d30;
  uStack_76c = uRam00000001400a1d38;
  local_43c = 0;
  local_764 = _DAT_1400a1d30;
  uStack_75c = uRam00000001400a1d38;
  local_438 = 0xffffffff;
  local_754 = _DAT_1400a1d30;
  uStack_74c = uRam00000001400a1d38;
  local_3b4 = 0;
  local_744 = _DAT_1400a1d30;
  uStack_73c = uRam00000001400a1d38;
  local_3ac = 0;
  local_704 = _DAT_1400a1d30;
  uStack_6fc = uRam00000001400a1d38;
  local_3a8 = 0xffffffff;
  local_6f4 = _DAT_1400a1d30;
  uStack_6ec = uRam00000001400a1d38;
  local_6e4 = _DAT_1400a1d30;
  uStack_6dc = uRam00000001400a1d38;
  local_6d4 = _DAT_1400a1d30;
  uStack_6cc = uRam00000001400a1d38;
  local_6c4 = _DAT_1400a1d30;
  uStack_6bc = uRam00000001400a1d38;
  local_6b4 = _DAT_1400a1d30;
  uStack_6ac = uRam00000001400a1d38;
  local_674 = _DAT_1400a1d30;
  uStack_66c = uRam00000001400a1d38;
  local_664 = _DAT_1400a1d30;
  uStack_65c = uRam00000001400a1d38;
  local_654 = _DAT_1400a1d30;
  uStack_64c = uRam00000001400a1d38;
  local_644 = _DAT_1400a1d30;
  uStack_63c = uRam00000001400a1d38;
  local_634 = _DAT_1400a1d30;
  uStack_62c = uRam00000001400a1d38;
  local_624 = _DAT_1400a1d30;
  uStack_61c = uRam00000001400a1d38;
  local_5e4 = _DAT_1400a1d30;
  uStack_5dc = uRam00000001400a1d38;
  local_5d4 = _DAT_1400a1d30;
  uStack_5cc = uRam00000001400a1d38;
  local_5c4 = _DAT_1400a1d30;
  uStack_5bc = uRam00000001400a1d38;
  local_5b4 = _DAT_1400a1d30;
  uStack_5ac = uRam00000001400a1d38;
  local_5a4 = _DAT_1400a1d30;
  uStack_59c = uRam00000001400a1d38;
  local_594 = _DAT_1400a1d30;
  uStack_58c = uRam00000001400a1d38;
  local_554 = _DAT_1400a1d30;
  uStack_54c = uRam00000001400a1d38;
  local_544 = _DAT_1400a1d30;
  uStack_53c = uRam00000001400a1d38;
  local_534 = _DAT_1400a1d30;
  uStack_52c = uRam00000001400a1d38;
  local_524 = _DAT_1400a1d30;
  uStack_51c = uRam00000001400a1d38;
  local_514 = _DAT_1400a1d30;
  uStack_50c = uRam00000001400a1d38;
  local_504 = _DAT_1400a1d30;
  uStack_4fc = uRam00000001400a1d38;
  local_4c4 = _DAT_1400a1d30;
  uStack_4bc = uRam00000001400a1d38;
  local_4b4 = _DAT_1400a1d30;
  uStack_4ac = uRam00000001400a1d38;
  local_4a4 = _DAT_1400a1d30;
  uStack_49c = uRam00000001400a1d38;
  local_494 = _DAT_1400a1d30;
  uStack_48c = uRam00000001400a1d38;
  local_484 = _DAT_1400a1d30;
  uStack_47c = uRam00000001400a1d38;
  local_474 = _DAT_1400a1d30;
  uStack_46c = uRam00000001400a1d38;
  local_434 = _DAT_1400a1d30;
  uStack_42c = uRam00000001400a1d38;
  local_424 = _DAT_1400a1d30;
  uStack_41c = uRam00000001400a1d38;
  local_414 = _DAT_1400a1d30;
  uStack_40c = uRam00000001400a1d38;
  local_404 = _DAT_1400a1d30;
  uStack_3fc = uRam00000001400a1d38;
  local_3f4 = _DAT_1400a1d30;
  uStack_3ec = uRam00000001400a1d38;
  local_3e4 = _DAT_1400a1d30;
  uStack_3dc = uRam00000001400a1d38;
  local_3a4 = _DAT_1400a1d30;
  uStack_39c = uRam00000001400a1d38;
  local_394 = _DAT_1400a1d30;
  uStack_38c = uRam00000001400a1d38;
  local_384 = _DAT_1400a1d30;
  uStack_37c = uRam00000001400a1d38;
  local_374 = _DAT_1400a1d30;
  uStack_36c = uRam00000001400a1d38;
  lVar15 = (longlong)param_3 * 0x2214c8;
  local_344 = _DAT_1400a1d30;
  local_2b4 = _DAT_1400a1d30;
  local_324 = 0;
  local_224 = _DAT_1400a1d30;
  local_31c = 0;
  local_194 = _DAT_1400a1d30;
  puVar1 = &DAT_1401b6790 + lVar15;
  local_318 = 0xffffffff;
  local_104 = _DAT_1400a1d30;
  local_74 = _DAT_1400a1d30;
  local_294 = 0;
  local_364 = _DAT_1400a1d30;
  uStack_35c = uRam00000001400a1d38;
  local_28c = 0;
  local_354 = _DAT_1400a1d30;
  uStack_34c = uRam00000001400a1d38;
  local_288 = 0xffffffff;
  uStack_32f = uRam00000001400a1d38;
  local_204 = 0;
  local_314 = _DAT_1400a1d30;
  uStack_30c = uRam00000001400a1d38;
  local_1fc = 0;
  local_304 = _DAT_1400a1d30;
  uStack_2fc = uRam00000001400a1d38;
  local_1f8 = 0xffffffff;
  local_2f4 = _DAT_1400a1d30;
  uStack_2ec = uRam00000001400a1d38;
  local_174 = 0;
  local_2e4 = _DAT_1400a1d30;
  uStack_2dc = uRam00000001400a1d38;
  local_16c = 0;
  local_2d4 = _DAT_1400a1d30;
  uStack_2cc = uRam00000001400a1d38;
  local_168 = 0xffffffff;
  local_2c4 = _DAT_1400a1d30;
  uStack_2bc = uRam00000001400a1d38;
  local_e4 = 0;
  uStack_29f = uRam00000001400a1d38;
  local_dc = 0;
  local_284 = _DAT_1400a1d30;
  uStack_27c = uRam00000001400a1d38;
  local_d8 = 0xffffffff;
  local_274 = _DAT_1400a1d30;
  uStack_26c = uRam00000001400a1d38;
  local_54 = 0;
  local_264 = _DAT_1400a1d30;
  uStack_25c = uRam00000001400a1d38;
  local_4c = 0;
  local_254 = _DAT_1400a1d30;
  uStack_24c = uRam00000001400a1d38;
  local_244 = _DAT_1400a1d30;
  uStack_23c = uRam00000001400a1d38;
  local_234 = _DAT_1400a1d30;
  uStack_22c = uRam00000001400a1d38;
  uStack_20f = uRam00000001400a1d38;
  local_1f4 = _DAT_1400a1d30;
  uStack_1ec = uRam00000001400a1d38;
  local_1e4 = _DAT_1400a1d30;
  uStack_1dc = uRam00000001400a1d38;
  local_1d4 = _DAT_1400a1d30;
  uStack_1cc = uRam00000001400a1d38;
  local_1c4 = _DAT_1400a1d30;
  uStack_1bc = uRam00000001400a1d38;
  local_1b4 = _DAT_1400a1d30;
  uStack_1ac = uRam00000001400a1d38;
  local_1a4 = _DAT_1400a1d30;
  uStack_19c = uRam00000001400a1d38;
  uStack_17f = uRam00000001400a1d38;
  local_164 = _DAT_1400a1d30;
  uStack_15c = uRam00000001400a1d38;
  local_154 = _DAT_1400a1d30;
  uStack_14c = uRam00000001400a1d38;
  local_144 = _DAT_1400a1d30;
  uStack_13c = uRam00000001400a1d38;
  local_134 = _DAT_1400a1d30;
  uStack_12c = uRam00000001400a1d38;
  local_124 = _DAT_1400a1d30;
  uStack_11c = uRam00000001400a1d38;
  local_114 = _DAT_1400a1d30;
  uStack_10c = uRam00000001400a1d38;
  uStack_ef = uRam00000001400a1d38;
  local_d4 = _DAT_1400a1d30;
  uStack_cc = uRam00000001400a1d38;
  local_c4 = _DAT_1400a1d30;
  uStack_bc = uRam00000001400a1d38;
  local_b4 = _DAT_1400a1d30;
  uStack_ac = uRam00000001400a1d38;
  local_a4 = _DAT_1400a1d30;
  uStack_9c = uRam00000001400a1d38;
  local_94 = _DAT_1400a1d30;
  uStack_8c = uRam00000001400a1d38;
  local_84 = _DAT_1400a1d30;
  uStack_7c = uRam00000001400a1d38;
  uStack_5f = uRam00000001400a1d38;
  uStack_a8c = (undefined5)uStack_b1c;
  uStack_a87 = uStack_b1c._5_3_;
  uStack_a84 = auStack_b14._0_5_;
  uStack_9fc = (undefined5)uStack_b1c;
  uStack_9f7 = uStack_b1c._5_3_;
  uStack_9f4 = auStack_b14._0_5_;
  uStack_96c = (undefined5)uStack_b1c;
  uStack_967 = uStack_b1c._5_3_;
  uStack_964 = auStack_b14._0_5_;
  uStack_8dc = (undefined5)uStack_b1c;
  uStack_8d7 = uStack_b1c._5_3_;
  uStack_8d4 = auStack_b14._0_5_;
  uStack_84c = (undefined5)uStack_b1c;
  uStack_847 = uStack_b1c._5_3_;
  uStack_844 = auStack_b14._0_5_;
  uStack_7bc = (undefined5)uStack_b1c;
  uStack_7b7 = uStack_b1c._5_3_;
  uStack_7b4 = auStack_b14._0_5_;
  uStack_72c = (undefined5)uStack_b1c;
  uStack_727 = uStack_b1c._5_3_;
  uStack_724 = auStack_b14._0_5_;
  uStack_69c = (undefined5)uStack_b1c;
  uStack_697 = uStack_b1c._5_3_;
  uStack_694 = auStack_b14._0_5_;
  uStack_60c = (undefined5)uStack_b1c;
  uStack_607 = uStack_b1c._5_3_;
  uStack_604 = auStack_b14._0_5_;
  uStack_57c = (undefined5)uStack_b1c;
  uStack_577 = uStack_b1c._5_3_;
  uStack_574 = auStack_b14._0_5_;
  uStack_4ec = (undefined5)uStack_b1c;
  uStack_4e7 = uStack_b1c._5_3_;
  uStack_4e4 = auStack_b14._0_5_;
  uStack_45c = (undefined5)uStack_b1c;
  uStack_457 = uStack_b1c._5_3_;
  uStack_454 = auStack_b14._0_5_;
  uStack_3cc = (undefined5)uStack_b1c;
  uStack_3c7 = uStack_b1c._5_3_;
  uStack_3c4 = auStack_b14._0_5_;
  uStack_33c = (undefined5)uStack_b1c;
  uStack_337 = uStack_b1c._5_3_;
  uStack_334 = auStack_b14._0_5_;
  uStack_2ac = (undefined5)uStack_b1c;
  uStack_2a7 = uStack_b1c._5_3_;
  uStack_2a4 = auStack_b14._0_5_;
  uStack_21c = (undefined5)uStack_b1c;
  uStack_217 = uStack_b1c._5_3_;
  uStack_214 = auStack_b14._0_5_;
  uStack_18c = (undefined5)uStack_b1c;
  uStack_187 = uStack_b1c._5_3_;
  uStack_184 = auStack_b14._0_5_;
  uStack_fc = (undefined5)uStack_b1c;
  uStack_f7 = uStack_b1c._5_3_;
  uStack_f4 = auStack_b14._0_5_;
  uStack_6c = (undefined5)uStack_b1c;
  uStack_67 = uStack_b1c._5_3_;
  uStack_64 = auStack_b14._0_5_;
  cVar8 = FUN_140061e40(puVar1,s_SELECT___FROM_PersonalShopRenewa_14009e610,param_2 + 10,
                        param_2 + 0x15);
  if (cVar8 != '\0') {
    sVar9 = SQLFetch(*(undefined8 *)(&DAT_1401b67a8 + lVar15));
    uVar17 = (undefined4)((ulonglong)in_stack_fffffffffffff450 >> 0x20);
    if (sVar9 != 100) {
      if (0 < *(short *)(&DAT_1401b6818 + lVar15)) {
        do {
          iVar10 = _stricmp(s_Items_1400909a4,
                            (char *)((longlong)iVar14 * 0x1e + lVar15 + 0x1401b681a));
          uVar17 = (undefined4)((ulonglong)in_stack_fffffffffffff450 >> 0x20);
          if (iVar10 == 0) {
            if (iVar14 != -1) {
              FUN_1400621d0(extraout_XMM0_Qa,puVar1 + (longlong)iVar14 * 0x5710 + 0xc42);
              goto LAB_14006068e;
            }
            break;
          }
          iVar14 = iVar14 + 1;
        } while (iVar14 < *(short *)(&DAT_1401b6818 + lVar15));
      }
      memset(&local_b88,0,0xb40);
LAB_14006068e:
      SQLCloseCursor(*(undefined8 *)(&DAT_1401b67a8 + lVar15));
      SQLFreeStmt(*(undefined8 *)(&DAT_1401b67a8 + lVar15),2);
      lVar13 = (longlong)*(int *)(param_2 + 0x28);
      lVar11 = lVar13 * 0x90;
      uVar2 = (&local_b88)[lVar13 * 0x24];
      if ((uVar2 < 0x14) && (*(char *)(param_2 + 0x24) == '\0')) {
        FUN_140066d20(1,s__GDPersonalShopRenewalRegisterIt_14009e740,param_2 + 10,param_2 + 0x15,
                      *(int *)(param_2 + 0x28),CONCAT44(uVar17,uVar2));
        return;
      }
      uVar12 = *(undefined8 *)(param_2 + 0x30);
      uVar5 = *(undefined8 *)(param_2 + 0x38);
      uVar6 = *(undefined8 *)(param_2 + 0x40);
      *(undefined8 *)(&local_b88 + lVar13 * 0x24) = *(undefined8 *)(param_2 + 0x28);
      *(undefined8 *)(local_b84 + lVar11 + 4) = uVar12;
      uVar12 = *(undefined8 *)(param_2 + 0x48);
      uVar7 = *(undefined8 *)(param_2 + 0x50);
      *(undefined8 *)(auStack_b7c + lVar11 + 4) = uVar5;
      *(undefined8 *)(local_b74 + lVar11 + 4) = uVar6;
      uVar5 = *(undefined8 *)(param_2 + 0x58);
      uVar6 = *(undefined8 *)(param_2 + 0x60);
      *(undefined8 *)(auStack_b6c + lVar11 + 4) = uVar12;
      *(undefined8 *)(local_b64 + lVar11 + 4) = uVar7;
      uVar12 = *(undefined8 *)(param_2 + 0x68);
      uVar7 = *(undefined8 *)(param_2 + 0x70);
      *(undefined8 *)(auStack_b5c + lVar11 + 4) = uVar5;
      *(undefined8 *)(local_b54 + lVar11 + 4) = uVar6;
      uVar5 = *(undefined8 *)(param_2 + 0x78);
      uVar6 = *(undefined8 *)(param_2 + 0x80);
      *(undefined8 *)(auStack_b4c + lVar11 + 4) = uVar12;
      *(undefined8 *)(local_b44 + lVar11 + 4) = uVar7;
      uVar12 = *(undefined8 *)(param_2 + 0x88);
      uVar7 = *(undefined8 *)(param_2 + 0x90);
      *(undefined8 *)(auStack_b3c + lVar11 + 4) = uVar5;
      *(undefined8 *)(local_b34 + lVar11 + 4) = uVar6;
      uVar16 = *(undefined4 *)(param_2 + 0x98);
      uVar17 = *(undefined4 *)(param_2 + 0x9c);
      uVar3 = *(undefined4 *)(param_2 + 0xa0);
      uVar4 = *(undefined4 *)(param_2 + 0xa4);
      *(undefined8 *)(auStack_b2c + lVar11 + 4) = uVar12;
      *(undefined8 *)(local_b24 + lVar11 + 4) = uVar7;
      uVar12 = *(undefined8 *)(param_2 + 0xa8);
      uVar5 = *(undefined8 *)(param_2 + 0xb0);
      *(undefined4 *)((longlong)&uStack_b1c + lVar11 + 4) = uVar16;
      *(undefined4 *)(auStack_b14 + lVar11) = uVar17;
      *(undefined4 *)(auStack_b14 + lVar11 + 4) = uVar3;
      *(undefined4 *)(auStack_b08 + lVar11 + -4) = uVar4;
      *(undefined8 *)(auStack_b08 + lVar11) = uVar12;
      (&uStack_b00)[lVar13 * 0x12] = uVar5;
      *(undefined8 *)(&DAT_1403d7938 + lVar15) = 0xb40;
      SQLBindParameter(*(undefined8 *)(&DAT_1401b67a8 + lVar15),1,1,0xfffffffe,0xfffd,0xb40,0,
                       &local_b88,0,&DAT_1403d7938 + lVar15);
      FUN_140061e40(puVar1,s_UPDATE_PersonalShopRenewalList_S_14009e7b0,param_2 + 10,param_2 + 0x15)
      ;
      SQLCloseCursor(*(undefined8 *)(&DAT_1401b67a8 + lVar15));
      uVar12 = *(undefined8 *)(&DAT_1401b67a8 + lVar15);
      goto LAB_140060967;
    }
  }
  SQLCloseCursor(*(undefined8 *)(&DAT_1401b67a8 + lVar15));
  SQLFreeStmt(*(undefined8 *)(&DAT_1401b67a8 + lVar15),2);
  lVar11 = (longlong)*(int *)(param_2 + 0x28);
  if (*(char *)(param_2 + 0x24) == '\x01') {
    FUN_140066d20(1,s__GDPersonalShopRenewalRegisterIt_14009e660,param_2 + 10,param_2 + 0x15,
                  CONCAT44(uVar16,*(int *)(param_2 + 0x28)));
    return;
  }
  memset(&local_b88,0xff,0xb40);
  uVar12 = *(undefined8 *)(param_2 + 0x30);
  uVar5 = *(undefined8 *)(param_2 + 0x38);
  uVar6 = *(undefined8 *)(param_2 + 0x40);
  *(undefined8 *)(&local_b88 + lVar11 * 0x24) = *(undefined8 *)(param_2 + 0x28);
  *(undefined8 *)(local_b84 + lVar11 * 0x90 + 4) = uVar12;
  uVar12 = *(undefined8 *)(param_2 + 0x48);
  uVar7 = *(undefined8 *)(param_2 + 0x50);
  *(undefined8 *)(auStack_b7c + lVar11 * 0x90 + 4) = uVar5;
  *(undefined8 *)(local_b74 + lVar11 * 0x90 + 4) = uVar6;
  uVar5 = *(undefined8 *)(param_2 + 0x58);
  uVar6 = *(undefined8 *)(param_2 + 0x60);
  *(undefined8 *)(auStack_b6c + lVar11 * 0x90 + 4) = uVar12;
  *(undefined8 *)(local_b64 + lVar11 * 0x90 + 4) = uVar7;
  uVar12 = *(undefined8 *)(param_2 + 0x68);
  uVar7 = *(undefined8 *)(param_2 + 0x70);
  *(undefined8 *)(auStack_b5c + lVar11 * 0x90 + 4) = uVar5;
  *(undefined8 *)(local_b54 + lVar11 * 0x90 + 4) = uVar6;
  uVar5 = *(undefined8 *)(param_2 + 0x78);
  uVar6 = *(undefined8 *)(param_2 + 0x80);
  *(undefined8 *)(auStack_b4c + lVar11 * 0x90 + 4) = uVar12;
  *(undefined8 *)(local_b44 + lVar11 * 0x90 + 4) = uVar7;
  uVar12 = *(undefined8 *)(param_2 + 0x88);
  uVar7 = *(undefined8 *)(param_2 + 0x90);
  *(undefined8 *)(auStack_b3c + lVar11 * 0x90 + 4) = uVar5;
  *(undefined8 *)(local_b34 + lVar11 * 0x90 + 4) = uVar6;
  uVar16 = *(undefined4 *)(param_2 + 0x98);
  uVar17 = *(undefined4 *)(param_2 + 0x9c);
  uVar3 = *(undefined4 *)(param_2 + 0xa0);
  uVar4 = *(undefined4 *)(param_2 + 0xa4);
  *(undefined8 *)(auStack_b2c + lVar11 * 0x90 + 4) = uVar12;
  *(undefined8 *)(local_b24 + lVar11 * 0x90 + 4) = uVar7;
  uVar12 = *(undefined8 *)(param_2 + 0xa8);
  uVar5 = *(undefined8 *)(param_2 + 0xb0);
  lVar13 = lVar11 * 0x90;
  *(undefined4 *)((longlong)&uStack_b1c + lVar13 + 4) = uVar16;
  *(undefined4 *)(auStack_b14 + lVar13) = uVar17;
  *(undefined4 *)(auStack_b14 + lVar13 + 4) = uVar3;
  *(undefined4 *)(auStack_b08 + lVar13 + -4) = uVar4;
  *(undefined8 *)(auStack_b08 + lVar11 * 0x90) = uVar12;
  (&uStack_b00)[lVar11 * 0x12] = uVar5;
  *(undefined8 *)(&DAT_1403d7938 + lVar15) = 0xb40;
  SQLBindParameter(*(undefined8 *)(&DAT_1401b67a8 + lVar15),1,1,0xfffffffe,0xfffd,0xb40,0,&local_b88
                   ,0,&DAT_1403d7938 + lVar15);
  FUN_140061e40(puVar1,s_INSERT_INTO_PersonalShopRenewalL_14009e6d0,param_2 + 10,param_2 + 0x15,
                s_Sell_Item_14009e6c0,0);
  SQLCloseCursor(*(undefined8 *)(&DAT_1401b67a8 + lVar15));
  uVar12 = *(undefined8 *)(&DAT_1401b67a8 + lVar15);
LAB_140060967:
  SQLFreeStmt(uVar12,2);
  return;
}



