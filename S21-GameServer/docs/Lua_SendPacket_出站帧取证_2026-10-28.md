# Lua `SendPacket` 出站帧取证

日期：2026-10-28  
来源：仓库既有 S21 伪码；本次未重跑 IDA。

## 绑定链

- `ida_pseudo/GameServer_pseudo/shard_004.json`，`0x140080910`（`sub_140080910`）：把 `sub_14005C810` 的函数指针作为 upvalue 交给 `sub_140143C50` 闭包，并以 `SendPacket` 名注册 Lua 全局。
- `ida_pseudo/GameServer_pseudo/shard_003.json`，`0x14005C810`：实际构造客户端帧并调用发送函数。
- `S21-GameServer/docs/gs_sol2_registrar.tsv`：登记 `SendPacket → sub_14005C810`，与上述绑定伪码相符。

## 已证实布局

`sub_14005C810(index, head, packet)` 取 `Size = packet.end - packet.begin`，分配 `Size + 6` 字节，然后写入：

| 偏移 | 内容 |
|---:|---|
| 0 | `0xC2` |
| 1..2 | `Size + 6`，16 位大端长度 |
| 3 | `0xFE` |
| 4..5 | `head` 的低 16 位，大端 |
| 6.. | Packet 原始字节 |

随后 `memcpy` 负载并调用 `sub_14048E280(...)`。因此生产端使用 `C2 <lenHi> <lenLo> FE <headHi> <headLo> <payload>`；它不是按通用 C1 head 包装。

## 重写端落实

- `LuaBridgeHost.BuildSendPacketFrame` 按上述布局构帧，超出 16 位总长度时拒绝。
- `GameServerHost.CreateLuaPacketSender` 只向仍处于游戏态的目标会话调用真实下行 socket。
- `SelfTestLuaProductionGaps.RunAsync` 读取 loopback socket 字节并核对 C2 长度、FE 与大端 head。
