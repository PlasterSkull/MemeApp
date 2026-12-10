using System.Collections.Concurrent;
using System.Text.Json;
using System.Security.Cryptography;
using System.Net.WebSockets;
using ActualLab.Fusion;
using ActualLab.Fusion.Server;
using ActualLab.Rpc;
using ActualLab.Rpc.Server;
using MemeApp.Accounts;
using MemeApp.Library.Server;
using MemeApp.Local.Contracts;
using MemeApp.Local.Services;
using MemeApp.Sync;
using MemeApp.Sync.Client;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

static void Check(bool value, string message)
{
    if (!value)
        throw new Exception(message);
}
static async Task ExpectDenied<T>(Func<Task> action) where T : Exception
{
    var denied = false;
    try { await action(); }
    catch (T) { denied = true; }
    Check(denied, "Unauthorized request unexpectedly succeeded");
}
static async Task Push(ILocalLibraryApi api, string token, OfflineOutbox outbox, CancellationToken ct)
{
    foreach (var operation in outbox.Pending())
    {
        var local = JsonSerializer.Deserialize<string[]>(operation.LocalValue)!;
        var json = await api.UpdateTags(token, operation.Id, operation.ItemId, operation.BaseRevision, local, ct);
        var result = JsonSerializer.Deserialize<TagUpdateResult>(json)!;
        if (result.Status == "conflict")
            outbox.RecordConflict(operation.Id, result.Revision, JsonSerializer.Serialize(result.Remote));
        else if (result.Status == "applied")
            outbox.Acknowledge(operation.Id);
        else
            throw new InvalidOperationException("Unknown server result.");
    }
}
static async Task PushReplica(ILocalLibraryApi api, string token, ReplicaStore replica, Guid itemId, CancellationToken ct)
{
    var operation = replica.Prepare(itemId);
    if (operation is null)
        return;
    var json = await api.UpdateTags(token, operation.Id, itemId, operation.BaseRevision,
        JsonSerializer.Deserialize<string[]>(operation.LocalValue)!, ct);
    var result = JsonSerializer.Deserialize<TagUpdateResult>(json)!;
    if (result.Status == "applied")
        replica.Applied(itemId, operation.Id, result.Revision, result.Value);
    else if (result.Status == "conflict")
        replica.Conflict(itemId, operation.Id, result.Revision, result.Remote);
    else
        throw new InvalidOperationException("Unknown server result.");
}

