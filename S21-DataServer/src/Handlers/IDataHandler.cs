namespace MuServer.DataServer.Handlers;

/// <summary>
/// 每 (head,sub) 一处理器，对应原生 FUN_1400287bd 的跳表分支。
/// 未实现分支由 HeadDispatcher 计入 Census 仅做 Hex 落盘，不崩链。
/// </summary>
internal interface IDataHandler
{
    byte Head { get; }
    byte? SubHead { get; }
    string Name { get; }
    Task HandleAsync(ReadOnlyMemory<byte> packet, ServerConnection connection, CancellationToken cancellationToken);
}
