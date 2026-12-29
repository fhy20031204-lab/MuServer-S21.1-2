using System.Buffers.Binary;
using System.Text;

namespace MuServer.GameServer;

/// <summary>
/// Lua 侧 <c>Packet</c> 对象的托管实现 —— 对应官方文档
/// <c>Data/Scripts/Documentation/Server_LuaAPI_Documentation.md</c> 的 <c>### Packet</c> 段
/// 与 <c>Network_packets.txt</c>（西语使用说明）。
///
/// <para><b>接口（官方文档原文，逐条对齐）</b>：</para>
/// <code>
/// 构造   Packet()
/// 写     WriteByte(v)  WriteWord(v)  WriteDword(v)  WriteFloat(v)  WriteString(s, size)
/// 读     ReadByte()    ReadWord()    ReadDword()    ReadFloat()    ReadString(size)
/// </code>
///
/// <para><b>两条语义要点（一手依据）</b>：</para>
/// <list type="bullet">
/// <item><b>读游标是顺序前进的</b> —— <c>Network_packets.txt</c> 原文：
/// 「Cada vez que llamas a un método de lectura, este lee el dato correspondiente y avanza
/// un "cursor" interno」。⇒ 本类用 <c>_readCursor</c> 维护。</item>
/// <item><b>写是追加式的</b> —— 同上文档：「El objeto Packet tiene varios métodos para añadir
/// datos al final del paquete. Siempre se escriben en el orden en que los llamas.」
/// ⇒ 本类用 <c>_writer</c> 追加。</item>
/// </list>
///
/// <para><b>两种实例形态</b>（与 <c>Routes.lua</c> 的三态探测对应）：</para>
/// <list type="bullet">
/// <item><b>可写</b>（<see cref="LuaPacket()"/>）—— 脚本 <c>Packet()</c> 新建后逐字段写，
/// <c>Write*</c> 走 <c>_writer</c>。<b>写形态的 <c>ReadCursor</c> 无意义</b>（恒 0）。</item>
/// <item><b>可读</b>（<see cref="LuaPacket(ReadOnlySpan{byte})"/>）—— 引擎把收到的帧体递进来，
/// 脚本从游标 0 顺序读。★ 这两种形态<b>在本骨架里互不通用</b>：只读实例上 <c>Write*</c>
/// 会追加到独立 <c>_writer</c>，但 <see cref="ToArray"/> 会以 <c>_writer</c> 为准、
/// <b>丢弃</b>只读负载（见 <see cref="ToArray"/> 注释）——真机接线前不得依赖此行为。</item>
/// </list>
///
/// <para>⚠ <b>大小端</b>：官方文档未写明 <c>Packet</c> 内部的字节序。
/// 本实现按 MU 线格式惯例取 <b>小端</b>（与 <c>WriteWord</c>/<c>WriteDword</c> 对应的
/// 服务端既有 <c>C1/C2/C3/C4</c> 帧体一致）。
/// <b>这是唯一未经一手证据坐实的选择</b>，登记在
/// <c>docs/Lua桥接层规格_2026-09-19.md</c> §八 开账。</para>
///
/// <para><b>与 <c>Routes.lua</c> 的兼容</b>：该脚本的 <c>ReadRouteId</c> 做了三态探测
/// （<c>type(packet)=='userdata'</c> → <c>packet:ReadByte()</c>；
/// <c>table</c> → <c>read_byte</c> / <c>ReadByte</c> / <c>get_byte</c>）。
/// 本类作为 Lua userdata 暴露时应能命中第一条分支。</para>
/// </summary>
internal sealed class LuaPacket
{
    private readonly MemoryStream _writer = new();
    private readonly byte[] _buffer;
    private int _readCursor;

    /// <summary>创建一个空的<b>可写</b>包（<c>Packet()</c>）。</summary>
    public LuaPacket() => _buffer = Array.Empty<byte>();

    /// <summary>用既有字节创建一个<b>可读</b>包（引擎在 <c>OnPacketRecv</c> 里递给 Lua 的形态）。</summary>
    public LuaPacket(ReadOnlySpan<byte> payload)
    {
        _buffer = payload.ToArray();
        _readCursor = 0;
    }

    /// <summary>
    /// 当前包体长度。
    /// ★ 语义：<b>有写入时 = 已写入长度；未写入时 = 只读负载长度</b>。
    /// （只读实例上调用 <c>Write*</c> 会得到「只读负载 + 写入」的<b>和</b> —— 该混合形态
    /// 未取证，真机接线前不应出现。）
    /// </summary>
    public int Length => _writer.Length > 0 ? (int)_writer.Length : _buffer.Length;

    /// <summary>
    /// 已完成写入的包体（发送用）。
    /// ★ 只读实例（从未调用 <c>Write*</c>）返回原始负载 —— 这是 <c>OnPacketRecv</c>
    /// 回传场景的正确语义。
    /// ⚠ 只读实例<b>又</b>调用了 <c>Write*</c> 时，返回的是<b>仅写入部分</b>（负载被丢弃）——
    /// 未取证行为，登记规格 §八。
    /// </summary>
    public byte[] ToArray() => _writer.Length == 0 ? _buffer : _writer.ToArray();

