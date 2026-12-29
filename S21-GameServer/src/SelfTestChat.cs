using System.Text;

namespace MuServer.GameServer;

internal static class SelfTestChat
{
    internal static int Run()
    {
        int checks = 0;
        void Check(bool value, string message)
        { checks++; if (!value) { throw new InvalidOperationException("chat: " + message); } }
        byte[] frame = ChatProtocol.Build("ABCDEFGHIJ", Encoding.UTF8.GetBytes("hello 世界"));
        Check(frame.Length == 137 && frame[0] == 0xC1 && frame[1] == 137 && frame[136] == 0,
            "fixed native frame length and trailing NUL");
        Check(ChatProtocol.TryRead(frame, out var read) && read!.Sender == "ABCDEFGHIJ"
            && Encoding.UTF8.GetString(read.Text) == "hello 世界", "ten-byte name and raw multibyte text round trip");
        Check(!ChatProtocol.TryRead(frame[..13], out _), "short payload rejected");
        byte[] blank = ChatProtocol.Build("Hero", "    "u8);
        Check(!ChatProtocol.TryRead(blank, out _), "whitespace-only text rejected");
        byte[] max = ChatProtocol.Build("Hero", Enumerable.Repeat((byte)'x', 200).ToArray());
        Check(ChatProtocol.TryRead(max, out read) && read!.Text.Length == 123, "native 123-byte text limit");
        byte[] leading = ChatProtocol.Build("Hero", " /test"u8);
        Check(ChatProtocol.TryRead(leading, out read) && read!.Prefix == 32, "leading spaces do not turn speech into a command");
        string deployed = Path.Combine(AppContext.BaseDirectory, "Data");
        var runtime = ChatRuntime.Load(Path.Combine(deployed, "Lang", "English.xml"),
            Path.Combine(deployed, "Util", "GameMaster.txt"), Path.Combine(deployed, "GameServerInfo - Command.dat"));
        Check(runtime.Commands["/chatblock"].Tag == 51 && runtime.Commands["/clearinv"].Tag == 35,
            "native language aliases replace inferred registry words");
        Check(!runtime.Commands.ContainsKey("/blockchat") && !runtime.Commands.ContainsKey("/clearinvent"),
            "unproven inferred aliases are not silently enabled");
        Check(runtime.Messages.TryGetValue(890, out string? unavailable)
            && unavailable is not null
            && unavailable.Contains("authentication server is offline", StringComparison.Ordinal),
            "native message 890 loaded from the deployed language table");
        Check(runtime.Messages.TryGetValue(DuplicateItemGuard.RejectMessageCode, out string? duplicate)
            && duplicate is not null
            && duplicate.Contains("duplicate item", StringComparison.Ordinal),
            "native message 482 (duplicate guard notice) loaded from the deployed language table");
        Check(runtime.GameMasters.Count == 0, "deployed native GM table contains no granted accounts");
        Check(runtime.Settings["/setmoney"].Switch && runtime.Settings["/setmoney"].GameMasterLevel == 0,
            "native command switches and GM levels loaded");
        return checks;
    }
}
