using System.Buffers.Binary;
using BepInEx.Logging;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

namespace BrigadePartyStats;

internal sealed class LuckSync
{
    private const string ReportMessage = "slikfoul.BrigadePartyStats.Luck.Report.1";
    private const string RelayMessage = "slikfoul.BrigadePartyStats.Luck.Relay.1";
    private const int ReportSize = sizeof(ulong) + sizeof(int);
    private const int RelaySize = sizeof(ulong) + ReportSize;
    private const float SampleInterval = 0.35f;
    private const float RetryInterval = 5f;

    private readonly ManualLogSource log;
    private readonly Dictionary<ulong, LuckReport> reports = new();
    private GameplayPlayerIdentity localPlayer;
    private NetworkManager network;
    private CustomMessagingManager messages;
    private bool isHost;
    private bool acknowledged;
    private bool loggedError;
    private float nextSample;
    private float nextRetry;
    private int? lastSent;

    internal LuckSync(ManualLogSource log)
    {
        this.log = log;
    }

    internal void Update(GameplayPlayerIdentity player)
    {
        if (!player.IsSpawned || !player.IsOwner)
            return;

        float now = Time.unscaledTime;
        if (player == localPlayer && now < nextSample)
            return;

        try
        {
            if (player != localPlayer)
            {
                Stop();
                if (!Start(player))
                    return;
            }

            nextSample = now + SampleInterval;
            if (network == null || !network.IsListening || network.ShutdownInProgress)
            {
                Stop();
                return;
            }

            if (!TryReadLocalLuck(player, out int luck) ||
                (lastSent == luck && (isHost || acknowledged || now < nextRetry)))
                return;

            var report = new LuckReport(player.NetworkObjectId, luck);
            if (isHost)
                SaveAndRelay(player.OwnerClientId, report);
            else
                Send(NetworkManager.ServerClientId, player.OwnerClientId, report, relay: false);

            lastSent = luck;
            nextRetry = now + RetryInterval;
        }
        catch (Exception error)
        {
            Warn(error);
            nextSample = now + RetryInterval;
        }
    }

    internal void OnDespawn(GameplayPlayerIdentity player)
    {
        try
        {
            if (player == localPlayer)
                Stop();
            else if (reports.TryGetValue(player.OwnerClientId, out var report) &&
                     report.ObjectId == player.NetworkObjectId)
                reports.Remove(player.OwnerClientId);
        }
        catch (Exception error)
        {
            Warn(error);
        }
    }

    internal bool TryGetLuck(GameplayPlayerIdentity player, out int luck)
    {
        if (reports.TryGetValue(player.OwnerClientId, out var report) &&
            report.ObjectId == player.NetworkObjectId)
        {
            luck = report.Value;
            return true;
        }

        luck = default;
        return false;
    }

    private bool Start(GameplayPlayerIdentity player)
    {
        var manager = player.NetworkManager;
        if (manager == null || !manager.IsListening || manager.ShutdownInProgress ||
            (!manager.IsHost && !manager.IsConnectedClient))
            return false;

        var messaging = manager.CustomMessagingManager;
        if (messaging == null)
            return false;

        isHost = manager.IsHost;
        Action<ulong, FastBufferReader> handler = isHost ? ReceiveReport : ReceiveRelay;
        messaging.RegisterNamedMessageHandler(isHost ? ReportMessage : RelayMessage, handler);
        network = manager;
        messages = messaging;
        localPlayer = player;
        return true;
    }

    private void Stop()
    {
        var messaging = messages;
        messages = null;
        network = null;
        localPlayer = null;
        lastSent = null;
        acknowledged = false;
        nextRetry = 0;
        reports.Clear();
        messaging?.UnregisterNamedMessageHandler(isHost ? ReportMessage : RelayMessage);
    }

    private static bool TryReadLocalLuck(GameplayPlayerIdentity player, out int luck)
    {
        luck = default;
        var stats = player.stats;
        if (stats == null || stats.characterStats == null)
            return false;

        foreach (var stat in stats.GetPlayerStats())
        {
            if (stat == null || stat.StatType != StatType.Luck)
                continue;

            float value = stat.GetValue();
            if (!float.IsFinite(value))
                return false;

            luck = Mathf.RoundToInt(value);
            return true;
        }

        return false;
    }