    // ================================================================
    //  写 —— 对应官方文档 WriteByte / WriteWord / WriteDword / WriteFloat / WriteString
    // ================================================================

    /// <summary><c>WriteByte(value)</c> —— 1 字节。</summary>
    public void WriteByte(int value) => _writer.WriteByte((byte)value);

    /// <summary><c>WriteWord(value)</c> —— 2 字节，小端。</summary>
    public void WriteWord(int value)
    {
        Span<byte> scratch = stackalloc byte[2];
        BinaryPrimitives.WriteUInt16LittleEndian(scratch, (ushort)value);
        _writer.Write(scratch);
    }

    /// <summary><c>WriteDword(value)</c> —— 4 字节，小端。</summary>
    public void WriteDword(int value)
    {
        Span<byte> scratch = stackalloc byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(scratch, value);
        _writer.Write(scratch);
    }

    /// <summary><c>WriteFloat(value)</c> —— 4 字节 IEEE754，小端。</summary>
    public void WriteFloat(float value)
    {
        Span<byte> scratch = stackalloc byte[4];
        BinaryPrimitives.WriteSingleLittleEndian(scratch, value);
        _writer.Write(scratch);
    }

    /// <summary>
    /// <c>WriteString(text, size)</c> —— <b>定长</b>字符串，右侧补 <c>0x00</c>。
    /// 官方文档原文：「Escribe una cadena de texto, asegurando que ocupe exactamente
    /// tamaño_maximo bytes.」⇒ 超出则<b>截断</b>，不足则补零。
    /// </summary>
    public void WriteString(string? text, int size)
    {
        if (size <= 0)
        {
            return;
        }

        byte[] encoded = Encoding.ASCII.GetBytes(text ?? string.Empty);
        int count = Math.Min(encoded.Length, size);
        _writer.Write(encoded, 0, count);
        for (int index = count; index < size; index++)
        {
            _writer.WriteByte(0);
        }
    }

    // ================================================================
    //  读 —— 对应官方文档 ReadByte / ReadWord / ReadDword / ReadFloat / ReadString
    // ================================================================

    /// <summary><c>ReadByte()</c> —— 越界返回 0（Lua 侧无异常语义，见类文档）。</summary>
    public int ReadByte() => _readCursor + 1 <= _buffer.Length ? _buffer[_readCursor++] : 0;

    /// <summary><c>ReadWord()</c> —— 2 字节小端；越界返回 0。</summary>
    public int ReadWord()
    {
        if (_readCursor + 2 > _buffer.Length)
        {
            _readCursor = _buffer.Length;
            return 0;
        }

        int value = BinaryPrimitives.ReadUInt16LittleEndian(_buffer.AsSpan(_readCursor));
        _readCursor += 2;
        return value;
    }

    /// <summary><c>ReadDword()</c> —— 4 字节小端；越界返回 0。</summary>
    public int ReadDword()
    {
        if (_readCursor + 4 > _buffer.Length)
        {
            _readCursor = _buffer.Length;
            return 0;
        }

        int value = BinaryPrimitives.ReadInt32LittleEndian(_buffer.AsSpan(_readCursor));
        _readCursor += 4;
        return value;
    }

    /// <summary><c>ReadFloat()</c> —— 4 字节小端；越界返回 0。</summary>
    public float ReadFloat()
    {
        if (_readCursor + 4 > _buffer.Length)
        {
            _readCursor = _buffer.Length;
            return 0f;
        }

        float value = BinaryPrimitives.ReadSingleLittleEndian(_buffer.AsSpan(_readCursor));
        _readCursor += 4;
        return value;
    }

    /// <summary>
    /// <c>ReadString(size)</c> —— 读定长串，<b>遇到第一个 NUL 截断</b>。
    /// 官方文档给出的是 <c>p:ReadString(tamaño)</c> 形态（带长度参数）——
    /// 与 <c>Server_LuaAPI_Documentation.md</c> 的无参 <c>ReadString()</c> 表述不一致，
    /// 本实现取<b>带参</b>版本（<c>Network_packets.txt</c> 的写法更新）。
    /// <para>★ 游标<b>始终前进 <c>size</c> 字节</b>（指到下一字段），
    /// 即便字符串在 NUL 处提前结束 —— 这是「定长字段」的语义。</para>
    /// </summary>
    public string ReadString(int size)
    {
        if (size <= 0 || _readCursor >= _buffer.Length)
        {
            return string.Empty;
        }

        int available = Math.Min(size, _buffer.Length - _readCursor);
        int length = 0;
        while (length < available && _buffer[_readCursor + length] != 0)
        {
            length++;
        }

        string value = Encoding.ASCII.GetString(_buffer, _readCursor, length);
        _readCursor += available;
        return value;
    }

    /// <summary>调试用：当前读游标。</summary>
    public int ReadCursor => _readCursor;
}
