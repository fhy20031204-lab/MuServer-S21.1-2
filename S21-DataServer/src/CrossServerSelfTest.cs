namespace MuServer.DataServer;

internal static class CrossServerSelfTest
{
    public static async Task RunAsync()
    {
        await SelfTestCrossServerSerial.RunAsync();
        await SelfTestCrossServerQuest.RunAsync();
        await SelfTestCrossServerStorage.RunAsync();
        SelfTestCrossServerGuild.Run();
        await SelfTestCrossServerHost.RunAsync();
        Console.WriteLine("CROSS-SERVER TEST PASSED (scripted SQL + loopback TCP; no live database writes)");
    }
}
