__int64 __fastcall sub_140313D10(__int64 a1, __int16 *a2, __int64 a3)
{
  __int64 result; // rax
  __int64 v6; // rcx
  char *Format; // rax
  __int64 v8; // rcx
  int v9; // esi
  __int64 n731; // r8
  char v11; // di
  char *Format_2; // rax
  char *Format_1; // rax
  const char *v14; // rdi
  __int64 v15; // xmm0_8
  int v16; // eax
  __int64 v17; // rax
  __int16 *v18; // rbx
  int v19; // [rsp+20h] [rbp-68h]
  char v20; // [rsp+48h] [rbp-40h]
  char n56; // [rsp+50h] [rbp-38h] BYREF
  int n48; // [rsp+51h] [rbp-37h]
  char v23; // [rsp+55h] [rbp-33h]
  int n983044; // [rsp+56h] [rbp-32h]
  __int16 v25; // [rsp+5Ah] [rbp-2Eh]
  _DWORD v26[5]; // [rsp+5Ch] [rbp-2Ch]
  _BYTE v27[11]; // [rsp+70h] [rbp-18h]
  int v28; // [rsp+7Ch] [rbp-Ch]

  result = sub_1404E2140(&unk_14468BC40, 45);
  if ( (_BYTE)result && dword_1444D4D54 )
  {
    if ( (*((_DWORD *)a2 + 291) & 3) != 0 && (*((_DWORD *)a2 + 291) & 0xFFC0) == 0x40 )
    {
      Format = (char *)sub_1403BBE00(&off_14421A090, *((unsigned __int8 *)a2 + 3776), 730);
      LOBYTE(v19) = 0;
      return sub_1403EB490((int)&off_14433FE70, *(_DWORD *)a2, 1, 0, v19, 0, 4, 0, Format, v20);
    }
    v9 = sub_140319870(v6, a3, 0);
    if ( v9 < 1 )
    {
      n731 = 731;
LABEL_12:
      Format_1 = (char *)sub_1403BBE00(&off_14421A090, *((unsigned __int8 *)a2 + 3776), n731);
      LOBYTE(v19) = 0;
      return sub_1403EB490((int)&off_14433FE70, *(_DWORD *)a2, 1, 0, v19, 0, 4, 0, Format_1, v20);
    }
    v11 = dword_1444D4D58[0];
    if ( v9 > *(int *)dword_1444D4D58 )
    {
      Format_2 = (char *)sub_1403BBE00(&off_14421A090, *((unsigned __int8 *)a2 + 3776), 732);
      LOBYTE(v19) = 0;
      return sub_1403EB490((int)&off_14433FE70, *(_DWORD *)a2, 1, 0, v19, 0, 4, 0, Format_2, v11);
    }
    if ( !(unsigned __int8)sub_140390F50(v8, a2, 1, 1) )
    {
      n731 = 733;
      goto LABEL_12;
    }
    v14 = (char *)a2 + 131;
    v15 = *(_QWORD *)((char *)a2 + 131);
    v25 = *a2;
    v16 = *(_DWORD *)(a2 + 69);
    *(_QWORD *)v26 = v15;
    *(_DWORD *)((char *)&v26[1] + 3) = v16;
    v17 = *((_QWORD *)a2 + 1);
    v18 = a2 + 71;
    *(_QWORD *)&v26[3] = v17;
    n56 = 56;
    v23 = -7;
    LODWORD(v17) = *(_DWORD *)((char *)v18 + 7);
    *(_QWORD *)v27 = *(_QWORD *)v18;
    *(_DWORD *)&v27[7] = v17;
    n983044 = 983044;
    n48 = 48;
    v28 = v9;
    sub_1404CA2E0(qword_144829228, &n56);
    return sub_1403AA500(&off_143263C20, 2, "[MakeCoint][%s][%s] - (SendMake Coint: %d)", v14, (const char *)v18, v28);
  }
  return result;
}
