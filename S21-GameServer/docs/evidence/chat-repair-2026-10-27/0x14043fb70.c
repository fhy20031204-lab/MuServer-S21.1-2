// Source: ida_pseudo\GameServer_pseudo\shard_016.json key 0x14043fb70
  GetPrivateProfileStringA(
    aGameserverinfo_27,                         // "GameServerInfo"
    aServername,                                // "ServerName"
    &lpDefault__0,
    (LPSTR)(a1 + 60752),
    0x20u,
    aDataGameserver_27);                        // ".\\Data\\GameServerInfo - Common.dat"
  *(_DWORD *)(a1 + 60784) = GetPrivateProfileIntA(
                              aGameserverinfo_27,// "GameServerInfo"
  *(_DWORD *)(a1 + 60784) = GetPrivateProfileIntA(
                              aGameserverinfo_27,// "GameServerInfo"
                              aServercode_1,    // "ServerCode"
                              0,
                              aDataGameserver_27);// ".\\Data\\GameServerInfo - Common.dat"
  *(_DWORD *)(a1 + 60788) = GetPrivateProfileIntA(
                              aGameserverinfo_27,// "GameServerInfo"
                              aServerlock,      // "ServerLock"
                              0,
// Config instance at 0x1444C54F0; +60752 = 0x1444D4240 (ServerName[32]); +60784 = 0x1444D4260 (ServerCode).
