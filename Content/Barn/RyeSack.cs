using Based.Content.MotelRoom;
using Based.Runtime;
using Based.UI;
using UnityEngine;
using Object = UnityEngine.Object;
using Text = Based.UI.Text;

namespace Based.Content.Barn;

// The old sack of rye in the niche of the Barn's cellar. It gives a day's seed once per game day for the whole world; the
// host counts. Each peer places its own sack with the niche.
internal static class RyeSack
{
    internal const int PerDay = 10;
    // The day the sack was last taken from, plus one (0 = never), saved with the story facts.
    private const string DayFact = "barn.ryeday";
    private const string Request = "barn-rye";
    private static bool _listening, _asked;
    private static Transform? _root;

    internal static void Listen()
    {
        if (_listening) return;
        _listening = true;
        VanceStory.Handle(Request, (_, player, _) =>
        {
            int today = VanceStory.Day;
            if (today < 0) return (false, "no-clock");
            if (Mod.Engine.GetFact(DayFact).Value == today + 1) return (false, "empty");
            if (!VanceStory.HostSet(DayFact, today + 1, "seed taken by " + player)) return (false, "not-saved");
            VanceStory.HostSet(BlackRye.FoundFact, 1, "the seed sack was opened");
            return (true, "taken");
        });
    }

    internal static bool Empty => Mod.Engine.GetFact(DayFact).Value == VanceStory.Day + 1;

    internal static void Build(Transform parent)
    {
        if (!BlackRye.Ready)
        {
            Mod.Warn("Rye sack: there is no black rye, so the niche has no sack.");
            return;
        }
        var root = new GameObject("RyeSack").transform;
        root.SetParent(parent, false);
        // The parent stands on the niche's sill. Beside the candles; the sack's front (-x) looks out of the niche.
        root.localPosition = new Vector3(-.255f, 0f, -.12f);
        root.localRotation = Quaternion.Euler(0f, 99f, 0f);
        _root = root;
        if (BreadModels.Put("ryesack", root, Vector3.zero, Quaternion.identity, 1f) == null)
            Mod.Error("Rye sack: no model; only its prompt marks the place in the niche.");
        VanceTripKit.Interact(root, "TakeRye", new Vector3(0f, .15f, 0f), new Vector3(.36f, .34f, .40f),
            () => Empty ? Text.T("Enough for today") : Text.T("Take rye seed"), Reach, () => !Empty && !_asked && !RyeDig.Active);
        BrewGear.BuildSheet(parent);
    }

    private static bool Room()
    {
        if (VanceFavours.HasRoom(BlackRye.SeedId, PerDay)) return true;
        Mod.Log("Rye sack: no room for " + PerDay + " seeds.");
        Notices.Send(Text.T("Black Rye Seed"), Text.T("No room in your pockets."), null, 5f, false);
        return false;
    }

    // The player digs the seed out by hand (RyeDig); what the hand brought up is asked of the host at the end.
    internal static void Reach()
    {
        if (Empty) { Mod.Log("Rye sack: empty for today."); return; }
        if (!Room()) return;
        if (_root != null && RyeDig.Begin(_root, Take)) return;
        Mod.Warn("Rye sack: the seed is taken without the hand work.");
        Take();
    }

    internal static void Take()
    {
        if (!Room()) return;
        _asked = true;
        VanceStory.Request(Request, PerDay, (ok, reason) =>
        {
            _asked = false;
            if (!ok) { Mod.Log("Rye sack: nothing taken (" + reason + ")."); return; }
            if (!VanceFavours.Give(BlackRye.SeedId, PerDay)) Mod.Error("Rye sack: the host gave " + PerDay + " seeds but they found no room; they are lost for today.");
        });
    }

    // Debug: the sack as on a new morning.
    internal static void Refill() => VanceStory.HostSet(DayFact, 0, "debug refill");

    internal static void Reset()
    {
        _asked = false;
        _root = null;
        RyeDig.Reset();
    }
}
