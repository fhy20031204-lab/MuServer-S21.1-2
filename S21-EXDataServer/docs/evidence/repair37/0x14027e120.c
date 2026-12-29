// Hidden C++ exception states: #wind=1
void **__fastcall sub_14027E120(__int64 *p_i, void **Buf2, __int64 Buf2_1)
{
  __int64 i; // r13
  __int64 i_2; // rbx
  __int64 i_1; // rsi
  __int64 *p_i_2; // rbp
  char v10; // al
  int v11; // edi
  __int64 v12; // rax
  unsigned __int64 v13; // rbx
  __int64 *p_i_1; // [rsp+20h] [rbp-68h] BYREF
  __int64 v16; // [rsp+28h] [rbp-60h]

  i = *p_i;
  i_2 = *(_QWORD *)(*p_i + 8);
  i_1 = *p_i;
  if ( *(_BYTE *)(i_2 + 25) )
  {
    v11 = 0;
    p_i_2 = *(__int64 **)(*p_i + 8);
  }
  else
  {
    do
    {
      p_i_2 = (__int64 *)i_2;
      v10 = sub_140199EC0((_QWORD *)(i_2 + 32), (_QWORD *)Buf2_1);
      if ( v10 >= 0 )
      {
        i_1 = i_2;
        i_2 = *(_QWORD *)i_2;
      }
      else
      {
        i_2 = *(_QWORD *)(i_2 + 16);
      }
      v11 = (unsigned __int8)~v10 >> 7;
    }
    while ( !*(_BYTE *)(i_2 + 25) );
  }
  if ( *(_BYTE *)(i_1 + 25) || sub_140199EC0((_QWORD *)Buf2_1, (_QWORD *)(i_1 + 32)) < 0 )
  {
    if ( p_i[1] == 0x40EB55146A004LL )
      std::_Xlength_error();
    p_i_1 = p_i;
    v16 = 0;
    v12 = sub_1404FFDD8(0x3F3Fu);
    if ( !v12 )
      __fastfail(5u);
    v13 = (v12 + 39) & 0xFFFFFFFFFFFFFFE0uLL;
    *(_QWORD *)(v13 - 8) = v12;
    *(_OWORD *)(v13 + 32) = 0;
    *(_QWORD *)(v13 + 48) = 0;
    *(_QWORD *)(v13 + 56) = 0;
    *(_OWORD *)(v13 + 32) = *(_OWORD *)Buf2_1;
    *(_OWORD *)(v13 + 48) = *(_OWORD *)(Buf2_1 + 16);
    *(_QWORD *)(Buf2_1 + 16) = 0;
    *(_QWORD *)(Buf2_1 + 24) = 15;
    *(_BYTE *)Buf2_1 = 0;
    *(_BYTE *)(v13 + 64) = *(_BYTE *)(Buf2_1 + 32);
    *(_OWORD *)(v13 + 72) = 0;
    *(_QWORD *)(v13 + 88) = 0;
    *(_QWORD *)(v13 + 96) = 0;
    *(_OWORD *)(v13 + 72) = *(_OWORD *)(Buf2_1 + 40);
    *(_OWORD *)(v13 + 88) = *(_OWORD *)(Buf2_1 + 56);
    *(_QWORD *)(Buf2_1 + 56) = 0;
    *(_QWORD *)(Buf2_1 + 64) = 15;
    *(_BYTE *)(Buf2_1 + 40) = 0;
    *(_OWORD *)(v13 + 104) = 0;
    *(_QWORD *)(v13 + 120) = 0;
    *(_QWORD *)(v13 + 128) = 0;
    *(_OWORD *)(v13 + 104) = *(_OWORD *)(Buf2_1 + 72);
    *(_OWORD *)(v13 + 120) = *(_OWORD *)(Buf2_1 + 88);
    *(_QWORD *)(Buf2_1 + 88) = 0;
    *(_QWORD *)(Buf2_1 + 96) = 15;
    *(_BYTE *)(Buf2_1 + 72) = 0;
    *(_BYTE *)(v13 + 136) = *(_BYTE *)(Buf2_1 + 104);
    j_memcpy((void *)(v13 + 144), (const void *)(Buf2_1 + 112), 0x3E81u);
    *(_QWORD *)v13 = i;
    *(_QWORD *)(v13 + 8) = i;
    *(_QWORD *)(v13 + 16) = i;
    *(_WORD *)(v13 + 24) = 0;
    p_i_1 = p_i_2;
    LODWORD(v16) = v11;
    *Buf2 = (void *)sub_140018250(p_i, (__int64)&p_i_1, v13);
    *((_BYTE *)Buf2 + 8) = 1;
  }
  else
  {
    *Buf2 = (void *)i_1;
    *((_BYTE *)Buf2 + 8) = 0;
  }
  return Buf2;
}
