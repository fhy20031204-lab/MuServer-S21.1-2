using System.Text;

namespace MuServer.ConnectServer;

internal static class TestProgram
{
    public static async Task<int> Main(string[] args)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        Console.OutputEncoding = Encoding.UTF8;
        if (args.Contains("--integration-test", StringComparer.OrdinalIgnoreCase))
            await IntegrationSelfTest.RunAsync().ConfigureAwait(false);
        else if (args.Contains("--repair35", StringComparer.OrdinalIgnoreCase))
            return SelfTest.Repair35Regression() ? 0 : 1;
        else SelfTest.Run();
        return 0;
    }
}
