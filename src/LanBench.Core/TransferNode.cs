using System.Buffers;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;

namespace LanBench.Core;

public sealed class TransferNode : IAsyncDisposable
{
    private readonly TcpListener listener;
    private readonly CancellationTokenSource lifetime = new();
    private readonly ConcurrentDictionary<int, Task> handlers = new();
    private readonly ConcurrentDictionary<int, TcpClient> clients = new();
    private readonly object receiveGate = new();
    private readonly HashSet<int> streamIds = [];
    private CancellationTokenSource receiveStop = new();
    private Guid? receiveSession;
    private IPAddress? receiveAddress;
    private int expectedStreams;
    private bool receiving;
    private int sequence;
    private int sendActive;
    private CancellationTokenSource? outgoingStop;
    private long sentBytes, receivedBytes, confirmedBytes;
    private string remoteName = "No active session";
    private Task? acceptTask;
    public IPAddress Address { get; }
    public int Port { get; private set; }
    public event Action<string>? Status;
    public bool Receiving { get { lock (receiveGate) return receiving; } }
    public bool Busy { get { lock (receiveGate) return receiveSession.HasValue; } }
    public bool Sending => Volatile.Read(ref sendActive) != 0;
    public void StopOutgoing() { lock (receiveGate) outgoingStop?.Cancel(); }
    public TransferNode(IPAddress address, int port = Defaults.DataPort)
    {
        Address = address;
        listener = new TcpListener(address, port);
    }
    public void Start()
    {
        listener.Start(64);
        Port = ((IPEndPoint)listener.LocalEndpoint).Port;
        acceptTask = AcceptAsync();
    }
    public void SetReceiving(bool enabled)
    {
        lock (receiveGate)
        {
            receiving = enabled;
            if (!enabled) receiveStop.Cancel();
            else if (receiveStop.IsCancellationRequested)
            {
                receiveStop.Dispose();
                receiveStop = new();
            }
        }
        Status?.Invoke(enabled ? "Available for peer tests" : "Paused: incoming tests refused");
    }
    public TransferSnapshot Snapshot() => new(Interlocked.Read(ref sentBytes), Interlocked.Read(ref receivedBytes), Interlocked.Read(ref confirmedBytes), clients.Count, Volatile.Read(ref remoteName));

    private async Task AcceptAsync()
    {
        try
        {
            while (!lifetime.IsCancellationRequested)
            {
                var client = await listener.AcceptTcpClientAsync(lifetime.Token);
                if (clients.Count >= 64) { client.Dispose(); continue; }
                int id = Interlocked.Increment(ref sequence);
                clients[id] = client;
                var task = ReceiveAsync(id, client);
                handlers[id] = task;
                _ = task.ContinueWith(_ => handlers.TryRemove(id, out var ignored), TaskScheduler.Default);
            }
        }
        catch (OperationCanceledException) { }
        catch (SocketException) when (lifetime.IsCancellationRequested) { }
        catch (Exception ex) { Status?.Invoke($"Listener error: {ex.Message}"); }
    }