    private void ReceiveReport(ulong sender, FastBufferReader reader)
    {
        try
        {
            Span<byte> data = stackalloc byte[ReportSize];
            if (sender == NetworkManager.ServerClientId || !Read(reader, data))
                return;

            var report = Decode(data);
            if (IsCurrentPlayer(sender, report))
                SaveAndRelay(sender, report);
        }
        catch (Exception error)
        {
            Warn(error);
        }
    }

    private void ReceiveRelay(ulong sender, FastBufferReader reader)
    {
        try
        {
            Span<byte> data = stackalloc byte[RelaySize];
            if (sender != NetworkManager.ServerClientId || !Read(reader, data))
                return;

            ulong clientId = BinaryPrimitives.ReadUInt64LittleEndian(data);
            var report = Decode(data[sizeof(ulong)..]);
            if (clientId == localPlayer.OwnerClientId)
            {
                // The echoed report confirms that the host supports this protocol.
                acknowledged |= report.ObjectId == localPlayer.NetworkObjectId;
                return;
            }

            reports[clientId] = report;
        }
        catch (Exception error)
        {
            Warn(error);
        }
    }

    private void SaveAndRelay(ulong clientId, LuckReport report)
    {
        bool known = reports.TryGetValue(clientId, out var previous);
        bool isRemote = clientId != NetworkManager.ServerClientId;
        if (known && previous == report)
        {
            if (isRemote)
                Send(clientId, clientId, report, relay: true);
            return;
        }

        if (isRemote && (!known || previous.ObjectId != report.ObjectId))
        {
            foreach (var (otherId, otherReport) in reports)
            {
                if (otherId != clientId && IsCurrentPlayer(otherId, otherReport))
                    Send(clientId, otherId, otherReport, relay: true);
            }
        }

        reports[clientId] = report;
        foreach (var (recipient, recipientReport) in reports)
        {
            if (recipient != NetworkManager.ServerClientId && IsCurrentPlayer(recipient, recipientReport))
                Send(recipient, clientId, report, relay: true);
        }
    }

    private bool IsCurrentPlayer(ulong clientId, LuckReport report)
    {
        var spawned = network.SpawnManager?.SpawnedObjects;
        return spawned != null &&
               spawned.TryGetValue(report.ObjectId, out var playerObject) &&
               playerObject != null && playerObject.OwnerClientId == clientId &&
               playerObject.GetComponent<GameplayPlayerIdentity>() != null;
    }

    private void Send(ulong recipient, ulong clientId, LuckReport report, bool relay)
    {
        Span<byte> data = stackalloc byte[relay ? RelaySize : ReportSize];
        Span<byte> payload = data;
        if (relay)
        {
            BinaryPrimitives.WriteUInt64LittleEndian(data, clientId);
            payload = data[sizeof(ulong)..];
        }
        BinaryPrimitives.WriteUInt64LittleEndian(payload, report.ObjectId);
        BinaryPrimitives.WriteInt32LittleEndian(payload[sizeof(ulong)..], report.Value);

        var writer = new FastBufferWriter(data.Length, Allocator.Temp);
        try
        {
            if (!writer.TryBeginWrite(data.Length))
                return;
            foreach (byte value in data)
                writer.WriteByte(value);
            messages.SendNamedMessage(relay ? RelayMessage : ReportMessage, recipient, writer);
        }
        finally
        {
            writer.Dispose();
        }
    }

    private static bool Read(FastBufferReader reader, Span<byte> data)
    {
        if (reader.Length - reader.Position != data.Length || !reader.TryBeginRead(data.Length))
            return false;

        for (int index = 0; index < data.Length; index++)
            reader.ReadByte(out data[index]);
        return true;
    }

    private static LuckReport Decode(ReadOnlySpan<byte> data)
    {
        return new LuckReport(BinaryPrimitives.ReadUInt64LittleEndian(data),
            BinaryPrimitives.ReadInt32LittleEndian(data[sizeof(ulong)..]));
    }

    private void Warn(Exception error)
    {
        if (loggedError)
            return;

        loggedError = true;
        log.LogWarning($"Could not synchronize party Luck: {error}");
    }

    private readonly record struct LuckReport(ulong ObjectId, int Value);
}