var directory = Path.Combine(Path.GetTempPath(), $"memeapp-rpc-{Guid.NewGuid():N}");
Directory.CreateDirectory(directory);
try
{
    var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Development" });
    builder.WebHost.UseUrls("http://127.0.0.1:0");
    builder.Logging.ClearProviders(); // Never write test credentials or bearer tokens to logs.
    builder.Services.AddDataProtection();
    builder.Services.AddSingleton<IDataProtectionProvider>(new EphemeralDataProtectionProvider());
    builder.Services.AddDbContext<AccountsDbContext>(o => o.UseSqlite($"Data Source={Path.Combine(directory, "accounts.sqlite")};Pooling=False"));
    builder.Services.AddMemeAccounts();
    builder.Services.AddSingleton<Mailbox>();
    builder.Services.AddSingleton<IAccountMailSender>(sp => sp.GetRequiredService<Mailbox>());
    builder.Services.AddSingleton(_ => args.Contains("--sqlite-sessions")
        ? new LocalSessions(Path.Combine(directory, "sessions.sqlite"))
        : new LocalSessions());
    builder.Services.AddSingleton(_ => new LibraryStore(Path.Combine(directory, "library.sqlite")));
    builder.Services.AddSingleton(_ => new ChunkedMediaStore(Path.Combine(directory, "media"), 8_000_000));
    var serverFusion = builder.Services.AddFusion(RpcServiceMode.Server);
    serverFusion.AddWebServer();
    serverFusion.AddService<ILocalLibraryApi, LocalLibraryApi>(RpcServiceMode.Server);
    builder.Services.AddLocalRpcFormats();
    await using var app = builder.Build();
    await using (var scope = app.Services.CreateAsyncScope())
        await scope.ServiceProvider.GetRequiredService<AccountsDbContext>().Database.EnsureCreatedAsync();
    app.UseWebSockets();
    var rejectedFrames = 0;
    app.UseBoundedWebSockets(512 * 1024, () => Interlocked.Increment(ref rejectedFrames));
    // Fusion 16 applies a smaller pre-handshake frame limit, so exercise the
    // application's independent fragmented-message limit on a draining endpoint.
    app.Map("/bounded-test", async context =>
    {
        using var socket = await context.WebSockets.AcceptWebSocketAsync();
        var buffer = new byte[8192];
        try {
            while (socket.State == WebSocketState.Open)
                await socket.ReceiveAsync(new ArraySegment<byte>(buffer), context.RequestAborted);
        }
        catch (WebSocketException) { }
    });
    app.MapRpcWebSocketServer();
    await app.StartAsync();
    try
    {
        ServiceProvider BuildClient()
        {
            var clientServices = new ServiceCollection();
            clientServices.AddLogging();
            var clientFusion = clientServices.AddFusion();
            clientFusion.Rpc.AddWebSocketClient(app.Urls.Single());
            clientFusion.AddClient<ILocalLibraryApi>();
            clientServices.AddLocalRpcFormats();
#pragma warning disable ASP0000 // Independent test clients must not share the server's service provider.
            return clientServices.BuildServiceProvider();
#pragma warning restore ASP0000
        }
        await using var clientProvider = BuildClient();
        await using var bobProvider = BuildClient();
        var api = clientProvider.GetRequiredService<ILocalLibraryApi>();
        var bobApi = bobProvider.GetRequiredService<ILocalLibraryApi>();
        var mailbox = app.Services.GetRequiredService<Mailbox>();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var ct = timeout.Token;
        const string password = "Pass123456!x";
        Check(await api.Register("alice", "alice@example.test", password, ct), "Alice registration failed");
        for (var i = 0; i < 8; i++)
            await api.RequestPasswordReset("missing@example.test", ct);
        await ExpectDenied<InvalidOperationException>(() => api.RequestPasswordReset("missing@example.test", ct));
        Check(await api.Login("alice", password, ct) is null, "Unconfirmed login succeeded");
        await api.ResendConfirmation("alice@example.test", ct);
        var aliceMail = mailbox.Get("alice@example.test");
        Check(await api.Confirm(aliceMail.UserId, aliceMail.Token, ct), "Alice confirmation failed");
        var alice = await api.Login("ALICE", password, ct) ?? throw new Exception("Alice login failed");
        Check(await bobApi.Register("bob", "bob@example.test", password, ct), "Bob registration failed");
        var bobMail = mailbox.Get("bob@example.test");
        Check(await bobApi.Confirm(bobMail.UserId, bobMail.Token, ct), "Bob confirmation failed");
        var bob = await bobApi.Login("bob@example.test", password, ct) ?? throw new Exception("Bob login failed");
        // A separate account keeps lockout and rate-limit state independent of the other scenarios.
        Check(await api.Register("locked", "locked@example.test", password, ct), "Lockout test registration failed");
        var lockedMail = mailbox.Get("locked@example.test");
        Check(await api.Confirm(lockedMail.UserId, lockedMail.Token, ct), "Lockout test confirmation failed");
        var lockedSession = await api.Login("locked", password, ct) ?? throw new Exception("Lockout test login failed");
        var lockedSession2 = await bobApi.Login("locked", password, ct) ?? throw new Exception("Second lockout test login failed");
        var lockedItem = Guid.NewGuid();
        await api.Create(lockedSession, Guid.NewGuid(), lockedItem, ["before"], ct);
        for (var i = 0; i < 5; i++)
            Check(await api.Login("locked", "wrong-password", ct) is null, "Incorrect password accepted");
        await ExpectDenied<UnauthorizedAccessException>(() => api.WhoAmI(lockedSession, ct));
        await ExpectDenied<UnauthorizedAccessException>(() => bobApi.Read(lockedSession2, lockedItem, ct));
        var deniedItem = Guid.NewGuid();
        await ExpectDenied<UnauthorizedAccessException>(() => api.Create(lockedSession, Guid.NewGuid(), deniedItem, [], ct));
        Check(await bobApi.WhoAmI(bob, ct) == bobMail.UserId, "Lockout affected another user");
        await using (var scope = app.Services.CreateAsyncScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser>>();
            var user = await users.FindByIdAsync(lockedMail.UserId) ?? throw new Exception("Lockout test user missing");
            Check(await users.IsLockedOutAsync(user), "Failed passwords did not cause lockout");
            Check((await users.SetLockoutEndDateAsync(user, null)).Succeeded, "Unlock failed");
        }
        Check(await api.WhoAmI(lockedSession, ct) == lockedMail.UserId, "Existing session did not recover after unlock");
        Check(await bobApi.Read(lockedSession2, deniedItem, ct) is null, "Locked-out write changed the library");
        var item = Guid.NewGuid();
        await api.Create(alice, Guid.NewGuid(), item, ["private"], ct);
        Check((await api.Read(alice, item, ct))?.Contains("private") == true, "Owner cannot read item");
        Check(await bobApi.Read(bob, item, ct) is null, "Another owner read item");
        await ExpectDenied<KeyNotFoundException>(() => bobApi.UpdateTags(bob, Guid.NewGuid(), item, 1, ["stolen"], ct));
        await ExpectDenied<UnauthorizedAccessException>(() => api.Read(new string('A', 64), item, ct));
        var opA = await api.UpdateTags(alice, Guid.NewGuid(), item, 1, ["private", "a"], ct);
        var opB = await api.UpdateTags(alice, Guid.NewGuid(), item, 1, ["private", "b"], ct);
        Check(JsonDocument.Parse(opA).RootElement.GetProperty("Status").GetString() == "applied"
            && JsonDocument.Parse(opB).RootElement.GetProperty("Value").GetArrayLength() == 3, "RPC merge failed");
        var otherAlice = await bobApi.Login("alice", password, ct) ?? throw new Exception("Second device login failed");
        var rename = Guid.NewGuid();
        await api.Create(alice, Guid.NewGuid(), rename, ["old"], ct);
        using (var a = new OfflineOutbox(Path.Combine(directory, "device-a.sqlite"), "test/alice"))
        using (var b = new OfflineOutbox(Path.Combine(directory, "device-b.sqlite"), "test/alice"))
        {
            var aOperation = new OfflineOperation(Guid.NewGuid(), rename, 1, "[\"old\"]", "[\"rename-a\"]");
            a.Enqueue(aOperation);
            b.Enqueue(new(Guid.NewGuid(), rename, 1, "[\"old\"]", "[\"rename-b\"]"));
            // Deliberately discard the first RPC reply before retrying its queued id.
            await api.UpdateTags(alice, aOperation.Id, rename, 1, ["rename-a"], ct);
            await Push(api, alice, a, ct);
            await Push(bobApi, otherAlice, b, ct);
            var conflict = b.Conflicts().Single();
            Check(JsonSerializer.Deserialize<string[]>(conflict.LocalValue)!.SequenceEqual(["rename-b"])
                && JsonSerializer.Deserialize<string[]>(conflict.RemoteValue)!.SequenceEqual(["rename-a"]), "RPC conflict lost a version");
            b.Resolve(conflict.OperationId, Guid.NewGuid(), "[\"chosen\"]");
            await Push(bobApi, otherAlice, b, ct);
            Check((await api.Read(alice, rename, ct))?.Contains("chosen") == true, "RPC resolution not applied");
        }
        var replicaItem = Guid.NewGuid();
        await api.Create(alice, Guid.NewGuid(), replicaItem, ["base"], ct);
        using (var replica = new ReplicaStore(Path.Combine(directory, "replica.sqlite"), "test/alice"))
        {
            replica.Install(replicaItem, 1, ["base"]);
            replica.Edit(replicaItem, ["base", "offline"]);
            var pending = replica.Prepare(replicaItem)!;
            replica.Edit(replicaItem, ["base", "offline", "later"]);
            var json = await api.UpdateTags(alice, pending.Id, replicaItem, pending.BaseRevision, ["base", "offline"], ct);
            var accepted = JsonSerializer.Deserialize<TagUpdateResult>(json)!;
            replica.Applied(replicaItem, pending.Id, accepted.Revision, accepted.Value);
            Check(replica.Read(replicaItem)!.DesiredTags.Contains("later"), "Edit during RPC was lost");
            await PushReplica(api, alice, replica, replicaItem, ct);
            Check((await api.Read(alice, replicaItem, ct))?.Contains("later") == true, "Later edit not synced");
        }
        var mediaBytes = new byte[3_000_000];
        new Random(11).NextBytes(mediaBytes);
        "ftyp"u8.CopyTo(mediaBytes.AsSpan(4, 4)); // Minimal signature, not a playable video.
        var upload = Guid.NewGuid();
        const int chunkSize = 128 * 1024;
        for (var offset = 0; offset < mediaBytes.Length; offset += chunkSize)
        {
            var chunk = mediaBytes.AsSpan(offset, Math.Min(chunkSize, mediaBytes.Length - offset)).ToArray();
            var length = await api.UploadChunk(alice, upload, offset, chunk, ct);
            Check(length == offset + chunk.Length, "Upload position incorrect");
            if (offset == 0)
            {
                Check(await api.UploadChunk(alice, upload, offset, chunk, ct) == length, "Chunk retry failed");
                await ExpectDenied<InvalidOperationException>(() => api.UploadChunk(alice, upload, 0, [0, 0, 0], ct));
                await ExpectDenied<InvalidOperationException>(() => api.UploadChunk(alice, upload, length + 1, [1], ct));
            }
        }
        var mediaId = await api.FinishUpload(alice, upload, ct);
        Check(mediaId == Convert.ToHexString(SHA256.HashData(mediaBytes)).ToLowerInvariant(), "Incorrect media digest");
        Check(await api.FinishUpload(alice, upload, ct) == mediaId, "Finalization retry failed");
        var invalidItem = Guid.NewGuid();
        await ExpectDenied<InvalidDataException>(() => api.CreateWithMedia(alice, Guid.NewGuid(), invalidItem, [],
            mediaId, "image/png", "wrong.png", ct));
        Check(await api.Read(alice, invalidItem, ct) is null, "Rejected media created a partial item");
        await ExpectDenied<InvalidDataException>(() => api.AttachMedia(alice, Guid.NewGuid(), item, mediaId, "image/png", "wrong.png", ct));
        Check(await api.GetMediaInfo(alice, item, ct) is null, "Invalid media type changed the item");
        var attachmentId = Guid.NewGuid();
        await api.AttachMedia(alice, attachmentId, item, mediaId, "video/mp4", "test.mp4", ct);
        await api.AttachMedia(alice, attachmentId, item, mediaId, "video/mp4", "test.mp4", ct);
        await api.AttachMedia(alice, Guid.NewGuid(), rename, mediaId, "video/mp4", "rename.mp4", ct);
        await api.AttachMedia(alice, Guid.NewGuid(), replicaItem, mediaId, "video/mp4", "replica.mp4", ct);
        Check((await api.GetMediaInfo(alice, item, ct))?.Contains(mediaId) == true, "Media metadata not linked");
        Check(await bobApi.GetMediaInfo(bob, item, ct) is null, "Media metadata leaked across owners");
        Check(JsonDocument.Parse(await api.List(alice, ct)).RootElement.GetArrayLength() == 3, "Owner library listing incomplete");
        Check(JsonDocument.Parse(await bobApi.List(bob, ct)).RootElement.GetArrayLength() == 0, "Library listing leaked across owners");
        await ExpectDenied<FileNotFoundException>(() => bobApi.AttachMedia(bob, Guid.NewGuid(), item, mediaId, "video/mp4", "x", ct));
        Check(await api.UploadChunk(alice, upload, 0, mediaBytes.AsSpan(0, 100).ToArray(), ct) == mediaBytes.Length,
            "Completed upload retry failed");
        var localMediaDirectory = Path.Combine(directory, "local-media");
        var transfer = new MediaTransfer(api, localMediaDirectory, 8_000_000);
        Check(await transfer.Upload(alice, upload, new MemoryStream(mediaBytes), ct) == mediaId, "Client upload retry failed");
        await transfer.Download(alice, mediaId, ct);
        var newItemId = Guid.NewGuid();
        var localCreationPath = Path.Combine(directory, "local-creation.sqlite");
        using (var creation = new ReplicaStore(localCreationPath, "test/alice"))
        {
            await creation.CreateLocal(newItemId, ["offline"], mediaId, "video/mp4", "offline.mp4",
                new MediaStore(localMediaDirectory), ct);
            creation.Edit(newItemId, ["offline", "later-edit"]);
            var pendingNew = creation.NewItems().Single();
            await using (var source = new MediaStore(localMediaDirectory).OpenRead(mediaId))
                await transfer.Upload(alice, pendingNew.UploadId, source, ct);
            await api.CreateWithMedia(alice, pendingNew.CreateOperationId, newItemId, pendingNew.InitialTags,
                mediaId, "video/mp4", "offline.mp4", ct);
            // Simulate losing the responses before recording publication locally.
            await new ReplicaPublish(api, creation, localMediaDirectory, 8_000_000).PushNew(alice, ct);
            Check(creation.NewItems().Length == 0 && creation.Read(newItemId)!.DesiredTags.Contains("later-edit"),
                "Local creation or later edit was lost");
            await PushReplica(api, alice, creation, newItemId, ct);
            Check((await api.Read(alice, newItemId, ct))?.Contains("later-edit") == true, "Edit after offline creation not synced");
        }
        var fullReplicaPath = Path.Combine(directory, "full-replica.sqlite");
        var fullReplicaMediaPath = Path.Combine(directory, "full-replica-media");
        using (var fullReplica = new ReplicaStore(fullReplicaPath, "test/alice"))
        {
            await new ReplicaDownload(api, fullReplica, fullReplicaMediaPath, 8_000_000).Pull(alice, ct);
            Check(fullReplica.List().Length == 4 && fullReplica.ReadMedia(item)?.MediaId == mediaId, "Full snapshot incomplete");
            var current = fullReplica.Read(item)!;
            fullReplica.Edit(item, current.DesiredTags.Append("local-sync").ToArray());
            Check(await new ReplicaSynchronizer(api, fullReplica, fullReplicaMediaPath, 8_000_000).Synchronize(alice, ct),
                "Synchronization unexpectedly reported a conflict");
            Check((await api.Read(alice, item, ct))?.Contains("local-sync") == true, "Replica synchronization did not reach server");
            var otherPath = Path.Combine(directory, "full-replica-b.sqlite");
            var otherMedia = Path.Combine(directory, "full-replica-b-media");
            using var other = new ReplicaStore(otherPath, "test/alice");
            await new ReplicaDownload(bobApi, other, otherMedia, 8_000_000).Pull(otherAlice, ct);
            fullReplica.Edit(rename, ["rename-a2"]);
            other.Edit(rename, ["rename-b2"]);
            Check(await new ReplicaSynchronizer(api, fullReplica, fullReplicaMediaPath, 8_000_000).Synchronize(alice, ct),
                "First replica did not sync");
            var otherSync = new ReplicaSynchronizer(bobApi, other, otherMedia, 8_000_000);
            Check(!await otherSync.Synchronize(otherAlice, ct), "Concurrent rename did not conflict");
            var conflict = other.Conflicts().Single(x => !x.Resolved);
            Check(conflict.Local.SequenceEqual(["rename-b2"]) && conflict.Remote.SequenceEqual(["rename-a2"]),
                "Replica conflict did not retain both versions");
            other.Resolve(conflict.OperationId, ["chosen-again"]);
            Check(await otherSync.Synchronize(otherAlice, ct), "Resolved replica did not sync");
            Check((await api.Read(alice, rename, ct))?.Contains("chosen-again") == true, "Replica choice did not reach server");
        }
        await ExpectDenied<FileNotFoundException>(() => bobApi.ReadMedia(bob, mediaId, 0, 100, ct));
        using (var downloaded = new MemoryStream())
        {
            for (var offset = 0; offset < mediaBytes.Length; offset += chunkSize)
            {
                var part = await api.ReadMedia(alice, mediaId, offset, chunkSize, ct);
                await downloaded.WriteAsync(part, ct);
            }
            Check(downloaded.ToArray().SequenceEqual(mediaBytes), "Media roundtrip changed bytes");
        }
        await api.RequestPasswordReset("alice@example.test", ct);
        var reset = mailbox.Get("alice@example.test");
        Check(await api.ResetPassword(reset.UserId, reset.Token, "NewPass12345!x", ct), "Reset failed");
        await ExpectDenied<UnauthorizedAccessException>(() => api.Read(alice, item, ct));
        await ExpectDenied<UnauthorizedAccessException>(() => bobApi.Read(otherAlice, item, ct));
        var newAlice = await api.Login("alice@example.test", "NewPass12345!x", ct) ?? throw new Exception("Login after reset failed");
        Check(await api.Read(newAlice, item, ct) is not null, "New session lost owner");
        await api.Logout(newAlice, ct);
        await ExpectDenied<UnauthorizedAccessException>(() => api.Read(newAlice, item, ct));
        // The real RPC endpoint must also close an oversized fragmented
        // pre-handshake message. Fusion can reject it before our 512 KiB
        // middleware limit, so do not require the middleware callback here.
        using (var attacker = new ClientWebSocket())
        {
            var address = new UriBuilder(app.Urls.Single()) { Scheme = "ws", Path = "/rpc/ws", Query = "f=json5np&clientId=oversized-test" }.Uri;
            await attacker.ConnectAsync(address, ct);
            var oversized = new byte[300_000];
            var closed = false;
            using var closeTimeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            closeTimeout.CancelAfter(TimeSpan.FromSeconds(5));
            try {
                await attacker.SendAsync(oversized, WebSocketMessageType.Text, false, closeTimeout.Token);
                await attacker.SendAsync(oversized, WebSocketMessageType.Text, true, closeTimeout.Token);
                var buffer = new byte[4096];
                while (!closed)
                    closed = (await attacker.ReceiveAsync(new ArraySegment<byte>(buffer), closeTimeout.Token)).MessageType == WebSocketMessageType.Close;
            }
            catch (WebSocketException) { closed = true; }
            Check(closed, "Real RPC endpoint did not close the oversized fragmented message");
        }
        using (var attacker = new ClientWebSocket())
        {
            var address = new UriBuilder(app.Urls.Single()) { Scheme = "ws", Path = "/bounded-test" }.Uri;
            await attacker.ConnectAsync(address, ct);
            var oversized = new byte[300_000];
            await attacker.SendAsync(oversized, WebSocketMessageType.Text, false, ct);
            try { await attacker.SendAsync(oversized, WebSocketMessageType.Text, true, ct); }
            catch (WebSocketException) { }
            var until = DateTime.UtcNow.AddSeconds(5);
            while (Volatile.Read(ref rejectedFrames) == 0 && DateTime.UtcNow < until)
                await Task.Delay(20, ct);
            Check(Volatile.Read(ref rejectedFrames) == 1, "Oversized fragmented WebSocket message was not rejected");
        }
        await clientProvider.DisposeAsync();
        await bobProvider.DisposeAsync();
        await app.StopAsync();
        await new MediaStore(localMediaDirectory).Verify(mediaId);
        var offlineItem = Guid.NewGuid();
        using (var creation = new ReplicaStore(localCreationPath, "test/alice"))
        {
            await creation.CreateLocal(offlineItem, ["added-offline"], mediaId, "video/mp4", "offline-after-stop.mp4",
                new MediaStore(localMediaDirectory));
            creation.Edit(offlineItem, ["added-offline", "edited-offline"]);
        }
        using (var creation = new ReplicaStore(localCreationPath, "test/alice"))
            Check(creation.NewItems().Single().ItemId == offlineItem && creation.Read(offlineItem)!.DesiredTags.Contains("edited-offline"),
                "Local creation or edit did not survive offline restart");
        using (var fullReplica = new ReplicaStore(fullReplicaPath, "test/alice"))
        {
            Check(fullReplica.List().Length == 4 && fullReplica.ReadMedia(item)?.MediaId == mediaId, "Offline replica unavailable");
            await new MediaStore(fullReplicaMediaPath).Verify(mediaId);
        }
        using (var offline = new MediaStore(localMediaDirectory).OpenRead(mediaId))
            Check(offline.Length == mediaBytes.Length, "Offline media was not available after stopping server");
        Console.WriteLine("PASS: loopback Fusion RPC identity, owner isolation, tag merge, media, reset and session revocation");
    }
    finally
    {
        await app.StopAsync();
    }
}
finally
{
    Directory.Delete(directory, recursive: true);
}

sealed class Mailbox : IAccountMailSender
{
    private readonly ConcurrentDictionary<string, (string UserId, string Token)> _messages = new(StringComparer.OrdinalIgnoreCase);
    public (string UserId, string Token) Get(string address) => _messages[address];
    public Task SendConfirmation(string address, string userId, string token, CancellationToken cancellationToken)
    {
        _messages[address] = (userId, token);
        return Task.CompletedTask;
    }
    public Task SendPasswordReset(string address, string userId, string token, CancellationToken cancellationToken)
        => SendConfirmation(address, userId, token, cancellationToken);
}
