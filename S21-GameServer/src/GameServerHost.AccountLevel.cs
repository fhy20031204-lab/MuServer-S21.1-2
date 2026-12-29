using System.Buffers.Binary;
using System.Globalization;

namespace MuServer.GameServer;

internal sealed partial class GameServerHost
{
    // 1403A3970 / JS BuildAccountLevelResponse: session@4, account@6,
    // opaque echo@24; reply level@32 and 20-byte expiry@34.
    internal void SendAccountLevelQuery(ClientSession session)
    {
        lock (session.ActionSync)
        {
            if (session.IsClosing || !session.Authenticated || string.IsNullOrEmpty(session.AccountId)
                || session.JoinLevelQueryAt != 0 || !TryGetJoinServerUpstream(out var js)) return;
            var frame = new byte[32]; frame[0] = 0xC1; frame[1] = 32; frame[2] = 5;
            BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(4), checked((ushort)session.Id));
            GameProtocol.WriteFixedString(frame.AsSpan(6, 11), session.AccountId);
            BinaryPrimitives.WriteInt64LittleEndian(frame.AsSpan(24), session.SessionToken);
            session.JoinLevelQueryAt = Environment.TickCount64;
            session.JoinLevelNextCheck = session.JoinLevelQueryAt + 60_000;
            if (!js.TrySendToUpstream(frame)) session.JoinLevelQueryAt = 0;
        }
    }

    private void HandleAccountLevelReply(byte[] frame)
    {
        if (frame.Length != 56 || frame[0] != 0xC1 || frame[1] != 56) return;
        int id = BinaryPrimitives.ReadUInt16LittleEndian(frame.AsSpan(4));
        if (_clientListener?.TryGetSession(id, out var session) != true || session is null) return;
        lock (session.ActionSync)
        {
            if (session.IsClosing || session.JoinLevelQueryAt == 0
                || session.AccountId != GameProtocol.ReadFixedString(frame.AsSpan(6, 11))
                || session.SessionToken != BinaryPrimitives.ReadInt64LittleEndian(frame.AsSpan(24)))
            { _log.Warn($"[AccountLevel] stale/mismatched reply for slot {id}; discarded"); return; }
            session.JoinLevelQueryAt = 0;
            session.JoinLevelNextCheck = Environment.TickCount64 + 60_000;
            ushort level = BinaryPrimitives.ReadUInt16LittleEndian(frame.AsSpan(32));
            // 0xFFFF is JS' missing-column sentinel, not a privileged account tier.
            if (level == ushort.MaxValue)
            { _log.Warn($"[AccountLevel] missing level for slot {id}; retaining previous tier"); return; }
            session.AccountLevel = level;
            session.AccountLevelLoaded = true;
            session.AccountExpireDate = GameProtocol.ReadFixedString(frame.AsSpan(34, 20));
            session.AccountExpireUnixTime = ParseAccountExpiry(session.AccountExpireDate);
            session.JoinLevelNextCheck = Environment.TickCount64 + 60_000;
            _log.Info($"[AccountLevel] session={id} level={level} expiry={session.AccountExpireDate}");

            // ★ 2026-11-03（高/危报告 GameServerConfig.cs:7 的 `ServerLock`）：**账号等级门槛**。
            //   一手：`0x1403A28F1` `movzx eax, word [rbx+0x34]`（JS 回包里的等级）
            //   → `cmp dword [0x1444D4264], eax` / `jle 放行` ⇒ `< ServerLock` 走拒登录支
            //   （同支里还读 `[0x1444D42A8]` IsBattleCoreServer 选 `C1 38` 帧形）。
            //   本仓的等级是**登录后异步装载**（JS 0x04/0x40 型查询），故门槛落在"等级到手"这一刻：
            //   命中即回 `C1 05 22 FE 06`（与封禁/票据不符同码）并拆会话。
            //   缺省 `ServerLock=0` ⇒ 恒不命中，行为与本轮之前逐字一致。
            if (_config.ServerLock > 0 && level < _config.ServerLock)
            {
                _log.Warn(
                    $"[ServerLock] session={id} level={level} < ServerLock={_config.ServerLock} " +
                    "⇒ 回 C1 05 22 FE 06 并拆会话（原生 :0x1403A28F1 的拒登录支）");
                _ = SendToClientAsync(session, JoinAuthProtocol.BuildClientLoginReply(JoinAuthProtocol.ClientAuthTokenMismatch));
                _clientListener?.DropSession(session);
            }
        }
    }

    internal static long ParseAccountExpiry(string value) =>
        DateTimeOffset.TryParseExact(value, new[] { "yyyy-MM-dd HH:mm:ss", "yyyy-MM-ddTHH:mm:ss" },
            CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var date) ? date.ToUnixTimeSeconds() : 0;

    private void TickAccountLevels()
    {
        if (_clientListener is null) return;
        long now = Environment.TickCount64;
        foreach (int id in _clientListener.SessionIds)
        {
            if (!_clientListener.TryGetSession(id, out var session) || session is null) continue;
            lock (session.ActionSync)
            {
                if (session.IsClosing || !session.CanActInGame()) continue;
                if (session.JoinLevelQueryAt != 0 && now - session.JoinLevelQueryAt >= 30_000)
                { session.JoinLevelQueryAt = 0; session.JoinLevelNextCheck = now + 60_000; }
                if (session.JoinLevelQueryAt == 0 && now >= session.JoinLevelNextCheck
                    && (!session.AccountLevelLoaded || session.AccountLevel > 0 && session.AccountExpireUnixTime > 0
                    && DateTimeOffset.UtcNow.ToUnixTimeSeconds() >= session.AccountExpireUnixTime))
                {
                    session.JoinLevelNextCheck = now + 60_000;
                    SendAccountLevelQuery(session);
                }
            }
        }
    }
}
