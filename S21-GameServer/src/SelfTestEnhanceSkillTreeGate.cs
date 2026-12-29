namespace MuServer.GameServer;

/// <summary>
/// ★ 2026-11-03（原生 `sub_14003DB20`）：强化树总门的六道判定回归钉。
/// 门序与字节一一对应（见 <see cref="EnhanceSkillTreeGate"/> 的类注释），任一门被改动都会红。
/// </summary>
internal static class SelfTestEnhanceSkillTreeGate
{
    internal static int Run()
    {
        int checks = 0;
        void Check(bool condition, string message)
        {
            checks++;
            if (!condition)
            {
                throw new InvalidOperationException("EnhanceSkillTreeGate self-test failed: " + message);
            }
        }

        var good = new GameServerConfig();   // 缺省：EnhanceSkillTree=1 · MasterSkillTree=1 · MaxLevel=400

        Check(good.EnhanceSkillTree == 1 && good.MasterSkillTree == 1 && good.MasterSkillTreeMaxLevel == 400,
            "缺省键值必须与部署件一致（1 / 1 / 400）");

        // ① 全满足（边界值）⇒ 放行
        Check(EnhanceSkillTreeGate.CanUse(good, 400, 3, 400),
            "边界：Level=400 ∧ ChangeUp=3 ∧ MasterLevel=400 ⇒ 放行");

        // ② EnhanceSkillTree = 0 ⇒ 拒（第一道门）
        Check(!EnhanceSkillTreeGate.CanUse(new GameServerConfig { EnhanceSkillTree = 0 }, 500, 3, 500),
            "EnhanceSkillTree=0 ⇒ 拒（第一道门）");

        // ③ MasterSkillTree = 0 ⇒ 拒（第二道门）
        Check(!EnhanceSkillTreeGate.CanUse(new GameServerConfig { MasterSkillTree = 0 }, 500, 3, 500),
            "MasterSkillTree=0 ⇒ 拒（第二道门）");

        // ④ Level < 400 ⇒ 拒（第三道：原生 mov eax,0x190）
        Check(!EnhanceSkillTreeGate.CanUse(good, 399, 3, 400),
            "Level=399 ⇒ 拒（< 0x190 = 400）");

        // ⑤ ChangeUp 第二道门：≥2 过、但最终要求 ≥3
        Check(!EnhanceSkillTreeGate.CanUse(good, 400, 2, 400),
            "ChangeUp=2 ⇒ 拒（原生 0x14003DB5A 的 cmp dl,3）");

        // ⑥ MasterLevel < MasterSkillTreeMaxLevel ⇒ 拒（第四道）
        Check(!EnhanceSkillTreeGate.CanUse(good, 400, 3, 399),
            "MasterLevel=399 < 400 ⇒ 拒");

        // ⑦ 调高上限后 MasterLevel 边界跟随配置（而非硬编码 400）
        var raised = new GameServerConfig { MasterSkillTreeMaxLevel = 950 };
        Check(!EnhanceSkillTreeGate.CanUse(raised, 400, 3, 400)
              && EnhanceSkillTreeGate.CanUse(raised, 400, 3, 950),
            "MasterSkillTreeMaxLevel=950 ⇒ 400 拒 / 950 放（上限取自配置，不写死）");

        return checks;
    }
}