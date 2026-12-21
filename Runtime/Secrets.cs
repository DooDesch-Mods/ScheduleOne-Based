using Based.Content;
using Based.Core;
using Based.UI;
using MelonLoader;
using Newtonsoft.Json;
using UnityEngine;

namespace Based.Runtime;

// Hidden builds: a player finds one in the world, the host records it, and every night the player could have found it and
// did not, the vendor complains by text the morning after. Each peer decides on its own what it shows; only these two
// actions travel to the host: "discover" (the player found the build) and "seen" (the player had the build's one-time
// event). A client sends each again until the host answers, like a tip.
internal static class Secrets
{
    private const string Wire = "BASED-SECRET1:";
    private const float ResendInterval = 2f;

    private sealed class Packet
    {
        public string Kind { get; set; } = "";
        public string Id { get; set; } = "";
        public string BaseId { get; set; } = "";
        public string UpgradeId { get; set; } = "";
        public string PlayerId { get; set; } = "";
        public int Step { get; set; }
        public bool Accepted { get; set; }
        public string Reason { get; set; } = "";
    }

    private sealed class Pending
    {
        public Packet Packet = null!;
        public float NextSend;
        public int Sends;
    }

    private static readonly Dictionary<string, Pending> Waiting = new();

    internal static void Listen()
    {
        NativeBus.HostReceived += ReceiveHost;
        NativeBus.ClientReceived += ReceiveClient;
    }

    internal static void Reset() => Waiting.Clear();

    // The hidden builds the player could have found during the night that is about to be processed.
    internal static List<(SiteDefinition Site, string UpgradeId)> WaitingTonight()
    {
        var result = new List<(SiteDefinition, string)>();
        foreach (var site in Mod.Sites)
            foreach (var followUp in site.FollowUps)
                if (site.UpgradeOf(followUp.UpgradeId).Hidden && Mod.Engine.IsRevealReady(site.Base.Id, followUp.UpgradeId))
                    result.Add((site, followUp.UpgradeId));
        return result;
    }

    // Host, at the end of a sleep, before the state is saved: a hidden build that waited through a rainy night was missed.
    // The notice counts once per sleep cycle, so a reload or a second call sends nothing twice. Returns the texts to send
    // once the state is saved.
    internal static List<Action> RecordMissed(long cycle, List<(SiteDefinition Site, string UpgradeId)> waiting, bool rained, string source)
    {
        var texts = new List<Action>();
        if (waiting.Count == 0) return texts;
        foreach (var (site, upgradeId) in waiting)
        {
            string name = site.Base.Id + "/" + upgradeId;
            if (!rained)
            {
                Mod.Log("Hidden build " + name + " waited through sleep cycle " + cycle + " without rain (" + source + "): no light showed, no notice.");
                continue;
            }
            var result = Mod.Engine.RecordNotice(site.Base.Id, upgradeId, cycle);
            if (!result.Applied)
            {
                Mod.Log("Hidden build " + name + ": no missed-night notice for sleep cycle " + cycle + ": " + result.Reason + ".");
                continue;
            }
            var followUp = site.FollowUp(upgradeId);
            string line = followUp?.MissedLine ?? "";
            if (followUp != null && followUp.MissedStages.Count > 0 && followUp.MissedFact.Length > 0)
                line = NextMissedStage(name, followUp);
            Mod.Log("Hidden build " + name + " was missed in the rainy night of sleep cycle " + cycle + " (" + source + "); revision " + result.Revision + ".");
            if (line.Length > 0) texts.Add(() => VendorText(site, line, "missed-night notice of " + name));
        }
        return texts;
    }

    // The next staged missed-night text of a build, counted in the build's story fact; empty once every stage went out, so the
    // vendor falls silent. Host only.
    internal static string NextMissedStage(string name, SiteFollowUp followUp)
    {
        int sent = Mod.Engine.GetFact(followUp.MissedFact).Value;
        if (sent >= followUp.MissedStages.Count)
        {
            Mod.Log("Hidden build " + name + ": all " + sent + " missed-night texts went out; the vendor stays silent.");
            return "";
        }
        var counted = Mod.Engine.SetFact(followUp.MissedFact, sent + 1);
        if (!counted.Applied)
        {
            Mod.Warn("Hidden build " + name + ": the missed-night stage " + (sent + 1) + " could not be counted (" + counted.Reason + "); no text goes out.");
            return "";
        }
        Mod.Log("Hidden build " + name + ": missed-night text " + (sent + 1) + " of " + followUp.MissedStages.Count + " goes out.");
        return followUp.MissedStages[sent];
    }

