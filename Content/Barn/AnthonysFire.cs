using Based.Content.MotelRoom;
using Based.Runtime;
using Il2CppScheduleOne.PlayerScripts;
using UnityEngine;
using NativeNpc = Il2CppScheduleOne.NPCs.NPC;
using Object = UnityEngine.Object;
using Text = Based.UI.Text;

namespace Based.Content.Barn;

// What Last Rites does: the player gets the beer trip (BeerTrip); a customer sings, sways and hiccups with a beard of foam,
// and two who stand together put an arm round each other.
internal static class AnthonysFire
{
    private const float Arm = 2.6f;

    private static bool _on, _forced;
    private static float _ended = -99f;

    private sealed class Drinker
    {
        internal NativeNpc Npc = null!;
        internal Drunk Look = null!;
        internal Dictionary<string, Transform>? Bones;
        internal float NextLine, Arms;
        internal Drinker? With;
    }

    private static readonly Dictionary<string, Drinker> Customers = new(StringComparer.Ordinal);

    internal static bool Active => _on;

    /// <summary>The beer still works in the blood, or did a moment ago when something else replaced it.</summary>
    internal static bool Fresh => _on || Time.time - _ended < 1f;

    // -------------------------------------------------------------------------------------------------------------------
    // The player
    // -------------------------------------------------------------------------------------------------------------------

    internal static void PlayerStarts()
    {
        Enlightenment.ClearShroomLook();
        // Bread and beer together at night are the Last Supper.
        if (Enlightenment.Fresh && LastSupper.Begin("the beer after the bread")) return;
        if (_on) return;
        _on = true;
        BeerTrip.Begin();
        Mod.Log("St. Anthony's Fire: this player drank.");
    }

    internal static void PlayerEnds(string why)
    {
        if (!_on) return;
        _on = false;
        _ended = Time.time;
        BeerTrip.End(why);
        Mod.Log("St. Anthony's Fire: over (" + why + ").");
    }

    internal static void Force(bool on)
    {
        _forced = on;
        if (on) PlayerStarts();
        else PlayerEnds("debug");
    }

    internal static void Tick()
    {
        if (_on && Player.Local != null && Player.Local.ConsumedProduct == null && !_forced) PlayerEnds("nothing is in the blood any more");
        BeerTrip.Tick();
        if (Customers.Count == 0) return;
        foreach (var (id, drinker) in Customers.ToList())
        {
            if (drinker.Npc == null || drinker.Npc.Avatar == null)
            {
                drinker.Look.Sober();
                Customers.Remove(id);
                continue;
            }
            drinker.With = Neighbour(drinker);
            drinker.Arms = Mathf.MoveTowards(drinker.Arms, drinker.With != null ? 1f : 0f, Time.deltaTime / .7f);
            if (Time.time < drinker.NextLine || (drinker.Npc.transform.position - VanceJuice.Eye).sqrMagnitude > 20f * 20f) continue;
            drinker.NextLine = Time.time + UnityEngine.Random.Range(7f, 13f);
            drinker.Npc.DialogueHandler.ShowWorldspaceDialogue(Text.T(BeerTrip.Sung[UnityEngine.Random.Range(0, BeerTrip.Sung.Length)]), 3f);
        }
    }

    internal static void LateTick()
    {
        BeerTrip.LateTick();
        foreach (var drinker in Customers.Values)
        {
            if (drinker.Npc == null || drinker.Npc.Avatar == null || !drinker.Npc.isVisible || drinker.Npc.Avatar.Ragdolled) continue;
            drinker.Look.Draw();
            if (drinker.Arms > 0f && drinker.With?.Npc != null) Embrace(drinker);
        }
    }

    // -------------------------------------------------------------------------------------------------------------------
    // The customers
    // -------------------------------------------------------------------------------------------------------------------

    internal static void CustomerStarts(string id)
    {
        var npc = Il2CppScheduleOne.NPCs.NPCManager.GetNPC(id);
        if (npc == null || npc.Avatar == null)
        {
            Mod.Warn("St. Anthony's Fire: the customer '" + id + "' was not found; nobody sings.");
            return;
        }
        if (Customers.ContainsKey(id)) return;
        Customers[id] = new Drinker { Npc = npc, Look = new Drunk(npc.Avatar, DooDesch.Compat.GameCompat.NpcFullName(npc)), NextLine = Time.time + 1.5f };
        Mod.Log("St. Anthony's Fire: " + DooDesch.Compat.GameCompat.NpcFullName(npc) + " drank.");
    }

    internal static void CustomerEnds(string id)
    {
        if (!Customers.TryGetValue(id, out var drinker)) return;
        Customers.Remove(id);
        drinker.Look.Sober();
        Mod.Log("St. Anthony's Fire: " + id + " is sober again.");
    }

    private static Drinker? Neighbour(Drinker one)
    {
        Drinker? best = null;
        float near = Arm * Arm;
        foreach (var other in Customers.Values)
        {
            if (other == one || other.Npc == null) continue;
            float far = (other.Npc.transform.position - one.Npc.transform.position).sqrMagnitude;
            if (far >= near) continue;
            near = far;
            best = other;
        }
        return best;
    }

    // The arm on the other one's side goes round the shoulders.
    private static void Embrace(Drinker drinker)
    {
        if (drinker.Bones == null)
        {
            drinker.Bones = new Dictionary<string, Transform>(StringComparer.Ordinal);
            foreach (string bone in new[] { "LeftArm", "LeftForeArm", "LeftHand", "RightArm", "RightForeArm", "RightHand", "Neck" })
            {
                var found = VanceTripKit.Bone(drinker.Npc.Avatar, bone);
                if (found != null) drinker.Bones[bone] = found;
            }
        }
        var body = drinker.Npc.Avatar.transform;
        var to = drinker.With!.Npc.Avatar.transform.position - body.position;
        string side = Vector3.Dot(to, body.right) > 0f ? "Right" : "Left";
        var shoulder = drinker.With.Npc.Avatar.transform.position + Vector3.up * 1.42f;
        float weight = Mathf.SmoothStep(0f, 1f, drinker.Arms);
        void Aim(string from, string joint, Vector3 at)
        {
            if (!drinker.Bones.TryGetValue(from, out var a) || !drinker.Bones.TryGetValue(joint, out var b) || a == null || b == null) return;
            a.rotation = Quaternion.Slerp(Quaternion.identity, Quaternion.FromToRotation(b.position - a.position, at - a.position), weight) * a.rotation;
        }
        Aim(side + "Arm", side + "ForeArm", shoulder);
        Aim(side + "ForeArm", side + "Hand", shoulder + to.normalized * .3f);
    }

    internal static void Reset()
    {
        foreach (var drinker in Customers.Values) drinker.Look.Sober();
        Customers.Clear();
        _on = _forced = false;
        BeerTrip.Reset();
        BeerDrink.Reset();
    }

    internal static string Describe() => "anthony's fire: player " + _on + ", customers " + (Customers.Count == 0 ? "none" : string.Join(", ", Customers.Select(c => c.Key + (c.Value.With != null ? " arm in arm" : " alone"))))
        + " | " + BeerTrip.Describe();
}
