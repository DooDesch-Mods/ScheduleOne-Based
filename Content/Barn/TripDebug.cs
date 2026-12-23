#if DEBUG
using System.Globalization;
using Il2CppScheduleOne.PlayerScripts;
using UnityEngine;
using NativeProduct = Il2CppScheduleOne.Product.ProductItemInstance;
using NativeRegistry = Il2CppScheduleOne.Registry;

namespace Based.Content.Barn;

// "baseddiag barntrip ...": the trips of bread and beer at any second, without the four minutes before it.
internal static class TripDebug
{
    private static string Heights(float x0, float z0, float x1, float z1, float step)
    {
        var lines = new List<string>();
        for (float z = z0; z <= z1; z += step)
        {
            var row = new List<string>();
            for (float x = x0; x <= x1; x += step)
                row.Add(Physics.Raycast(new Vector3(x, 120f, z), Vector3.down, out RaycastHit hit, 200f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) ? hit.point.y.ToString("0.0", CultureInfo.InvariantCulture) : "-99");
            lines.Add(string.Join(",", row));
        }
        string file = System.IO.Path.Combine(MelonLoader.Utils.MelonEnvironment.UserDataDirectory, "based-heights.csv");
        System.IO.File.WriteAllLines(file, lines);
        return "heights: " + lines.Count + " rows in " + file;
    }

    private static string Parts(Vector3 low, Vector3 high)
    {
        var found = new Dictionary<string, (int All, int Off, int Batched, Bounds Whole)>();
        foreach (var renderer in UnityEngine.Object.FindObjectsOfType<MeshRenderer>(true))
        {
            var bounds = renderer.bounds;
            var c = bounds.center;
            if (c.x < low.x || c.y < low.y || c.z < low.z || c.x > high.x || c.y > high.y || c.z > high.z) continue;
            var path = new List<string>();
            for (var t = renderer.transform; t != null; t = t.parent) path.Insert(0, t.name);
            string key = string.Join("/", path.Take(Math.Min(4, Math.Max(1, path.Count - 1))));
            bool known = found.TryGetValue(key, out var was);
            if (known) was.Whole.Encapsulate(bounds);
            else was.Whole = bounds;
            found[key] = (was.All + 1, was.Off + (renderer.enabled && renderer.gameObject.activeInHierarchy ? 0 : 1), was.Batched + (renderer.isPartOfStaticBatch ? 1 : 0), was.Whole);
        }
        foreach (var (key, one) in found.OrderByDescending(f => f.Value.All).Take(40))
            Mod.Log("parts: " + one.All + " (" + one.Off + " off, " + one.Batched + " batched) " + key + " from " + one.Whole.min.ToString("F1") + " to " + one.Whole.max.ToString("F1"));
        return "parts: " + found.Values.Sum(f => f.All) + " in " + found.Count + " groups";
    }

    internal static string Run(List<string> args)
    {
        string what = args.Count > 1 ? args[1] : "status";
        string more = args.Count > 2 ? args[2] : "";
        switch (what)
        {
            case "status":
                break;
            case "bread":
                if (more == "off") { Enlightenment.Force(false); break; }
                Enlightenment.Force(true);
                if (more.Length > 0) BreadTrip.Jump(F(more));
                break;
            case "beer":
                if (more == "off") { AnthonysFire.Force(false); break; }
                AnthonysFire.Force(true);
                if (more.Length > 0) BeerTrip.Jump(F(more));
                break;
            case "supper":
                if (more == "off") { MotelRoom.VanceScene.End("debug"); break; }
                if (more.Length > 0) LastSupper.Jump(F(more), args.Count > 3 ? F(args[3]) : 0f, args.Count > 4 ? F(args[4]) : 0f);
                else if (!LastSupper.Begin("debug", force: true)) throw new InvalidOperationException("the supper did not begin");
                break;
            case "take":
                // take bread|beer: the product itself, with everything the game does about it.
                Player.Local.ConsumeProduct(NativeRegistry.GetItem(more == "beer" ? Beer.ProductId : DailyBread.ProductId)?.GetDefaultInstance(1)?.TryCast<NativeProduct>()
                    ?? throw new InvalidOperationException(more + " is not registered or no product"));
                break;
            case "sober":
                Enlightenment.Force(false);
                AnthonysFire.Force(false);
                // Each peer lets the product of every player run out by itself, so this ends all of them here.
                foreach (var player in Player.PlayerList) player.ClearProduct();
                break;
            case "guest":
                // guest <npcId> bread|beer|off [<ahead> <right>]: the last two put him that far before the player.
                if (args.Count > 5)
                {
                    var who = Il2CppScheduleOne.NPCs.NPCManager.GetNPC(more) ?? throw new ArgumentException("no NPC " + more);
                    var me = Player.Local.transform;
                    who.Movement.Stop();
                    who.Movement.Warp(me.position - Vector3.up * .95f + me.forward * F(args[4]) + me.right * F(args[5]));
                }
                if (args.Count < 4) throw new ArgumentException("baseddiag barntrip guest <npcId> bread|beer|off");
                if (args[3] == "bread") Enlightenment.CustomerStarts(more);
                else if (args[3] == "beer") AnthonysFire.CustomerStarts(more);
                else
                {
                    Enlightenment.CustomerEnds(more);
                    AnthonysFire.CustomerEnds(more);
                }
                break;
            case "heights":
                // heights <x0> <z0> <x1> <z1> <step>: what stands highest at each place, for planning the way of the table.
                return Heights(F(args[2]), F(args[3]), F(args[4]), F(args[5]), F(args[6]));
            case "parts":
                // parts <x0> <y0> <z0> <x1> <y1> <z1>: what is drawn in a box, counted by where it hangs in the scene.
                return Parts(new Vector3(F(args[2]), F(args[3]), F(args[4])), new Vector3(F(args[5]), F(args[6]), F(args[7])));
            case "reduced":
                TripStage.Reduce(more is "on" or "1");
                break;
            default:
                throw new ArgumentException("baseddiag barntrip [status|bread [second|off]|beer [second|off]|supper [second [yaw pitch]|off]|take bread|beer|sober|guest <npcId> bread|beer|off [<ahead> <right>]|reduced on|off]");
        }
        return BreadTrip.Describe() + " | " + AnthonysFire.Describe() + " | " + LastSupper.Describe() + " | " + TripStage.Describe() + " | " + TripBodies.Describe();
    }

    private static float F(string text) => float.Parse(text, CultureInfo.InvariantCulture);
}
#endif
