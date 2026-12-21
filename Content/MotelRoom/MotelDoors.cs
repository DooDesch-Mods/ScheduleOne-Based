using Based.Content.Bungalow;
using Based.Runtime;
using UnityEngine;

namespace Based.Content.MotelRoom;

// The annex's door: a copy of the room's own door, one unit (5.72 m) further south in the copied unit's front. It stands
// in the finished annex and in each of the cellar's stages, which are finished annexes as well.
internal static class MotelDoors
{
    internal static readonly CopiedDoor Annex = new("Motel annex door", "BASED-DOOR5:", MotelDefinition.ExpansionId,
        "@Properties/MotelRoom/MotelRoom/Classical Wooden door", null, true,
        MotelAnnex.CompleteState, MotelCellar.DigState, MotelCellar.ShellState, MotelCellar.State,
        MotelTunnel.States[0], MotelTunnel.States[1], MotelTunnel.States[2])
    { Offset = new Vector3(0f, 0f, -5.72f) };

    private static bool _subscribed;

    internal static void Init()
    {
        if (_subscribed) return;
        NativeBus.HostReceived += OnHost;
        NativeBus.ClientReceived += OnClient;
        _subscribed = true;
    }

    // The caller in Mod contains a throw, so it is logged once rather than every frame.
    internal static void Tick() => Annex.Tick();

    // The open state lives in this process, not in the save: back at the menu the door starts closed again.
    internal static void Reset() => Annex.Reset();

    // Dev console: "door motel open|close|state".
    internal static string Debug(List<string> args) =>
        Annex.Name.ToLowerInvariant() + " " + Annex.Debug(args.Count > 2 ? args[2] : "state");

    private static void OnHost(int peer, string payload) => Annex.OnHost(peer, payload);

    private static void OnClient(string payload) => Annex.OnClient(payload);
}