    // The player found the build. The host records it at once; a client asks the host.
    internal static void Discover(SiteDefinition site, string upgradeId) => Submit("discover", site, upgradeId);

    // The player had the build's one-time event.
    internal static void MarkSeen(SiteDefinition site, string upgradeId) => Submit("seen", site, upgradeId);

    // The player moved the build's story on (a conversation); the host keeps the step from going back.
    internal static void AdvanceStory(SiteDefinition site, string upgradeId, int step) => Submit("story", site, upgradeId, step);

    private static void Submit(string kind, SiteDefinition site, string upgradeId, int step = 0)
    {
        var packet = new Packet { Kind = kind, Id = Guid.NewGuid().ToString("N"), BaseId = site.Base.Id, UpgradeId = upgradeId, PlayerId = NativeBus.LocalPlayerId, Step = step };
        if (packet.PlayerId.Length == 0) packet.PlayerId = "local";
        if (NativeBus.IsHost)
        {
            Apply(-1, packet);
            return;
        }
        Waiting[packet.Id] = new Pending { Packet = packet };
        Mod.Log("Secret " + kind + " " + packet.Id + " for " + packet.BaseId + "/" + upgradeId + " goes to the host.");
        Tick();
    }

    internal static void Tick()
    {
        if (NativeBus.IsHost || Waiting.Count == 0) return;
        float now = Time.unscaledTime;
        foreach (var pending in Waiting.Values.Where(p => now >= p.NextSend).ToArray())
        {
            pending.NextSend = now + ResendInterval;
            pending.Sends++;
            NativeBus.SendToHost(Wire + JsonConvert.SerializeObject(pending.Packet));
            if (pending.Sends > 1) Mod.Log("Secret " + pending.Packet.Kind + " " + pending.Packet.Id + " sent to the host again (" + pending.Sends + ").");
        }
    }

    // True when the action counts, now or from an earlier send.
    private static bool Apply(int peer, Packet packet)
    {
        string who = peer < 0 ? "the host" : "peer " + peer;
        string name = packet.BaseId + "/" + packet.UpgradeId;
        var site = Mod.Sites.FirstOrDefault(s => s.Base.Id == packet.BaseId);
        if (site == null)
        {
            Mod.Warn("Secret " + packet.Kind + " from " + who + " names the unknown base " + packet.BaseId + "; ignored.");
            return false;
        }
        TransitionResult result;
        switch (packet.Kind)
        {
            case "discover":
                result = Mod.Engine.Discover(packet.BaseId, packet.UpgradeId);
                if (result.Reason == "already-discovered")
                {
                    Mod.Log("Hidden build " + name + " found by " + who + ": it was found already.");
                    return true;
                }
                if (!result.Applied)
                {
                    Mod.Warn("Hidden build " + name + " found by " + who + " refused: " + result.Reason + ".");
                    return false;
                }
                Mod.Changed();
                Mod.Log("Hidden build " + name + " discovered by " + who + " (" + packet.PlayerId + "); revision " + result.Revision + ".");
                string line = site.FollowUp(packet.UpgradeId)?.DiscoveredLine ?? "";
                if (line.Length > 0) VendorText(site, line, "discovery line of " + name);
                return true;
            case "seen":
                result = Mod.Engine.MarkSeen(packet.BaseId, packet.UpgradeId, packet.PlayerId);
                if (result.Reason == "already-seen")
                {
                    Mod.Log("One-time event of " + name + " for " + packet.PlayerId + " was recorded already.");
                    return true;
                }
                if (!result.Applied)
                {
                    Mod.Warn("One-time event of " + name + " for " + packet.PlayerId + " from " + who + " refused: " + result.Reason + ".");
                    return false;
                }
                Mod.Changed();
                Mod.Log("One-time event of " + name + " recorded for " + packet.PlayerId + " from " + who + "; revision " + result.Revision + ".");
                return true;
            case "story":
                result = Mod.Engine.AdvanceStory(packet.BaseId, packet.UpgradeId, packet.Step);
                if (result.Reason == "already-at-step")
                {
                    Mod.Log("Story of " + name + " from " + who + ": already at step " + packet.Step + " or later.");
                    return true;
                }
                if (!result.Applied)
                {
                    Mod.Warn("Story of " + name + " to step " + packet.Step + " from " + who + " refused: " + result.Reason + ".");
                    return false;
                }
                Mod.Changed();
                Mod.Log("Story of " + name + " moved to step " + packet.Step + " by " + who + "; revision " + result.Revision + ".");
                return true;
            default:
                Mod.Warn("Secret packet from " + who + " has the unknown kind '" + packet.Kind + "'; ignored.");
                return false;
        }
    }

