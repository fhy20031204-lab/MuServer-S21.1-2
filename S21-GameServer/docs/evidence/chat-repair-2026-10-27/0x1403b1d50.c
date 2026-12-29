// Source: ida_pseudo\GameServer_pseudo\shard_015.json key 0x1403b1d50
// Hidden C++ exception states: #wind=2 #try_helpers=1
void __fastcall sub_1403B1D50(__int64 a1, char *Destination)
{
  int n0x12B; // edi
  const char *Destination_1; // r14
  __int64 v4; // rax
  __int64 v5; // r15
  const char *Destination_2; // rdx
  int i; // r9d
  __int64 j; // rdx
  __int64 v9; // rcx
  _WORD *v10; // rdi
  __int64 k; // rcx
  _QWORD *n26000; // rsi
  _QWORD *v13; // rdi
  void *v14; // rcx
  __int64 n26000_7; // rcx
  __int64 n26000_6; // rdx
  __int64 n0xEF; // rax
  int v18; // eax
  __int64 v19; // rdi
  __int64 n4; // rcx
  char v21; // al
  int n0x13; // esi
  float v23; // xmm6_4
  int v24; // edx
  __int64 n0x13_1; // r9
  __int64 n20; // rax
  int v27; // r8d
  void ***v28; // r14
  __int64 m; // rax
  int n0x12B_1; // esi
  __int64 n26000_1; // r13
  __int64 n26000_3; // rax
  __int64 n26000_2; // rdx
  __int64 n26000_8; // r12
  int n0x12B_2; // ecx
  BOOL v36; // edi
  __int64 v37; // r8
  __int64 n4_1; // rcx
  char v39; // al
  int v40; // r14d
  int v41; // esi
  float n0xF5_1; // xmm6_4
  int n0xF5; // r10d
  int v44; // r11d
  __int64 n26000_5; // rcx
  __int64 n26000_4; // r8
  __int64 v47; // rcx
  const char *v48; // rax
  int v50; // [rsp+28h] [rbp-90h]
  __int64 v51; // [rsp+30h] [rbp-88h]
  __int64 n0x13_2; // [rsp+38h] [rbp-80h]
  __int128 v53; // [rsp+40h] [rbp-78h]
  __int64 n26000_9; // [rsp+50h] [rbp-68h] BYREF
  BOOL v55; // [rsp+58h] [rbp-60h]
  int v56; // [rsp+5Ch] [rbp-5Ch]
  __int64 *p_n26000; // [rsp+60h] [rbp-58h]
  __int64 v58; // [rsp+68h] [rbp-50h]
  __int64 *p_p_??_7CCriticalSection@@6B@; // [rsp+78h] [rbp-40h]

  Destination_1 = Destination;
  v51 = sub_1404FFDD8(0x320u);
  v4 = sub_1403B9AF0(v51);
  v5 = v4;
  Destination_2 = Destination_1;
  if ( !v4 )
    goto LABEL_83;
  if ( !(unsigned __int8)sub_1403B9BB0(v4, Destination_1) )
  {
    v48 = (const char *)sub_1403BA090(v5);
    sub_1404B4820(v48);
LABEL_85:
    sub_1404B4820(
      "[MapServerMng] CMapServerManager::LoadData() - file load error : This GameServerCode (%d) doesn't Exist at file '%s' != sSVR_CODE",
      n0x12B,
      Destination_1);
LABEL_86:
    sub_1404B4820(
      "[MapServerMng] CMapServerManager::LoadData() - file load error : sSVR_CODE < 0 (SVR:%d) - 1",
      (__int16)n0x12B);
    __debugbreak();
  }
  p_p_??_7CCriticalSection@@6B@ = &p____7CCriticalSection__6B__1;
  EnterCriticalSection(&lpCriticalSection__5);
  byte_1432696A8 = 0;
  for ( i = 0; i < 20; ++i )
  {
    *((_DWORD *)&off_1432696A0 + (unsigned int)i + 52804) = 0;
    for ( j = 0; j != 20; ++j )
    {
      v9 = 66 * (j + 20LL * (unsigned int)i);
      LODWORD((&off_1432696A0)[v9 + 3]) = 0;
      HIDWORD((&off_1432696A0)[v9 + 3]) = -1;
      LOWORD((&off_1432696A0)[v9 + 4]) = -1;
      *(_OWORD *)((char *)&(&off_1432696A0)[v9 + 4] + 2) = 0;
      WORD1((&off_1432696A0)[v9 + 6]) = 0;
      v10 = (_WORD *)((char *)&unk_1432696D4 + v9 * 8);
      for ( k = 245; k; --k )
        *v10++ = -3;
    }
  }
  n26000 = (_QWORD *)::n26000;
  v13 = *(_QWORD **)(::n26000 + 8);
  if ( !*((_BYTE *)v13 + 25) )
  {
    do
    {
      sub_1400299B0((__int64)&::n26000, (__int64)&::n26000, v13[2]);
      v14 = v13;
      v13 = (_QWORD *)*v13;
      j_j_j_free_0(v14);
    }
    while ( !*((_BYTE *)v13 + 25) );
    Destination_1 = Destination;
  }
  n26000[1] = n26000;
  *n26000 = n26000;
  n26000[2] = n26000;
  qword_14329D008 = 0;
LABEL_14:
  if ( (unsigned int)sub_1403B9CE0(v5) != 2 )
  {
    v18 = (int)*(float *)(v5 + 280);
    v50 = v18;
    v19 = v5 + 284;
    while ( 1 )
    {
      while ( !v18 )
      {
        sub_1403B9CE0(v5);
        n4 = 0;
        while ( 1 )
        {
          v21 = aEnd_85[n4++];                  // "end"
          if ( v21 != *(_BYTE *)(v19 + n4 - 1) )
            break;
          if ( n4 == 4 )
          {
            Destination_1 = Destination;
            goto LABEL_14;
          }
        }
        n0x12B = (int)*(float *)(v5 + 280);
        sub_1403B9CE0(v5);
        n0x13 = (int)*(float *)(v5 + 280);
        sub_1403B9CE0(v5);
        v23 = *(float *)(v5 + 280);
        sub_1403B9CE0(v5);
        v53 = *(_OWORD *)(v5 + 285);
        HIBYTE(v53) = 0;
        sub_1403B9CE0(v5);
        if ( (n0x12B & 0x8000u) != 0 )
          goto LABEL_86;
        v24 = (int)v23;
        if ( (unsigned int)((int)v23 + 1) > 2 )
        {
          sub_1404B4820(
            "[MapServerMng] CMapServerManager::LoadData() - file load error : iInitSetting Value:%d (SVR:%d) - 1",
            v24,
            (__int16)n0x12B);
          __debugbreak();
        }
        if ( !(_BYTE)v53 )
        {
          sub_1404B4820(
            "[MapServerMng] CMapServerManager::LoadData() - file load error : No IpAddress (SVR:%d)",
            (__int16)n0x12B);
          __debugbreak();
        }
        if ( (unsigned __int16)n0x13 > 0x13u )
        {
          sub_1404B4820(
            "[MapServerMng] CMapServerManager::LoadData() - file load error : Map Server Group Index (IDX:%d)",
            (__int16)n0x13);
          __debugbreak();
        }
        n0x13_1 = (__int16)n0x13;
        n0x13_2 = (__int16)n0x13;
        n20 = *((int *)&off_1432696A0 + (__int16)n0x13 + 52804);
        if ( (int)n20 >= 20 )
        {
          sub_1404B4820(
            "[MapServerMng] CMapServerManager::LoadData() - file load error : No Space to Save SvrInfo (SVR:%d)",
            (__int16)n0x12B);
          __debugbreak();
        }
        v27 = (int)*(float *)(v5 + 280);
        v28 = &(&(&off_1432696A0)[1320 * (__int16)n0x13 + 2])[66 * n20];
        for ( m = 0; m != 245; ++m )
        {
          if ( v24 == -1 )
          {
            *((_WORD *)v28 + m + 18) = -2;
          }
          else if ( v24 )
          {
            *((_WORD *)v28 + m + 18) = -3;
          }
          else
          {
            *((_WORD *)v28 + m + 18) = -1;
          }
        }
        *((_DWORD *)v28 + 2) = 1;
        *((_WORD *)v28 + 8) = n0x12B;
        *((_DWORD *)v28 + 3) = (unsigned __int8)n0x13;
        *((_WORD *)v28 + 17) = v27;
        *(_OWORD *)((char *)v28 + 18) = v53;
        *((_BYTE *)v28 + 33) = 0;
        n0x12B_1 = (__int16)n0x12B;
        n26000_1 = ::n26000;
        n26000_3 = *(_QWORD *)(::n26000 + 8);
        n26000_2 = ::n26000;
        if ( *(_BYTE *)(n26000_3 + 25) )
        {
          v36 = 0;
          n26000_8 = *(_QWORD *)(::n26000 + 8);
        }
        else
        {
          do
          {
            n26000_8 = n26000_3;
            n0x12B_2 = *(_DWORD *)(n26000_3 + 32);
            if ( n0x12B_2 >= n0x12B_1 )
            {
              n26000_2 = n26000_3;
              n26000_3 = *(_QWORD *)n26000_3;
            }
            else
            {
              n26000_3 = *(_QWORD *)(n26000_3 + 16);
            }
            v36 = n0x12B_2 >= n0x12B_1;
          }
          while ( !*(_BYTE *)(n26000_3 + 25) );
        }
        if ( *(_BYTE *)(n26000_2 + 25) || n0x12B_1 < *(_DWORD *)(n26000_2 + 32) )
        {
          if ( qword_14329D008 == 0x555555555555555LL )
            std::_Xlength_error();
          p_n26000 = &::n26000;
          v58 = 0;
          v37 = sub_1404FFDD8(0x30u);
          *(_DWORD *)(v37 + 32) = n0x12B_1;
          *(_QWORD *)(v37 + 40) = v28;
          *(_QWORD *)v37 = n26000_1;
          *(_QWORD *)(v37 + 8) = n26000_1;
          *(_QWORD *)(v37 + 16) = n26000_1;
          *(_WORD *)(v37 + 24) = 0;
          v58 = 0;
          n26000_9 = n26000_8;
          v55 = v36;
          v56 = 0;
          sub_140018250(&::n26000, (__int64)&n26000_9, v37);
          n0x13_1 = n0x13_2;
        }
        ++*((_DWORD *)&off_1432696A0 + n0x13_1 + 52804);
        v19 = v5 + 284;
        v18 = v50;
      }
      Destination_1 = Destination;
      if ( v18 != 1 )
        goto LABEL_14;
      sub_1403B9CE0(v5);
      n4_1 = 0;
      while ( 1 )
      {
        v39 = aEnd_86[n4_1++];                  // "end"
        if ( v39 != *(_BYTE *)(v19 + n4_1 - 1) )
          break;
        if ( n4_1 == 4 )
          goto LABEL_14;
      }
      v40 = (int)*(float *)(v5 + 280);
      sub_1403B9CE0(v5);
      v41 = (int)*(float *)(v5 + 280);
      sub_1403B9CE0(v5);
      n0xF5_1 = *(float *)(v5 + 280);
      sub_1403B9CE0(v5);
      if ( (v40 & 0x8000u) != 0 )
      {
        sub_1404B4820(
          "[MapServerMng] CMapServerManager::LoadData() - file load error : sSVR_CODE < 0 (SVR:%d) - 2",
          (__int16)v40);
        __debugbreak();
      }
      n0xF5 = (int)n0xF5_1;
      v44 = (int)*(float *)(v5 + 280);
      if ( (__int16)v44 < -2 )
      {
        sub_1404B4820(
          "[MapServerMng] CMapServerManager::LoadData() - file load error : sDEST_SVR_CODE < -1 (SVR:%d, DEST_SVR:%d) - 2",
          (__int16)v40,
          (__int16)v44);
        __debugbreak();
      }
      n26000_5 = *(_QWORD *)(::n26000 + 8);
      n26000_4 = ::n26000;
      while ( !*(_BYTE *)(n26000_5 + 25) )
      {
        if ( *(_DWORD *)(n26000_5 + 32) >= (__int16)v40 )
        {
          n26000_4 = n26000_5;
          n26000_5 = *(_QWORD *)n26000_5;
        }
        else
        {
          n26000_5 = *(_QWORD *)(n26000_5 + 16);
        }
      }
      if ( *(_BYTE *)(n26000_4 + 25) || (__int16)v40 < *(_DWORD *)(n26000_4 + 32) || n26000_4 == ::n26000 )
        break;
      v47 = *(_QWORD *)(n26000_4 + 40);
      if ( !v47 )
      {
        sub_1404B4820(
          "[MapServerMng] CMapServerManager::LoadData() - file load error : lpMapSvrData == NULL (SVR:%d)",
          (__int16)v40);
        __debugbreak();
      }
      if ( !*(_DWORD *)(v47 + 8) )
      {
        sub_1404B4820(
          "[MapServerMng] CMapServerManager::LoadData() - file load error : lpMapSvrData->m_bIN_USE == FALSE (SVR:%d)",
          (__int16)v40);
        __debugbreak();
      }
      if ( *(_WORD *)(v47 + 16) != (_WORD)v40 )
      {
        sub_1404B4820(
          "[MapServerMng] CMapServerManager::LoadData() - file load error : lpMapSvrData->m_sSVR_CODE != sSVR_CODE (SVR:%d)",
          (__int16)v40);
        __debugbreak();
      }
      if ( (unsigned __int8)v41 > 1u )
      {
        sub_1404B4820(
          "[MapServerMng] CMapServerManager::LoadData() - file load error : lpMapSvrData->m_sSVR_CODE != sSVR_CODE (SVR:%d, OPT:%d)",
          (__int16)v40,
          (unsigned __int8)v41);
        __debugbreak();
      }
      if ( (unsigned __int16)n0xF5 >= 0xF5u )
      {
        sub_1404B4820(
          "[MapServerMng] CMapServerManager::LoadData() - file load error : Map Number is out of bound (SVR:%d, MAP:%d)",
          (__int16)v40,
          (unsigned __int16)n0xF5);
        __debugbreak();
      }
      if ( (_BYTE)v41 )
      {
        if ( (unsigned __int8)v41 != 1 )
        {
          sub_1404B4820(
            "[MapServerMng] CMapServerManager::LoadData() - file load error : lpMapSvrData->m_sSVR_CODE != sSVR_CODE (SVR:%d, OPT:%d)",
            (__int16)v40,
            (unsigned __int8)v41);
          JUMPOUT(0x1403B2453LL);
        }
        *(_WORD *)(v47 + 2LL * (unsigned __int16)n0xF5 + 36) = -3;
        v18 = v50;
      }
      else
      {
        *(_WORD *)(v47 + 2LL * (unsigned __int16)n0xF5 + 36) = v44;
        v18 = v50;
      }
    }
    sub_1404B4820(
      "[MapServerMng] CMapServerManager::LoadData() - file load error : sSVR_CODE wasn't registered (SVR:%d)",
      (__int16)v40);
LABEL_83:
    sub_1404B4820("[%s] Could not alloc memory for MemScript", Destination_2);
    __debugbreak();
  }
  n0x12B = ::n0x12B;
  n26000_7 = *(_QWORD *)(::n26000 + 8);
  n26000_6 = ::n26000;
  while ( !*(_BYTE *)(n26000_7 + 25) )
  {
    if ( *(_DWORD *)(n26000_7 + 32) >= ::n0x12B )
    {
      n26000_6 = n26000_7;
      n26000_7 = *(_QWORD *)n26000_7;
    }
    else
    {
      n26000_7 = *(_QWORD *)(n26000_7 + 16);
    }
  }
  if ( *(_BYTE *)(n26000_6 + 25) || ::n0x12B < *(_DWORD *)(n26000_6 + 32) || n26000_6 == ::n26000 )
    n0xEF = 0;
  else
    n0xEF = *(_QWORD *)(n26000_6 + 40);
  ::n0xEF = n0xEF;
  if ( !n0xEF )
    goto LABEL_85;
  byte_1432696A8 = 1;
  (**(void (__fastcall ***)(__int64, __int64))v5)(v5, 1);
  if ( &p____7CCriticalSection__6B__1 )
    LeaveCriticalSection(&lpCriticalSection__5);
}
