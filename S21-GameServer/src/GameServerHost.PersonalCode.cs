namespace MuServer.GameServer;

internal sealed partial class GameServerHost
{
    /// <summary>
    /// 账号个人码门 —— 一手 <c>sub_1404A9040(sessionIndex, supplied, 10)</c>。
    /// 原生这一个函数被三族共用：仓库密码 <c>sub_1404BA3E0</c>（type 1/2，供串 = 包 <c>[6..15]</c>）、
    /// 角色删除 <c>sub_14041E180</c>（供串 = 包 <c>[14..]</c>）、公会退会/解散 <c>sub_140365390</c>
    /// （供串 = 0x53 的**名字2** 字段，判据内联三次）。故判据只有一份，住在本类。
    /// <para>★ <c>PersonalCodeCheck = 0</c> ⇒ 原生整体跳过比较并返回 1（**fail-open，是本包缺省**：
    /// <c>Data/GameServerInfo - Common.dat:145</c>）。旧实现把「未建模」伪装成「校验失败」，
    /// 使开关一开就玩家无法设/解仓库密码 —— 那是假拒，本刀改掉（G-38④）。</para>
    /// <para>⚠ EVIDENCE GAP（登记，不伪造）：原生账号码槽（会话 <c>+153..+166</c>）
    /// **没有任何 DS/DEVS 写点**，只有 Lua 侧两处 <c>strncpy_s</c>（<c>sub_14003F840</c> /
    /// <c>sub_14010E800</c>）与断线清零（<c>sub_1404A8540</c>）；本仓部署脚本树里
    /// <c>PersonalCode</c> / <c>gObjCheckPersonalCode</c> 零命中 ⇒ <see cref="ClientSession.PersonalCode"/>
    /// 目前只能是缺省空串 = 原生「未设码 ⇒ 恒过」形态。生产者另记 **G-39**。
    /// 同理，原生第三条形态的触发条件 <c>sub_1404E2140(&amp;unk_14468BC40, 65)</c>（特性表第 65 项）
    /// 本仓未建模 ⇒ 宽度只由可取证的 <c>PersonalCodeChange</c> 键决定。</para>
    /// </summary>
    internal bool AccountAcceptsPersonalCode(ClientSession session, ReadOnlySpan<byte> supplied)
    {
        if (!_config.PersonalCodeCheck) return true;

        bool prefixOnly = _config.PersonalCodeChange == 1;
        byte[] stored = PersonalCode.Slot(session.PersonalCode);
        if (PersonalCode.Matches(stored, supplied, prefixOnly)) return true;

        _log.Warn($"[PersonalCode] session {session.Id}: account code check failed " +
            $"(mode={(prefixOnly ? "prefix4" : "truncated")}) ⇒ native reject");
        return false;
    }
}
