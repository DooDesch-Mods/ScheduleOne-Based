using Based.Content.MotelRoom;
using Il2CppScheduleOne.DevUtilities;
using Il2CppScheduleOne.PlayerScripts;
using UnityEngine;
using Object = UnityEngine.Object;
using Text = Based.UI.Text;

namespace Based.Content.Barn;

// The night after the first barrel was tapped Mr. Vance stands in the Barn's cellar beside the seed sack and tells the player
// that bread and beer belong together. Only for a player who broke the bread with him before. Like at the offering he is
// this peer's own copy; he comes and goes only where the player does not look.
internal static class BarnTasting
{
    internal const string LineSnack = "Bread without the cup is just a snack, Landlord.";
    internal const string LineBoth = "Eat one. Drink one. Same night. I will set the table.";
    private const string VisitedFact = "barn.tasted", Request = "barn-tasted";
    private const float Near = 40f, Hears = 4.2f;

    private static readonly Vector3[] Spots =
    {
        new(184.2f, BarnCellar.Floor, -12.3f), new(184.2f, BarnCellar.Floor, -9.7f), new(185.9f, BarnCellar.Floor, -11.0f), new(188.9f, BarnCellar.Floor, -11.0f), new(191.9f, BarnCellar.Floor, -11.0f)
    };

    private static bool _listening, _said, _asked;
    private static GameObject? _visitor;
    private static Transform? _body;
    private static Light? _candle;
    private static float _next, _breath;

    /// <summary>Debug: he comes whatever the hour and the story say.</summary>
    internal static bool Force;

    private static bool Visited => Mod.Engine.GetFact(VisitedFact).Players.Contains(VanceStory.LocalPlayer);

    internal static bool Due => Force || Runtime.StorySwitch.On && !Visited && BrewGear.Tapped && BarnOffering.Done && BarnOffering.CellarDone && VanceStory.Night() && VanceStory.NightId() >= Mod.Engine.GetFact(BrewGear.BarrelFact).Value;

    internal static void Listen()
    {
        if (_listening) return;
        _listening = true;
        VanceStory.Handle(Request, (_, player, _) =>
        {
            var mark = Mod.Engine.MarkFact(VisitedFact, player);
            if (!mark.Applied && mark.Reason != "already-marked") return (false, "not-saved: " + mark.Reason);
            if (mark.Applied) Mod.Changed();
            return (true, mark.Reason);
        });
    }

    internal static void Tick()
    {
        Turn();
        if (Time.unscaledTime < _next) return;
        _next = Time.unscaledTime + .5f;
        if (!PlayerSingleton<PlayerCamera>.InstanceExists || Player.Local == null) return;
        bool idle = VanceTrips.Now == VanceTrips.Phase.Idle && !VanceTripWorld.Inside && !VanceScene.Active;
        bool wanted = (Due || _visitor != null && !_said) && idle && (VanceJuice.Eye - Spots[2]).magnitude < Near;
        if (_visitor != null)
        {
            if ((!wanted || _said && !VanceTripUi.Talking) && BarnOffering.Hidden(_visitor.transform.position)) Leave(_said ? "he said it" : "the player is away");
            return;
        }
        if (!wanted || _said) return;
        foreach (var spot in Spots)
        {
            if (!BarnOffering.Free(spot) || !BarnOffering.Hidden(spot)) continue;
            Appear(spot);
            return;
        }
    }

    private static void Appear(Vector3 at)
    {
        if (Physics.Raycast(at + Vector3.up * 1.2f, Vector3.down, out RaycastHit ground, 2f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)) at = ground.point;
        _visitor = new GameObject("Based_TastingVance");
        _visitor.transform.position = at;
        MotelVanceModel.WithStandingPose(() => _body = VanceTripFigures.Standing(MotelVance.Native?.Avatar, _visitor.transform, Vector3.zero, 90f, "Vance")?.transform);
        if (_body == null)
        {
            VanceStory.WarnOnce("tasting-body", "Barn tasting: Mr. Vance has no body in this save; he does not come to the cellar.");
            Object.Destroy(_visitor);
            _visitor = null;
            _said = true;
            return;
        }
        BreadModels.Put("beer-open", _visitor.transform, new Vector3(-.34f, 0f, -.30f), Quaternion.Euler(0f, 30f, 0f), 1f);
        VanceTripKit.Model("23_candles", _visitor.transform, new Vector3(-.10f, 0f, .52f), Quaternion.Euler(0f, 40f, 0f), 1.2f);
        _candle = VanceTripKit.Lamp(_visitor.transform, "Candle", new Vector3(-.45f, .55f, .45f), new Color(1f, .70f, .38f), 5f, 1.6f);
        VanceTripKit.Interact(_visitor.transform, "TalkTasting", Vector3.up * .95f, new Vector3(.9f, 1.9f, .9f), () => Text.T("Talk to Mr. Vance"), Talk, () => !VanceTripUi.Talking);
        _breath = Time.unscaledTime + 2f;
        Mod.Log("Barn tasting: Mr. Vance stands in the cellar at " + at.ToString("F2") + ".");
    }

    private static void Turn()
    {
        if (_visitor == null || _body == null) return;
        if (_candle != null) _candle.intensity = 1.6f * (.8f + .3f * Mathf.PerlinNoise(Time.time * 2.2f, 9f));
        var to = VanceJuice.Eye - _visitor.transform.position;
        float far = to.magnitude;
        if (far > 12f) return;
        _body.localRotation = Quaternion.RotateTowards(_body.localRotation, Quaternion.Euler(0f, Mathf.Atan2(to.x, to.z) * Mathf.Rad2Deg, 0f), 40f * Time.deltaTime);
        if (far < Hears && !_said && !VanceTripUi.Talking && !BarnOffering.Hidden(_visitor.transform.position)) Talk();
        if (Time.unscaledTime < _breath || VanceTripUi.Talking) return;
        _breath = Time.unscaledTime + UnityEngine.Random.Range(5f, 9f);
        VanceJuice.Sound(_visitor.transform.position + Vector3.up * 1.6f, .5f, VanceSounds.Kind.Gulp);
    }

    private static void Talk()
    {
        string speaker = Text.T(VanceTrips.SpeakerVance);
        VanceTripUi.Say(speaker, Text.T(LineSnack), 4f);
        VanceTripUi.Say(speaker, Text.T(LineBoth), 4.5f);
        _said = true;
        if (_asked) return;
        _asked = true;
        Mod.Log("Barn tasting: Mr. Vance spoke of bread and cup.");
        VanceStory.Request(Request, 0, (ok, reason) =>
        {
            if (!ok) Mod.Warn("Barn tasting: the visit was not recorded, he comes again tomorrow: " + reason + ".");
        });
    }

    private static void Leave(string why)
    {
        if (_visitor != null) Object.Destroy(_visitor);
        _visitor = null;
        _body = null;
        _candle = null;
        Force = false;
        Mod.Log("Barn tasting: Mr. Vance is gone from the cellar (" + why + ").");
    }

    internal static void Reset()
    {
        _visitor = null;
        _body = null;
        _candle = null;
        _said = _asked = false;
        Force = false;
        _next = 0f;
    }

    internal static string Describe() => "tasting: due " + Due + ", visited " + Visited + ", here " + (_visitor != null ? _visitor.transform.position.ToString("F2") : "no") + ", said " + _said;
}