    private async Task ReceiveAsync(int id, TcpClient client)
    {
        bool admitted = false;
        TransferHello? hello = null;
        byte[]? buffer = null;
        CancellationTokenSource? transferStop = null;
        Task? feedbackTask = null;
        long count = 0;
        try
        {
            client.NoDelay = true;
            using var stream = client.GetStream();
            using var handshake = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            handshake.CancelAfter(TimeSpan.FromSeconds(4));
            hello = await Wire.ReadJsonAsync<TransferHello>(stream, handshake.Token);
            if (hello.Operation == "pull")
            {
                await ServePullAsync(client, stream, hello, handshake.Token);
                return;
            }
            string? rejection = null;
            var peerAddress = ((IPEndPoint)client.Client.RemoteEndPoint!).Address;
            lock (receiveGate)
            {
                if (hello.Magic != "LanBench" || hello.Version != Defaults.Protocol || hello.Operation != "push" || hello.Session == Guid.Empty || hello.Streams is < 1 or > 32 || hello.Stream < 0 || hello.Stream >= hello.Streams || hello.Name is null || hello.Name.Length > 128)
                    rejection = "Incompatible or invalid LanBench handshake.";
                else if (!receiving) rejection = "Peer is not receiving: paused. Click Resume availability on that device.";
                else if (receiveSession.HasValue && (receiveSession != hello.Session || !Equals(receiveAddress, peerAddress) || expectedStreams != hello.Streams)) rejection = "Receiver is busy with another sender.";
                else if (!streamIds.Add(hello.Stream)) rejection = "Duplicate stream.";
                else
                {
                    receiveSession = hello.Session;
                    receiveAddress = peerAddress;
                    expectedStreams = hello.Streams;
                    transferStop = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token, receiveStop.Token);
                    admitted = true;
                    Volatile.Write(ref remoteName, $"{hello.Name} · {peerAddress}");
                }
            }
            await Wire.WriteJsonAsync(stream, new TransferReply(admitted, rejection ?? "Ready"), handshake.Token);
            if (!admitted) return;
            if (hello.Stream == 0) Status?.Invoke($"RX <- {hello.Name} / {peerAddress} ({hello.Streams} streams)");
            var token = transferStop!.Token;
            feedbackTask = Task.Run(async () =>
            {
                byte[] ack = new byte[8];
                try
                {
                    while (!token.IsCancellationRequested)
                    {
                        await Task.Delay(250, token);
                        BinaryPrimitives.WriteInt64LittleEndian(ack, Interlocked.Read(ref count));
                        await stream.WriteAsync(ack, token);
                    }
                }
                catch (OperationCanceledException) { }
                catch (IOException) { transferStop.Cancel(); }
                catch (SocketException) { transferStop.Cancel(); }
            }, CancellationToken.None);
            buffer = ArrayPool<byte>.Shared.Rent(128 * 1024);
            while (true)
            {
                int size = await stream.ReadAsync(buffer.AsMemory(), token).AsTask().WaitAsync(TimeSpan.FromSeconds(10), token);
                if (size == 0) break;
                Interlocked.Add(ref count, size);
                Interlocked.Add(ref receivedBytes, size);
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException or SocketException or InvalidDataException or TimeoutException or System.Text.Json.JsonException) { }
        finally
        {
            transferStop?.Cancel();
            if (feedbackTask is not null) { try { await feedbackTask; } catch (ObjectDisposedException) { } }
            transferStop?.Dispose();
            if (buffer is not null) ArrayPool<byte>.Shared.Return(buffer);
            client.Dispose();
            clients.TryRemove(id, out _);
            if (admitted)
                lock (receiveGate)
                {
                    streamIds.Remove(hello!.Stream);
                    if (streamIds.Count == 0) { receiveSession = null; receiveAddress = null; }
                }
        }
    }

