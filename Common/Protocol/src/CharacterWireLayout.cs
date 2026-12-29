namespace MuServer.Protocol;

/// <summary>S21 select/save contract. Offsets include the ten-byte DEVS header.
/// DS sub_1400210D0 stack frame (packet base rsp+80h), GS sub_140405210,
/// and DS sub_1400239D0 agree on these fields.</summary>
public static class CharacterWireLayout
{
    /// <summary>DS 0x04 选角回帧总长（原版 DS <c>sub_1400210D0</c> 的 9152 立即数）。</summary>
    public const int SelectLength = 9152;

    /// <summary>
    /// 原版 0x30 保存请求的**声明帧长**（含 10B DEVS 头）。取证锚 = GS <c>sub_14034D990</c>
    /// <c>0x14034daa0: Size = 9092</c>，<c>Size</c> 直接作为发送长度进
    /// <c>sub_1404CA2E0(qword_144829228, &amp;n56, Size)</c>（<c>&amp;n56</c> 即 0x38 标记处 = 帧首）。
    /// DS 侧保存路径没有长度门（全 DS 码段 9000..9400 只有上面那个 9152 一个立即数），
    /// 实际消费到的最后一字节是 9089 ⇒ <c>[9090..9091]</c> 是原版携带但不被读的尾两字节。
    /// </summary>
    public const int SaveLength = 9092;

    public const int Ruud = 7424;
    public const int Reset = 7428;
    public const int MasterReset = 7432;
    public const int EnhanceReset = 7436;
    public const int DngPvpPoint = 7452;
    public const int CoinInventory = 7456;
    public const int CoinInventoryLength = 1673;
    public const int SaveCoinInventory = 7408;
    public const int LastGate = 9132;
    public const int CharacterIndex = 9144;
}
