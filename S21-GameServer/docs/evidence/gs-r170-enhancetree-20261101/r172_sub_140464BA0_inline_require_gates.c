__int64 __fastcall sub_140464BA0(__int64 a1, unsigned int *p_n26000, unsigned int n0xBB7, int a4, unsigned __int8 a5)
{
  __int64 n3000; // r15
  _DWORD *v9; // rdx
  __int64 n0x10; // rax
  unsigned int v12; // edi
  __int64 v13; // r10
  __int64 n0xBB8; // rax

  n3000 = n3000_0;
  if ( *((_WORD *)p_n26000 + 64) == 1 && !dword_1444D73D4 )
  {
    if ( n0xBB7 > 0xBB7
      || (v9 = (_DWORD *)(n3000_0 + 2584LL * (int)n0xBB7), *v9 > 0xBB7u)
      || *((__int16 *)p_n26000 + 92) < v9[73] )
    {
      sub_1404B48B0(
        1,
        "[CSkillManager][AddEnhanceSkill][Fail][Account:%s][Name:%s] #1 CheckSkillRequireLevel error index:%d,level:%d,group:%d",
        (const char *)p_n26000 + 131,
        (const char *)p_n26000 + 142,
        n0xBB7,
        a4,
        a5);
      return 0xFFFFFFFFLL;
    }
    if ( (signed int)(p_n26000[61] + p_n26000[73]) < v9[74] )
    {
      sub_1404B48B0(
        1,
        "[CSkillManager][AddEnhanceSkill][Fail][Account:%s][Name:%s] #2 CheckSkillRequireEnergy error index:%d,level:%d,group:%d",
        (const char *)p_n26000 + 131,
        (const char *)p_n26000 + 142,
        n0xBB7,
        a4,
        a5);
      return 0xFFFFFFFFLL;
    }
    if ( (signed int)(p_n26000[62] + p_n26000[74]) < v9[75] )
    {
      sub_1404B48B0(
        1,
        "[CSkillManager][AddEnhanceSkill][Fail][Account:%s][Name:%s] #3 CheckSkillRequireLeadership error index:%d,level:%d,group:%d",
        (const char *)p_n26000 + 131,
        (const char *)p_n26000 + 142,
        n0xBB7,
        a4,
        a5);
      return 0xFFFFFFFFLL;
    }
    n0x10 = *((unsigned __int16 *)p_n26000 + 90);
    if ( (unsigned int)n0x10 >= 0x10
      || (a1 = (unsigned int)v9[n0x10 + 86], !(_DWORD)a1)
      || *((unsigned __int8 *)p_n26000 + 183) + 1 < (int)a1 )
    {
      sub_1404B48B0(
        1,
        "[CSkillManager][AddEnhanceSkill][Fail][Account:%s][Name:%s] #4 CheckSkillRequireClass error index:%d,level:%d,group:%d",
        (const char *)p_n26000 + 131,
        (const char *)p_n26000 + 142,
        n0xBB7,
        a4,
        a5);
      return 0xFFFFFFFFLL;
    }
  }
  if ( sub_140465260(a1, p_n26000, n0xBB7, a5) )
  {
    sub_1404B48B0(
      1,
      "[CSkillManager][AddEnhanceSkill][Fail][Account:%s][Name:%s] #5 GetSkill error index:%d,level:%d,group:%d",
      (const char *)p_n26000 + 131,
      (const char *)p_n26000 + 142,
      n0xBB7,
      a4,
      a5);
    return 0xFFFFFFFFLL;
  }
  else
  {
    v12 = 0;
    while ( 1 )
    {
      v13 = *((_QWORD *)p_n26000 + 547) + 32LL * (int)v12;
      if ( *(_WORD *)(v13 + 16) == 0xFFFF )
      {
        n0xBB8 = *(unsigned __int16 *)(v13 + 12);
        if ( (unsigned __int16)n0xBB8 >= 0xBB8u
          || *(_DWORD *)(2584 * n0xBB8 + n3000) > 0xBB7u
          || (unsigned int)(*(_DWORD *)(2584 * n0xBB8 + n3000 + 340) - 7) > 4 )
        {
          break;
        }
      }
      if ( (int)++v12 >= 120 )
      {
        sub_1404B48B0(
          1,
          "[AddEnhanceSkill][Account:%s][Name:%s] Any Slot Is empty [Index:%d-Level:%d-Group:%d]",
          (const char *)p_n26000 + 131,
          (const char *)p_n26000 + 142,
          n0xBB7,
          a4,
          a5);
        return 0xFFFFFFFFLL;
      }
    }
    if ( !sub_14045D970(v13, n0xBB7, *((_WORD *)p_n26000 + 90), a4, a5, 0xFFFFu) )
      return (unsigned int)-1;
    return v12;
  }
}