    public async Task SendAsync(IPAddress destination, int port, int streams, RateLimiter limiter, TimeSpan? duration, CancellationToken cancellationToken)
    {
        if (streams is < 1 or > 32) throw new ArgumentOutOfRangeException(nameof(streams));
        if (Interlocked.CompareExchange(ref sendActive, 1, 0) != 0) throw new InvalidOperationException("A sender is already running.");
        using var sessionStop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, lifetime.Token);
        lock (receiveGate) outgoingStop = sessionStop;
        if (duration.HasValue) sessionStop.CancelAfter(duration.Value);
        Guid session = Guid.NewGuid();
        Volatile.Write(ref remoteName, destination.ToString());
        try
        {
            var tasks = Enumerable.Range(0, streams).Select(i => Task.Run(async () =>
            {
                try { await SendStreamAsync(destination, port, i, streams, session, limiter, sessionStop.Token); }
                catch { sessionStop.Cancel(); throw; }
            }, CancellationToken.None)).ToArray();
            try { await Task.WhenAll(tasks); }
            catch
            {
                var failure = tasks.Where(t => t.IsFaulted).SelectMany(t => t.Exception!.Flatten().InnerExceptions).FirstOrDefault(e => e is not OperationCanceledException);
                if (failure is not null) throw failure;
                if (!cancellationToken.IsCancellationRequested && !lifetime.IsCancellationRequested && !duration.HasValue) throw;
            }
        }
        finally { lock (receiveGate) outgoingStop = null; Interlocked.Exchange(ref sendActive, 0); }
    }

    // A pull is an application-only request. The return address is always the TCP
    // requester's address; a peer cannot ask us to send to a third device.
    private async Task ServePullAsync(TcpClient client, NetworkStream stream, TransferHello hello, CancellationToken handshake)
    {
        string? rejection = null;
        if (hello.Magic != "LanBench" || hello.Version != Defaults.Protocol || hello.Session == Guid.Empty ||
            hello.Name is null || hello.Name.Length > 128 || hello.Streams is < 1 or > 32 ||
            hello.ReturnPort is < 1024 or > 65535 || !double.IsFinite(hello.RateMbps) ||
            hello.RateMbps is < 0 or > 1_000_000 || hello.DurationSeconds is < 0 or > 86400)
            rejection = "Invalid pull request.";
        else if (!Receiving) rejection = "Peer is paused. Click Resume availability on that device.";
        else if (Sending) rejection = "Peer already has an active sender.";
        await Wire.WriteJsonAsync(stream, new TransferReply(rejection is null, rejection ?? "Pull accepted"), handshake);
        if (rejection is not null) return;

        CancellationTokenSource sessionStop;
        lock (receiveGate)
        {
            if (!receiving) return;
            sessionStop = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token, receiveStop.Token);
        }
        using var session = sessionStop;
        var address = ((IPEndPoint)client.Client.RemoteEndPoint!).Address;
        var cap = new RateLimiter { Mbps = hello.RateMbps };
        Status?.Invoke($"TX -> {hello.Name} / {address} (peer requested pull, {hello.Streams} streams)");
        var heartbeat = Task.Run(async () =>
        {
            try
            {
                while (true)
                {
                    var update = await Wire.ReadJsonAsync<PullHeartbeat>(stream, session.Token).WaitAsync(TimeSpan.FromSeconds(3), session.Token);
                    if (!double.IsFinite(update.RateMbps) || update.RateMbps is < 0 or > 1_000_000) break;
                    if (cap.Mbps != update.RateMbps) cap.Mbps = update.RateMbps;
                }
            }
            catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException or TimeoutException or InvalidDataException or System.Text.Json.JsonException) { }
            finally { session.Cancel(); }
        });
        string outcome = "Pull completed";
        bool success = true;
        try
        {
            await SendAsync(address, hello.ReturnPort, hello.Streams, cap,
                hello.DurationSeconds == 0 ? null : TimeSpan.FromSeconds(hello.DurationSeconds), session.Token);
            if (session.IsCancellationRequested) { success = false; outcome = "Peer paused or pull connection ended."; }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { outcome = ex.Message; success = false; }
        finally
        {
            session.Cancel(); await heartbeat;
        }
        Status?.Invoke($"Peer-requested TX ended: {outcome}");
        using var finish = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        finish.CancelAfter(1000);
        await Wire.WriteJsonAsync(stream, new TransferReply(success, outcome), finish.Token);
    }

    public async Task PullAsync(IPAddress peer, int port, int streams, RateLimiter limiter, TimeSpan? duration, CancellationToken token)
    {
        if (!Receiving) throw new InvalidOperationException("Resume local availability before pulling.");
        using var client = new TcpClient(new IPEndPoint(Address, 0)) { NoDelay = true };
        using var connect = CancellationTokenSource.CreateLinkedTokenSource(token, lifetime.Token);
        connect.CancelAfter(TimeSpan.FromSeconds(4));
        await client.ConnectAsync(peer, port, connect.Token);
        using var stream = client.GetStream();
        await Wire.WriteJsonAsync(stream, new TransferHello("LanBench", Defaults.Protocol, Guid.NewGuid(), Environment.MachineName, 0, streams,
            "pull", Port, limiter.Mbps, duration.HasValue ? (int)duration.Value.TotalSeconds : 0), connect.Token);
        var reply = await Wire.ReadJsonAsync<TransferReply>(stream, connect.Token);
        if (!reply.Accepted) throw new IOException(reply.Message);
        using var session = CancellationTokenSource.CreateLinkedTokenSource(token, lifetime.Token);
        var updates = Task.Run(async () =>
        {
            try
            {
                while (true)
                {
                    await Wire.WriteJsonAsync(stream, new PullHeartbeat(limiter.Mbps), session.Token);
                    await Task.Delay(500, session.Token);
                }
            }
            catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException) { }
            finally { session.Cancel(); }
        });
        try
        {
            var completed = await Wire.ReadJsonAsync<TransferReply>(stream, session.Token);
            if (!completed.Accepted) throw new IOException(completed.Message);
        }
        finally { session.Cancel(); await updates; }
    }

    private async Task SendStreamAsync(IPAddress destination, int port, int index, int streams, Guid session, RateLimiter limiter, CancellationToken token)
    {
        using var client = new TcpClient(new IPEndPoint(Address, 0)) { NoDelay = true };
        using var connectStop = CancellationTokenSource.CreateLinkedTokenSource(token);
        connectStop.CancelAfter(TimeSpan.FromSeconds(4));
        try { await client.ConnectAsync(destination, port, connectStop.Token); }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { throw new TimeoutException("Connection timed out. Check the receiver and its LAN firewall access."); }
        using var stream = client.GetStream();
        await Wire.WriteJsonAsync(stream, new TransferHello("LanBench", Defaults.Protocol, session, Environment.MachineName, index, streams), connectStop.Token);
        var response = await Wire.ReadJsonAsync<TransferReply>(stream, connectStop.Token);
        if (!response.Accepted) throw new IOException(response.Message);
        using var streamStop = CancellationTokenSource.CreateLinkedTokenSource(token);
        var sendToken = streamStop.Token;
        var feedback = Task.Run(async () =>
        {
            byte[] ack = new byte[8];
            long previous = 0;
            try
            {
                while (true)
                {
                    await stream.ReadExactlyAsync(ack, sendToken).AsTask().WaitAsync(TimeSpan.FromSeconds(5), sendToken);
                    long current = BinaryPrimitives.ReadInt64LittleEndian(ack);
                    if (current < previous) throw new InvalidDataException("Invalid receiver counter.");
                    Interlocked.Add(ref confirmedBytes, current - previous);
                    previous = current;
                }
            }
            finally { streamStop.Cancel(); }
        }, CancellationToken.None);
        byte[] payload = ArrayPool<byte>.Shared.Rent(65536);
        RandomNumberGenerator.Fill(payload);
        try
        {
            while (true)
            {
                int size = limiter.ChunkSize;
                await limiter.WaitAsync(size, sendToken);
                await stream.WriteAsync(payload.AsMemory(0, size), sendToken);
                Interlocked.Add(ref sentBytes, size);
            }
        }
        finally
        {
            streamStop.Cancel();
            ArrayPool<byte>.Shared.Return(payload);
            try { await feedback; }
            catch (OperationCanceledException) when (token.IsCancellationRequested || streamStop.IsCancellationRequested) { }
        }
    }

    public async ValueTask DisposeAsync()
    {
        lifetime.Cancel();
        listener.Stop();
        lock (receiveGate) receiveStop.Cancel();
        foreach (var client in clients.Values) client.Dispose();
        if (acceptTask is not null) await acceptTask;
        try { await Task.WhenAll(handlers.Values); } catch (ObjectDisposedException) { }
        receiveStop.Dispose();
        lifetime.Dispose();
    }
}
