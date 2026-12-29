namespace MuServer.GameServer;

/// <summary>
/// 强化技能树**可用性判据** —— 逐行复刻原生 <c>sub_14003DB20</c>（RVA <c>0x3DB20</c>，纯判据函数：
/// 只读全局与对象字段、返回 <c>al</c>，无副作用）。
///
/// <code>
/// 0x14003DB20  cmp dword [0x1444D4984], 0     ; EnhanceSkillTree
/// 0x14003DB27  je  false
/// 0x14003DB29  cmp dword [0x1444D4970], 0     ; MasterSkillTree
/// 0x14003DB30  je  false
/// 0x14003DB32  mov eax, 0x190                 ; 400
/// 0x14003DB37  cmp word [obj+0xB8], ax        ; Level（I16）
/// 0x14003DB3E  jl  false
/// 0x14003DB40  movzx edx, byte [obj+0xB7]     ; ChangeUp（U8）
/// 0x14003DB47  cmp dl, 2
/// 0x14003DB4A  jb  false
/// 0x14003DB4C  mov eax, [0x1444D4980]         ; MasterSkillTreeMaxLevel（部署 = 400）
/// 0x14003DB52  cmp dword [obj+0x784], eax     ; MasterLevel（I32）
/// 0x14003DB58  jl  false
/// 0x14003DB5A  cmp dl, 3                      ; ChangeUp 再判 ≥ 3
/// 0x14003DB5D  jb  false
/// 0x14003DB5F  mov al, 1 ; ret
/// </code>
///
/// <para><b>注意门序</b>：<c>ChangeUp</c> 被查了两次（先 ≥2、再 ≥3）—— 最终等价于 ≥3，
/// 但<b>照抄两遍</b>，因为中间夹着 MasterLevel 门：一旦以后有人把中间那道门挪走，
/// 「≥2」这一档就会暴露出来（原版就这形状，不自作聪明合并）。</para>
///
/// <para><b>用途</b>：原版在 <c>0x7E 01</c>（主树加点）等入口用它当总门。
/// 本仓此前只有 <c>EnhancePassiveEnabled</c>（自造开关）⇒ 部署件把 <c>EnhanceSkillTree</c> 置 0
/// 也照样能加点。缺省键值都是部署实测值（1/1/400）⇒ 与本轮之前行为一致。</para>
/// </summary>
internal static class EnhanceSkillTreeGate
{
    /// <summary>原生 <c>mov eax, 0x190</c> —— 强化树要求的角色等级下限。</summary>
    public const int RequiredLevel = 400;

    /// <summary>原生两处 <c>cmp dl, …</c> 的第二次（最终生效值）。</summary>
    public const int RequiredChangeUp = 3;

    /// <summary>按原生门序判定（<paramref name="level"/> = <c>obj+0xB8</c>，<paramref name="changeUp"/> = <c>obj+0xB7</c>，
    /// <paramref name="masterLevel"/> = <c>obj+0x784</c>）。</summary>
    public static bool CanUse(GameServerConfig config, int level, int changeUp, int masterLevel)
    {
        ArgumentNullException.ThrowIfNull(config);

        if (config.EnhanceSkillTree == 0)
        {
            return false;
        }

        if (config.MasterSkillTree == 0)
        {
            return false;
        }

        if (level < RequiredLevel)
        {
            return false;
        }

        // 原生第一道 ChangeUp 门（≥2）—— 见类注释「照抄两遍」的理由
        if (changeUp < 2)
        {
            return false;
        }

        if (masterLevel < config.MasterSkillTreeMaxLevel)
        {
            return false;
        }

        return changeUp >= RequiredChangeUp;
    }

    /// <summary>便捷重载：直接吃 <see cref="CharacterAttributes"/>。</summary>
    public static bool CanUse(GameServerConfig config, CharacterAttributes attributes)
    {
        ArgumentNullException.ThrowIfNull(attributes);
        return CanUse(config, attributes.Level, attributes.ChangeUp, attributes.MasterLevel);
    }
}