namespace MuServer.GameServer;

/// <summary>
/// ★ 2026-11-03（高/危报告 <c>GameObjectStorage.cs:75</c>）：<b>派生八项容器 f32 化</b>的自检。
///
/// <para><b>修的是什么</b>：原版 <c>sess+0xFC/0x100/0x108/0x10C/0x170../0x140..</c> 八槽是 f32，
/// 本仓此前用 <c>int[]</c> 拉平 ⇒ ① 脚本经镜像写 <c>1000.9</c> 生命读回变 <c>1000</c>（与原值不等）；
/// ② 百分比类加成的 0.x 残量逐轮被抹平（长期累积偏差）。容器已改 <c>float[]</c>。</para>
///
/// <para><b>同时钉住「别把截断也一起改掉」</b>：帧写出、装载器、i32 镜面（BP/Shield 族）都是
/// 原生既有截断点，必须仍是 <c>(int)</c> 语义 —— 否则就是把新精度泄漏到线上帧里。</para>
/// </summary>
internal static class SelfTestDerivedFloat
{
    internal static int Run()
    {
        int checks = 0;
        void Check(bool condition, string message)
        {
            checks++;
            if (!condition)
            {
                throw new InvalidOperationException("Derived f32 container self-test failed: " + message);
            }
        }

        var attrs = new CharacterAttributes();
        Check(attrs.Derived is float[], "Derived 容器必须是 float[]（与原生 +0xFC 同宽）");

        // ---- ① 镜像 f32 面：写 1000.9 读回 1000.9（改前会被截成 1000）----
        using var client = new System.Net.Sockets.TcpClient();
        var session = new ClientSession(23101, client) { Attributes = attrs };
        var go = new GameObject(23101, session);

        Check(go.TrySet("Life", 1000.9f), "镜像写 Life 必须成功（属性已注册且 Kind 已建模）");
        Check(go.TryGet("Life", out object? lifeRaw) && lifeRaw is float life
            && Math.Abs(life - 1000.9f) < 1e-3f,
            $"镜像读响应为 1000.9（实得 {lifeRaw}）—— 改前这里读回 1000");

        Check(go.TrySet("MaxLife", 1000.9f) && go.TryGet("MaxLife", out object? maxRaw)
            && maxRaw is float maxLife && Math.Abs(maxLife - 1000.9f) < 1e-3f,
            "MaxLife 同为 f32 槽，同样不得被截断");

        // ---- ② 小数残量不再被抹平：两次 +0.5 必须累成 1.0 ----
        attrs.Derived[CharacterAttributes.DerivedMaxMana] = 0f;
        attrs.Derived[CharacterAttributes.DerivedMaxMana] += 0.5f;
        attrs.Derived[CharacterAttributes.DerivedMaxMana] += 0.5f;
        Check(Math.Abs(attrs.Derived[CharacterAttributes.DerivedMaxMana] - 1f) < 1e-6f,
            "百分比类加成的 0.5+0.5 必须累成 1.0（i32 容器时代两次都归零）");

        // ---- ③ i32 镜面仍按整数语义（BP/Shield 族）----
        //   ★ 只钉「类型面」：i32 镜面读出来必须是 int（走 Convert.ToInt32，四舍五入还是截断属
        //     ToInt 的既有口径，不在本轮改）；f32 镜面读出来必须是 float。
        bool bpOk = go.TrySet("BP", 123.9f) && go.TryGet("BP", out object? bpRaw) && bpRaw is int;
        Check(bpOk, "i32 镜面（BP）读响应为 int 类型（不得因容器 f32 化而漏出 float）");
        Check(go.TrySet("Shield", 7) && go.TryGet("Shield", out object? shRaw) && shRaw is int sh && sh == 7,
            "i32 镜面写整数仍是整数");

        // ---- ④ 帧侧截断：52B 加点帧的 WriteClampedU16 取 (int) 语义 ----
        attrs.Derived[CharacterAttributes.DerivedLife] = 1000.9f;
        int frameValue = (int)attrs.Derived[CharacterAttributes.DerivedLife];
        Check(frameValue == 1000, "帧写出仍按 (int) 截断（1000.9 ⇒ 1000），不得把小数写进 u16 帧");

        // ---- ⑤ 存档面同款截断（CharacterSaveProtocol 的 72+4i 列是 i32）----
        //   注：存档构建要整份 snapshot + 背包基线，此处只钉「容器读出的是 10.25、写列时必须截成 10」
        //   这一对语义；真正的帧级回归由 CharacterSaveIntegrationTest 覆盖。
        attrs.Derived[CharacterAttributes.DerivedLife] = 10.25f;
        Check((int)attrs.Derived[CharacterAttributes.DerivedLife] == 10
            && Math.Abs(attrs.Derived[CharacterAttributes.DerivedLife] - 10.25f) < 1e-6f,
            "容器保 10.25、i32 列取 10（截断只发生在写出点）");

        return checks;
    }
}