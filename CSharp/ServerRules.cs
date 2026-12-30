using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Barotrauma;
using Barotrauma.LuaCs;
using Barotrauma.Networking;
using HarmonyLib;

namespace SkillsUnbound;

// Skill values use Barotrauma's own float events. This channel carries display
// information only. There is no receiver for client settings or XP on the server.
internal static class ServerRules
{
    private const string Channel = "skillsunbound.rules.v1";
    private static INetworkingService Network => LuaCsSetup.Instance.NetworkingService;
    internal static Settings Current { get; private set; }

    internal static void Start(Harmony h)
    {
#if CLIENT
        Network.Receive(Channel, Receive);
#endif
        h.Patch(AccessTools.Method(typeof(CoroutineManager), nameof(CoroutineManager.Update)),
            postfix: new HarmonyMethod(typeof(ServerRules), nameof(Tick)));
    }

    internal static void Stop()
    {
        Current = null;
#if CLIENT
        source = null;
#else
        sent.Clear();
        checkAfter = 0;
#endif
    }

#if SERVER
    private static readonly Dictionary<Client, long> sent = new();
    private static long checkAfter;

    internal static void Write(IWriteMessage message)
    {
        message.WriteString(Plugin.Version);
        message.WriteString(JsonSerializer.Serialize(Plugin.Local));
    }

    private static void Tick()
    {
        if (!Plugin.Authority || Environment.TickCount64 < checkAfter) return;
        long now = Environment.TickCount64;
        checkAfter = now + 1000;
        try
        {
            var server = GameMain.Server;
            if (server == null) { sent.Clear(); return; }
            if (!Network.IsActive) return;
            foreach (var client in sent.Keys.Where(c => !server.ConnectedClients.Contains(c)).ToArray())
                sent.Remove(client);
            foreach (var client in server.ConnectedClients)
            {
                // Refresh periodically for late LuaCs initialization or a client reload.
                if (client.Connection == null || sent.TryGetValue(client, out long next) && now < next) continue;
                var message = Network.Start(Channel);
                Write(message);
                Network.SendToClient(message, client.Connection, DeliveryMethod.Reliable);
                sent[client] = now + 15000;
            }
        }
        catch (Exception ex) { Diagnostics.Write("Rules broadcast failed. " + ex.GetType().Name); }
    }
#else
    private static NetworkMember source;

    internal static void Tick()
    {
        if (ReferenceEquals(source, GameMain.NetworkMember)) return;
        source = GameMain.NetworkMember;
        Current = null;
    }

    internal static void Receive(IReadMessage message)
    {
        Tick();
        if (!Plugin.Active || source?.IsClient != true) return;
        try
        {
            if (message.ReadString() != Plugin.Version) { Current = null; return; }
            string json = message.ReadString();
            if (json.Length > 4096) return;
            Current = Settings.Parse(json);
        }
        catch (Exception ex) { Diagnostics.Write("Invalid rules snapshot. " + ex.GetType().Name); }
    }
#endif
}
