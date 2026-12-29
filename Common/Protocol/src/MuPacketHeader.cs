namespace MuServer.Protocol;

public enum MuPacketHeader : byte
{
    ShortPlain = 0xC1,
    LongPlain = 0xC2,
    ShortEncrypted = 0xC3,
    LongEncrypted = 0xC4,

    /// <summary>DEVS 网络库帧(GS↔DataServer 真实线上格式,2026-09-05 抓包确认): [0]=0x38 [1]=len。</summary>
    DevsFrame = 0x38,
}
