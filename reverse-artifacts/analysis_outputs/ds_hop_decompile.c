// ==== frame_continuation @ 1400788b0 ====

void FUN_1400788b0(longlong param_1,undefined8 *param_2,undefined8 param_3)

{
  code *pcVar1;
  undefined8 uVar2;
  undefined8 uVar3;
  undefined8 uVar4;
  undefined8 uVar5;
  undefined8 uVar6;
  undefined8 uVar7;
  undefined8 uVar8;
  undefined8 *puVar9;
  undefined8 uVar10;
  undefined1 local_res8 [8];
  undefined8 *local_res20;
  undefined1 *local_f8;
  undefined8 *local_f0;
  undefined8 local_e8;
  undefined1 local_d8 [24];
  undefined8 *local_c0;
  undefined8 local_b8;
  undefined *local_b0;
  undefined *local_a8;
  undefined1 local_98 [24];
  undefined8 *local_80;
  longlong local_70;
  undefined8 local_68;
  
  if (*(longlong *)(param_1 + 0x20) == 0) {
    FUN_140078a70(param_2,param_3);
  }
  else {
    pcVar1 = *(code **)(*(longlong *)(param_1 + 0x30) + 0x40);
    uVar10 = (**(code **)(*(longlong *)(param_1 + 0x18) + 0x18))();
    (*pcVar1)(local_d8,uVar10,local_res8);
    puVar9 = local_c0;
    local_80 = local_c0;
    local_70 = (longlong)local_b0;
    local_c0 = &DAT_1400a13c0;
    local_b0 = &DAT_1400a13e0;
    (*(code *)puVar9[2])(local_98,local_d8);
    local_b8 = 0;
    local_68 = local_a8;
    local_a8 = &DAT_1400a12e0;
    (*(code *)*local_c0)(local_d8);
    if (*(code **)(local_70 + 0x18) == (code *)0x0) {
      pcVar1 = *(code **)(local_70 + 0x10);
      uVar3 = *param_2;
      uVar4 = param_2[1];
      uVar5 = param_2[2];
      uVar6 = param_2[3];
      uVar7 = param_2[4];
      uVar8 = param_2[5];
      uVar10 = param_2[6];
      uVar2 = param_2[7];
      local_f8 = local_res8;
      TlsGetValue(DAT_142e72620);
      local_res20 = (undefined8 *)FUN_1400747e0();
      local_e8 = 0;
      local_res20[1] = uVar3;
      local_res20[2] = uVar4;
      local_res20[3] = uVar5;
      local_res20[4] = uVar6;
      local_res20[5] = uVar7;
      local_res20[6] = uVar8;
      local_res20[7] = uVar10;
      local_res20[8] = uVar2;
      *local_res20 = FUN_140078bf0;
      local_f0 = (undefined8 *)0x0;
      FUN_140078ce0(&local_f8);
      (*pcVar1)(local_98,&local_res20);
      if (local_res20 != (undefined8 *)0x0) {
        (*(code *)*local_res20)(local_res20,0);
      }
    }
    else {
      local_f8 = &LAB_140078bd0;
      local_f0 = param_2;
      (**(code **)(local_70 + 0x18))(local_98,&local_f8);
    }
    (*(code *)*local_80)(local_98);
  }
  return;
}



