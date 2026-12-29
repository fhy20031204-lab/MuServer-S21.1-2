_BOOL8 __fastcall fnCondition(LPWSABUF lpCallerId, LPWSABUF lpCallerData, LPQOS lpSQOS, LPQOS lpGQOS)
{
  char *v4; // rax
  _BOOL8 result; // rax

  result = false;
  if ( dword_14039D2C0 == 1 )
  {
    v4 = inet_ntoa(*(struct in_addr *)(lpCallerId->buf + 4));
    if ( sub_140004620(i, v4) == 1 )
      return true;
  }
  return result;
}

