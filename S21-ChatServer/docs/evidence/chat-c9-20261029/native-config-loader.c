__int64 __fastcall sub_140009540(HINSTANCE hInstance, __int64 a2, __int64 a3, int nCmdShow)
{
  int Error; // eax
  DWORD ThreadId; // [rsp+50h] [rbp-2F8h] BYREF
  HACCEL hAccTable; // [rsp+58h] [rbp-2F0h]
  struct tagMSG Msg; // [rsp+60h] [rbp-2E8h] BYREF
  struct WSAData WSAData; // [rsp+90h] [rbp-2B8h] BYREF
  CHAR String[256]; // [rsp+230h] [rbp-118h] BYREF

  sub_14000CE50();
  LoadStringA(hInstance, 0x67u, Buffer, 100);
  LoadStringA(hInstance, 0x6Du, ClassName, 100);
  sub_1400086C0(hInstance);
  if ( !(unsigned int)sub_140008600(hInstance, nCmdShow) )
    return 0;
  wsprintfA(
    String,
    "[MuDevs:%s] ChatServer (Room : %d,User:%d,Auth:%d) [%s]",
    aFree,                                      // "FREE"
    0,
    0,
    0,
    aWwwMudevsCom);                             // "www.MuDevs.com"
  SetWindowTextA(hWnd_0, String);
  sub_140013930(&unk_1404BE460, hWnd_0);
  GetPrivateProfileStringA(
    AppName,                                    // "ChatServerInfo"
    KeyName,                                    // "DataServerAddress"
    &Default,
    ReturnedString,
    0x10u,
    FileName);                                  // ".\\ChatServer.ini"
  word_14039D298 = GetPrivateProfileIntA(
                     aChatserverinfo_0,         // "ChatServerInfo"
                     aDataserverport,           // "DataServerPort"
                     55960,
                     aChatserverIni_0);         // ".\\ChatServer.ini"
  GetPrivateProfileStringA(
    aChatserverinfo_1,                          // "ChatServerInfo"
    aJoinserveraddr,                            // "JoinServerAddress"
    lpDefault,
    ReturnedString_0,
    0x10u,
    aChatserverIni_1);                          // ".\\ChatServer.ini"
  word_14039D2B0 = GetPrivateProfileIntA(
                     aChatserverinfo_2,         // "ChatServerInfo"
                     aJoinserverport,           // "JoinServerPort"
                     55970,
                     aChatserverIni_2);         // ".\\ChatServer.ini"
  word_14039D2B4 = GetPrivateProfileIntA(
                     aChatserverinfo_3,         // "ChatServerInfo"
                     aChatserverport,           // "ChatServerPort"
                     55906,
                     aChatserverIni_3);         // ".\\ChatServer.ini"
  word_14039D2B8 = GetPrivateProfileIntA(
                     aChatserverinfo_4,         // "ChatServerInfo"
                     aChatserverport_0,         // "ChatServerPortTCP"
                     55980,
                     aChatserverIni_4);         // ".\\ChatServer.ini"
  dword_14039D2BC = GetPrivateProfileIntA(
                      aChatserverinfo_5,        // "ChatServerInfo"
                      aMaxpacketperse,          // "MaxPacketPerSecond"
                      5,
                      aChatserverIni_5);        // ".\\ChatServer.ini"
  dword_14039D2C0 = GetPrivateProfileIntA(
                      aChatserverinfo_6,        // "ChatServerInfo"
                      aControlipactiv,          // "ControlIPActive"
                      1,
                      aChatserverIni_6);        // ".\\ChatServer.ini"
  CreateThread(nullptr, 0, (LPTHREAD_START_ROUTINE)StartAddress, nullptr, 0, &ThreadId);
  MessageBoxA(
    nullptr,
    aYouAreRunningA,                            // "You are running a FREE version, if you paid for this you have been scammed, report to support@mudevs.com"
    aPoweredByMudev_0,                          // "Powered by MUDevs - www.mudevs.com"
    MB_OK);
  j_memcpy_0(
    &unk_14039D2C8,
    aGfrrtuy1111Asr,                            // "GFRRTUY%%%1111%%%_ASRF"
    0x20u);
  dword_14039D30C = GetPrivateProfileIntA(
                      aChatserverinfo_7,        // "ChatServerInfo"
                      aEuropelicenses,          // "EuropeLicenseServer"
                      0,
                      aChatserverIni_7);        // ".\\ChatServer.ini"
  byte_14039D29A = GetPrivateProfileIntA(
                     aChatserverinfo_8,         // "ChatServerInfo"
                     aNewlicenseserv,           // "NewLicenseServer"
                     0,
                     aChatserverIni_8) != 0;    // ".\\ChatServer.ini"
  if ( WSAStartup(0x202u, &WSAData) )
  {
    Error = WSAGetLastError();
    sub_140017240(1, "WSAStartup() failed with error: %d", Error);
  }
  else if ( (unsigned __int8)sub_140016860(&unk_1404BFFE0, (unsigned __int16)word_14039D2B8) )
  {
    sub_140006570((__int64)hWnd_0);
    sub_1400065C0(0x402u);
    sub_1400066C0(0x403u);
    SetTimer(hWnd_0, 0x67u, 0x2710u, nullptr);
  }
  sub_140013D30(&unk_1404BE460);
  SetTimer(hWnd_0, 0x65u, 0x3E8u, nullptr);
  hAccTable = LoadAcceleratorsA(hInstance, (LPCSTR)0x6D);
  while ( GetMessageA(&Msg, nullptr, 0, 0) )
  {
    if ( !TranslateAcceleratorA(Msg.hwnd, hAccTable, &Msg) )
    {
      TranslateMessage(&Msg);
      DispatchMessageA(&Msg);
    }
  }
  sub_14000CCD0();
  return LODWORD(Msg.wParam);
}

