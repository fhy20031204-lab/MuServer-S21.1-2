using System.Net;
using System.Net.Sockets;

namespace MuServer.DataServer;

/// <summary>自检回环对端：Connection 交给真实 handler，Client 接收 wire 帧。</summary>
internal sealed class CrossServerTestPeer : IDisposable
{
    public TcpClient Client { get; }
    public ServerConnection Connection { get; }
    private CrossServerTestPeer(TcpClient client, TcpClient server)
    {
        Client = client;
        Connection = new ServerConnection(1, server);
    }

    public static async Task<CrossServerTestPeer> OpenAsync(CancellationToken token)
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var client = new TcpClient { NoDelay = true };
        try
        {
            await client.ConnectAsync(IPAddress.Loopback, ((IPEndPoint)listener.LocalEndpoint).Port, token);
            var server = await listener.AcceptTcpClientAsync(token);
            server.NoDelay = true;
            return new CrossServerTestPeer(client, server);
        }
        catch { client.Dispose(); throw; }
    }

    public async Task<byte[]> ReadAsync(int size, CancellationToken token)
    {
        var frame = new byte[size];
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(5));
        await Client.GetStream().ReadExactlyAsync(frame, deadline.Token);
        return frame;
    }

    public void Dispose() { Client.Dispose(); Connection.Client.Dispose(); }
}
