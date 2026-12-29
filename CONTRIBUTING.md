# 贡献指南

感谢考虑为 MU Server 逆向工程项目做出贡献！

## 贡献原则

### ✅ 欢迎的贡献

1. **逆向工程方法论改进**
   - Ghidra/IDA 脚本优化
   - 新的静态分析技术
   - 协议逆向工具增强

2. **文档完善**
   - 技术细节补充
   - 分析报告修正
   - 使用指南改进

3. **代码质量提升**
   - Bug 修复
   - 性能优化
   - 测试覆盖率提升
   - 代码重构（保持行为兼容）

4. **工具链增强**
   - A/B 对拍工具改进
   - 自动化脚本增强
   - CI/CD 流程建立



## 开发流程

### 1. Fork 并克隆

```bash
git clone https://github.com/<你的账号>/mu-server.git
cd mu-server
```

### 2. 创建功能分支

```bash
git checkout -b feature/your-feature-name
# 或
git checkout -b fix/bug-description
```

### 3. 开发与测试

```bash
# 构建（解决方案在仓库根目录，共 10 个项目）
dotnet build MU.Server.sln -c Release

# 运行测试
dotnet test

# 自检（以 DataServer 为例）
dotnet S21-DataServer/src/bin/Release/net8.0/DataServer.Rewrite.dll --self-test
```

### 4. 提交规范

使用清晰的提交信息：

```
类型: 简短描述（50 字符内）

详细说明（可选，72 字符换行）：
- 变更点 1
- 变更点 2

相关 Issue: #123
```

**类型**：
- `feat`: 新功能
- `fix`: Bug 修复
- `docs`: 文档更新
- `refactor`: 代码重构
- `test`: 测试增强
- `tool`: 工具改进
- `reverse`: 逆向分析新发现

### 5. 提交 Pull Request

1. Push 到你的 Fork
2. 在 GitHub 上创建 Pull Request
3. 描述你的修改内容和动机
4. 等待代码审查

## 代码规范

### C# 代码

遵循 .NET 编码约定：

```csharp
// ✅ 好
public class DataServerHost
{
    private readonly ILogger _logger;
    
    public async Task<bool> ProcessFrameAsync(byte[] frame)
    {
        // 清晰的业务逻辑
    }
}

// ❌ 避免
public class ds_host  // 不符合 C# 命名
{
    void p(byte[] f)  // 含义不清
    {
        // 混乱的逻辑
    }
}
```

### 文档规范

- 使用中文撰写（技术术语可用英文）
- Markdown 格式
- 包含代码示例
- 附带参考来源（如 IDA 地址、Ghidra 函数名）

### 提交规范

```bash
# ✅ 好的提交
git commit -m "fix: 修复 DataServer 0x75/10 读写反转问题

- 交换 CReadArtifactSlot 和 CWriteArtifactSlot 的注册
- 添加 A/B 对拍验证
- 更新文档说明

Fixes #42"

# ❌ 避免
git commit -m "update"
git commit -m "fix bug"
```

## 测试要求

### 最低要求

- [ ] 代码可以编译通过（0 错误 0 警告）
- [ ] 不破坏已有的自检测试
- [ ] 添加必要的单元测试（新功能）

### 推荐测试

- [ ] A/B 对拍通过（DataServer 修改）
- [ ] 集成测试通过
- [ ] 与原版行为一致性验证

## 原版材料与脱壳件

本仓库**包含** S21 六服的脱壳二进制（`artifacts/unpacked-s21/`，约 194 MiB），用于静态分析与行为对拍。
这些文件版权归 MUDevs 所有，随仓分发仅供研究 —— 详见 [NOTICE.md](NOTICE.md)。

**请勿在 PR 里追加原版材料**：

- ❌ 不要提交新的原版二进制副本（其他季的脱壳件、IDA 数据库、内存转储）
- ❌ 不要提交 MUDevs 发行包数据表（`S21-GameServer/Data/`）或官方 Lua API 文档全文
- ❌ 不要提交反编译源码的直接复制

**若更换了脱壳件本身**（例如改用另一批转储产物），必须同时更新 `artifacts/unpacked-s21/SHA256SUMS.txt` —— CI 会复验校验值，对不上直接失败。

**若贡献逆向结论**，请在 PR 里给出可复跑的取证路径（工具 + RVA + 步骤），而不是结论断言。

---

## 逆向分析贡献

### 提交新的逆向发现

创建结构化报告：

```markdown
# [服务端名]_[功能模块]_分析报告_YYYY-MM-DD

## 一、发现摘要
简短描述你的发现

## 二、分析过程
1. 使用的工具（IDA/Ghidra/x64dbg）
2. 关键地址/函数
3. 推理链

## 三、技术细节
协议格式 / 算法实现 / 数据结构

## 四、验证方法
如何验证你的结论

## 五、相关文件
- IDA 伪代码导出
- Ghidra 脚本
- 测试数据
```

按用途放置：项目级汇总放 `文档/`，服务端专项放 `S2X-*Server/docs/`。索引在 `文档/README.md`。

## 问题反馈

### Bug 报告

使用 GitHub Issues，包含：

1. **环境信息**：OS、.NET 版本、数据库版本
2. **复现步骤**：清晰的步骤列表
3. **期望行为** vs **实际行为**
4. **日志输出**：相关的错误日志
5. **原版对比**：是否与原版行为不一致

### 功能请求

说明：

1. **用例**：为什么需要这个功能
2. **技术可行性**：是否有逆向证据支持
3. **优先级**：对项目的重要性

## 代码审查

所有 PR 都需要通过代码审查：

- ✅ 代码质量
- ✅ 测试覆盖
- ✅ 文档完整性
- ✅ 符合贡献原则
- ✅ 不包含敏感信息

## 许可协议

贡献代码即表示你同意：

1. 你的贡献采用与本项目相同的许可（研究与教育用途）
2. 你的贡献不包含原版服务端的直接反编译代码
3. 你的贡献不包含 MUDevs 源码的直接复制，也不包含原版发行包数据表 / 官方文档全文的再分发
4. 你拥有提交内容的版权或已获得授权

---

**有问题？** 在 GitHub Issues 提问或查看 [文档索引](文档/README.md)。