    // The vendor texts every player: the host sends over the network, the game keeps the message in the conversation.
    internal static void VendorText(SiteDefinition site, string key, string what)
    {
        string line = Based.UI.Text.T(key);
        try
        {
            var vendor = S1API.Entities.NPC.Get(site.VendorNpcId);
            if (vendor == null)
            {
                Mod.Warn("The vendor " + site.VendorNpcId + " is not in this save; the " + what + " goes out as a notification.");
                Notices.Send(Based.UI.Text.T(site.PropertyName), line, null, 8f, false);
                return;
            }
            vendor.SendTextMessage(line, null, 1f, true);
            Mod.Log("The " + what + " texted by " + site.VendorNpcId + ": " + line);
        }
        catch (Exception error) { Mod.Error("The " + what + " could not be sent: " + error); }
    }

    private static void ReceiveHost(int peer, string payload)
    {
        if (!payload.StartsWith(Wire, StringComparison.Ordinal)) return;
        try
        {
            var packet = JsonConvert.DeserializeObject<Packet>(payload.Substring(Wire.Length)) ?? throw new InvalidOperationException("Empty secret packet.");
            if (packet.Kind is not ("discover" or "seen" or "story")) throw new InvalidOperationException("Unexpected secret packet kind '" + packet.Kind + "'.");
            // The player id comes from the connection, not from the packet, so one client cannot mark another.
            string fromConnection = NativeBus.PeerPlayerId(peer);
            if (fromConnection.Length > 0) packet.PlayerId = fromConnection;
            bool accepted = Apply(peer, packet);
            NativeBus.SendToPeer(peer, Wire + JsonConvert.SerializeObject(new Packet { Kind = "ack", Id = packet.Id, Accepted = accepted, Reason = accepted ? "counted" : "refused" }));
        }
        catch (Exception error) { Mod.Warn("Rejected secret message from peer " + peer + ": " + error.Message); }
    }

    private static void ReceiveClient(string payload)
    {
        if (NativeBus.IsHost || !payload.StartsWith(Wire, StringComparison.Ordinal)) return;
        try
        {
            var packet = JsonConvert.DeserializeObject<Packet>(payload.Substring(Wire.Length)) ?? throw new InvalidOperationException("Empty secret answer.");
            if (packet.Kind != "ack") throw new InvalidOperationException("Unexpected secret answer kind '" + packet.Kind + "'.");
            if (!Waiting.Remove(packet.Id, out var pending))
            {
                Mod.Log("Secret answer " + packet.Id + " ignored: no open action with that id.");
                return;
            }
            if (packet.Accepted) Mod.Log("Secret " + pending.Packet.Kind + " " + packet.Id + " counted by the host after " + pending.Sends + " send(s).");
            else Mod.Warn("Secret " + pending.Packet.Kind + " " + packet.Id + " refused by the host.");
        }
        catch (Exception error) { Mod.Warn("Rejected secret answer from the host: " + error.Message); }
    }

    internal static string Describe() => "secret actions waiting for the host: " + Waiting.Count;
}
