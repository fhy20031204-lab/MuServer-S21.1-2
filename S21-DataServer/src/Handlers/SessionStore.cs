using System.Collections.Concurrent;

namespace MuServer.DataServer.Handlers;

/// <summary>
/// 连接级登录会话上下文(2026-09-06 实机验收引入)。
/// 原版 DS 在登录链(0x01/0x02/0x04)处理时记住当前连接的账号上下文;
/// 后续 0x7C/0x10/0x90 等回包会把 Account/AccountIndex 填回,GS 校验失败则判 Invalid Account 并中断玩家世界初始化。
/// </summary>
internal sealed record SessionCtx(string Account, long AccountIndex, string Name, long CharacterIndex);

internal static class SessionStore
{
    private static readonly ConcurrentDictionary<int, SessionCtx> Map = new();

    public static void Track(int connectionId, SessionCtx ctx) => Map[connectionId] = ctx;
    public static bool TryGet(int connectionId, out SessionCtx ctx) => Map.TryGetValue(connectionId, out ctx!);
    public static void Drop(int connectionId) => Map.TryRemove(connectionId, out _);
}