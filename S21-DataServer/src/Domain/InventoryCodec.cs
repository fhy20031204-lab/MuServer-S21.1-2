namespace MuServer.DataServer.Domain;

/// <summary>
/// 原生 Inventory 为 3776 bytes 定长 blob (0xEC0)，Header 后的二进制直接存盘。
/// 编解码与业务无关，仅做长度校验与透传，替换 1:1 硬编码 SQL 中的 "Inventory=?" 参数。
/// </summary>
internal static class InventoryCodec
{
    public const int InventorySize = 3776;
    public const int WarehouseSize = 1920;
    public const int MagicListSize = 180;

    public static bool IsValidInventory(ReadOnlySpan<byte> blob) => blob.Length == InventorySize;
    public static bool IsValidWarehouse(ReadOnlySpan<byte> blob) => blob.Length == WarehouseSize;

    public static byte[] Clone(ReadOnlySpan<byte> blob) => blob.ToArray();

    public static byte[] FromPacketSlice(ReadOnlySpan<byte> packet, int offset, int length)
    {
        if (offset < 0 || offset > packet.Length || length <= 0 || length > packet.Length - offset)
            throw new ArgumentOutOfRangeException(nameof(offset));
        return packet.Slice(offset, length).ToArray();
    }
}
