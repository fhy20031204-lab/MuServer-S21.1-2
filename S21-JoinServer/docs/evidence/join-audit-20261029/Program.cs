using System.Net;
using System.Net.Sockets;
using System.Reflection;
using MuServer.JoinServer;

// JS29-AUD-01/02 探针 —— 2026-10-30 起为防回归断言模式。
//
// 2026-10-29 的原模式以"两个缺陷都复现"为成功条件（容量 peak=2、HWID count=2、
// 两个 restore 都返回 1）。生产代码修复后，按总览《验证与维护》的要求改为期待
// 拒绝的回归断言：
//   * CAP：双端口争最后一个连接名额 —— 名额峰值必须钉在 1，且至少有一轮真实准入；
//   * HWID：不同账号争同一 HWID（屏障仓库固定"都到达门前后才放行"的交错）——
//     必须恰好一个 restore 返回 1、另一个返回 25，计数恰好 1。
// 屏障从 GetAccountRowAsync 移到 GetMembStatAsync：修复后的原子预占发生在
// GetMembStat 之后、GetAccountRow 之前，胜者先占、败者在 GetAccountRow 之前就被
// 拒绝，旧屏障位置在修复后会死等两个到达者。
string root = Path.GetFullPath("build/js-review-20261029");
Directory.CreateDirectory(root);
string allow = Path.Combine(root, "ip.txt");
File.WriteAllText(allow, "0\n\"127.0.0.1\"\nend\n");
using var log = new ServerLog(root);
var options = new JoinServerOptions { ListenPort=0, ConnectServerPort=0, MaxConnections=1,
    SilentAcceptSlotReclaimSeconds=0, ListHotReload=false, AllowableIpListPath=allow, StatusBroadcastSeconds=3600 };
await using var host = new JoinServerHost(options, log, new OfflineAccountRepository());
using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(35));
Task running = host.RunAsync(cancel.Token);
while (host.BoundPort == 0 || host.BoundConnectServerPort == 0) await Task.Delay(10);
var field = typeof(JoinServerHost).GetField("_connectionsById", BindingFlags.NonPublic|BindingFlags.Instance)!;
object map = field.GetValue(host)!;
int Count() => (int)map.GetType().GetProperty("Count")!.GetValue(map)!;
int max = 0, attempt = 0, admittedRounds = 0;
const int Rounds = 60;
for (; attempt < Rounds; attempt++) {
    using var a = new TcpClient(); using var b = new TcpClient();
    await Task.WhenAll(a.ConnectAsync(IPAddress.Loopback,host.BoundPort), b.ConnectAsync(IPAddress.Loopback,host.BoundConnectServerPort));
    await Task.Delay(3);
    int live = Count();
    max = Math.Max(max, live);
    if (live == 1) admittedRounds++;
    a.Dispose(); b.Dispose();
    for(int wait=0; Count()>0 && wait<200; wait++) await Task.Delay(1);
}
bool capacityHeld = max == 1 && admittedRounds > 0;
Console.WriteLine($"CAP_REGRESSION maxConnections=1 peak={max} rounds={attempt} admittedRounds={admittedRounds} held={capacityHeld}");
cancel.Cancel();
try { await running; } catch(OperationCanceledException) { }

string limits = Path.Combine(root,"limits.txt");
File.WriteAllText(limits,"0\n1\nend\n1\n20 0\n21 0\nend\n");
using var cancel2 = new CancellationTokenSource(TimeSpan.FromSeconds(20));
var repo = new BarrierRepository();
await using var host2 = new JoinServerHost(options with {MaxConnections=10, AllowConnectionListPath=limits},log,repo);
Task running2 = host2.RunAsync(cancel2.Token);
while(host2.BoundPort==0) await Task.Delay(10);
using var x = new TcpClient(); using var y = new TcpClient();
await x.ConnectAsync(IPAddress.Loopback,host2.BoundPort);
await y.ConnectAsync(IPAddress.Loopback,host2.BoundPort);
async Task Register(TcpClient peer, ushort code) {
    await peer.GetStream().WriteAsync(JoinProtocol.BuildRegistration(new JoinProtocol.RegistrationRequest(1,55941,"Probe",code)));
    await peer.GetStream().ReadExactlyAsync(new byte[8],cancel2.Token);
}
await Register(x,20); await Register(y,21);
async Task<byte> Restore(TcpClient peer,string account) {
    byte[] frame=new byte[18]; frame[0]=0xC1; frame[1]=18; frame[2]=0x40; frame[4]=7;
    System.Text.Encoding.ASCII.GetBytes(account).CopyTo(frame,6);
    await peer.GetStream().WriteAsync(frame,cancel2.Token);
    byte[] response=new byte[80]; await peer.GetStream().ReadExactlyAsync(response,cancel2.Token);
    return response[46];
}
byte[] results=await Task.WhenAll(Restore(x,"probeone"),Restore(y,"probetwo"));
await Task.Delay(40);
var manager=(AllowConnectionManager)typeof(JoinServerHost).GetField("_connections",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(host2)!;
int observedHwidCount=manager.ConnectionCount(BarrierRepository.Hwid);
int acceptedCount=results.Count(result=>result==JoinProtocol.RestoreAccepted);
int refusedCount=results.Count(result=>result==JoinProtocol.RestoreFailed);
bool hwidHeld = acceptedCount==1 && refusedCount==1 && observedHwidCount==1;
Console.WriteLine($"HWID_REGRESSION limit={manager.MaxHardwareConnections} results={string.Join(',',results)} count={observedHwidCount} accepted={acceptedCount} refused={refusedCount} held={hwidHeld}");
x.Dispose(); y.Dispose(); cancel2.Cancel();
try {await running2;} catch(OperationCanceledException) {}
if(!capacityHeld)
    throw new InvalidOperationException(
        $"JS29-AUD-02 regression failed: MaxConnections=1 admitted a peak of {max} (admittedRounds={admittedRounds}); the accept-time capacity decision must stay atomic.");
if(!hwidHeld)
    throw new InvalidOperationException(
        $"JS29-AUD-01 regression failed: results={string.Join(',',results)} count={observedHwidCount}; exactly one restore must be accepted and the HWID counter must stay at the limit.");
Console.WriteLine("AUDIT REGRESSIONS HELD: JS29-AUD-01 and JS29-AUD-02 stay fixed under the audited interleavings.");

sealed class BarrierRepository : IAccountRepository {
    public const string Hwid="SAMEHWID";
    int arrived;
    readonly TaskCompletionSource gate=new(TaskCreationOptions.RunContinuationsAsynchronously);
    public Task<bool> IsHardwareBannedAsync(string h,CancellationToken c)=>Task.FromResult(false);
    public Task<string?> GetPasswordHashAsync(string a,CancellationToken c)=>Task.FromResult<string?>("pw");
    public async Task<MembStatRow?> GetMembStatAsync(string a,CancellationToken c) {
        // 屏障固定交错：两个 restore 都到达 HWID 门之前才放行。修复后的原子预占
        // 在这一步之后立即发生，因此恰好一个能占住限额 1 的名额。
        if(Interlocked.Increment(ref arrived)==2)gate.TrySetResult();
        await gate.Task.WaitAsync(c); return new MembStatRow("127.0.0.1",Hwid);
    }
    public Task<AccountRow?> GetAccountRowAsync(string a,CancellationToken c)=>Task.FromResult<AccountRow?>(new AccountRow("123",0,"pw",1,a));
    public Task<AccountLevelRow?> GetAccountLevelAsync(string a,CancellationToken c)=>Task.FromResult<AccountLevelRow?>(new(0,""));
    public Task<AccountIndexLookup> GetAccountIndexAsync(string a,CancellationToken c)=>Task.FromResult(AccountIndexLookup.Row(a=="probeone"?1:2));
    public Task ConnectMemberAsync(string a,string s,string i,string h,CancellationToken c)=>Task.CompletedTask;
    public Task DisconnectMemberAsync(string a,string s,string i,string h,CancellationToken c)=>Task.CompletedTask;
    public Task SetAccountLevelAsync(string a,ushort l,uint t,CancellationToken c)=>Task.CompletedTask;
}
