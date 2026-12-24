using Based.Content.MotelRoom;
using Based.Core;
using Based.Runtime;
using Based.UI;
using Il2CppScheduleOne.DevUtilities;
using Il2CppScheduleOne.PlayerScripts;
using UnityEngine;
using NativeProduct = Il2CppScheduleOne.Product.ProductItemInstance;
using Object = UnityEngine.Object;
using Text = Based.UI.Text;

namespace Based.Content.Barn;

// How the offering comes about. Once the sewer's finale is over, the Barn has its cellar and the first black rye was
// harvested, Mr. Vance stands before the Barn's doors at night. He asks for the bread, waits in the nave, and breaking it
// with him leads into the church of 1971 (BarnOfferingTrip). Afterwards more ears grow on every plant, a burnt circle and
// wax lie in the nave, Mr. Vance sells the church's candle stands and crosses (BarnDecor), and Daily Bread eaten on the
// circle at night leads there again.
//
// Mr. Vance at the Barn is this peer's own copy of him; the real one stays in his cellar. Each player can go through it
// once with him; the host keeps the facts.
internal static class BarnOffering
{
    internal const string LineSmell = "I smelled it from Room One. That's Mama's bread, Landlord.";
    internal const string LineNave = "Bring a loaf to the middle of the nave. We break it like she did.";
    internal const string LineWait = "The nave, Landlord. Bring the bread.";
    internal const string LineGrace = "Mama said grace. I only chew.";
    internal const string LineDream = "You had a bad dream, Landlord.";
    internal const string LineShop = "Cleared out the old church. Candle stands. Crosses. They hang the right way round now. Text me.";
    internal const string PromptBreak = "Break the bread with Mr. Vance", PromptBring = "Bring a loaf of Daily Bread";
    internal const string NoticeTitle = "The field knows you now", NoticeBody = "Black Rye: {0} ears per plant";

    // Day of the first harvest plus one; the players who went through it; day of the first offering plus one.
    internal const string HarvestFact = "barn.harvest", OfferedFact = "barn.offered", OfferDayFact = "barn.offerday";
    private const string HarvestRequest = "barn-harvest", OfferRequest = "barn-offering";

    /// <summary>The middle of the circle in the nave, where a player who took the bread there wakes.</summary>
    internal static readonly Vector3 Circle = new(187.2f, .1f, -11f);
    internal static readonly Vector3 Doors = new(181.1f, 0f, -12.75f);
    internal const float CircleReach = 1.7f, StandYaw = 90f;
    private const float Close = 60f;
    // Where he may wait in the nave, the first free one is taken.
    private static readonly Vector3[] Waiting =
    {
        new(189.0f, .1f, -11f), new(185.4f, .1f, -11f), new(189.0f, .1f, -9.6f), new(189.0f, .1f, -12.4f), new(190.4f, .1f, -11f), new(184.2f, .1f, -9.6f)
    };

    internal static Vector3 Stand => Circle;

    private enum Place { None, Doors, Nave }

    private static Place _place;
    private static GameObject? _visitor;
    private static Transform? _body;
    private static Light? _candle;
    private static bool _met, _asked, _started;
    private static float _next, _nextHarvest, _nextBreath, _noticeAt = -1f;

    /// <summary>Debug: he comes whatever the hour and the story say.</summary>
    internal static bool Force;

    // -------------------------------------------------------------------------------------------------------------------
    // Facts
    // -------------------------------------------------------------------------------------------------------------------

    internal static bool CellarDone => Mod.Engine.GetUpgrade(BarnDefinition.BaseId, BarnDefinition.CellarId).Stage == UpgradeStage.Complete;
    internal static bool Harvested => Mod.Engine.GetFact(HarvestFact).Value > 0;
    internal static bool Done => Mod.Engine.GetFact(OfferedFact).Players.Contains(VanceStory.LocalPlayer);
    internal static bool Held => Mod.Engine.GetFact(OfferDayFact).Value > 0;
    internal static bool Met => _met || Done;

    /// <summary>True while Mr. Vance wants this player's bread and the night has come.</summary>
    internal static bool Due => Force || Runtime.StorySwitch.On && !Done && CellarDone && Harvested && VanceStory.Finished && !VanceStory.Asleep && VanceStory.Night()
        && VanceStory.NightId() >= Mod.Engine.GetFact(HarvestFact).Value;

    /// <summary>The first harvest was today; he smells it tomorrow.</summary>
    internal static bool TooEarly => VanceStory.NightId() < Mod.Engine.GetFact(HarvestFact).Value;

    private static bool _listening;

    internal static void Listen()
    {
        if (_listening) return;
        _listening = true;
        VanceStory.Handle(HarvestRequest, (_, player, _) =>
        {
            if (Harvested) return (true, "harvested before");
            if (VanceStory.Day < 0) return (false, "no-clock");
            return VanceStory.HostSet(HarvestFact, VanceStory.Day + 1, "the first black rye, by " + player) ? (true, "first harvest") : (false, "not-saved");
        });
        VanceStory.Handle(OfferRequest, (_, player, _) =>
        {
            var mark = Mod.Engine.MarkFact(OfferedFact, player);
            if (!mark.Applied && mark.Reason != "already-marked") return (false, "not-saved: " + mark.Reason);
            if (mark.Applied) Mod.Changed();
            if (Held) return (true, mark.Applied ? "another player" : "again");
            if (!VanceStory.HostSet(OfferDayFact, Math.Max(0, VanceStory.Day) + 1, "the offering of " + player)) return (false, "not-saved");
            VanceStory.HostSet(BlackRye.YieldFact, 1, "the field knows its landlord");
            MotelVance.SendText(LineShop, "he sells the church's furniture");
            return (true, "first offering");
        });
    }

    // -------------------------------------------------------------------------------------------------------------------
    // Every frame
    // -------------------------------------------------------------------------------------------------------------------

    internal static void Tick()
    {
        TurnToPlayer();
        if (_noticeAt > 0f && Time.unscaledTime >= _noticeAt)
        {
            _noticeAt = -1f;
            Notices.Send(Text.T(NoticeTitle), Text.T(NoticeBody, BlackRye.EarsPerPlant), BreadModels.Icon("rye"), 8f, true);
        }
        if (Time.unscaledTime < _next) return;
        _next = Time.unscaledTime + .5f;
        BarnOfferingMarks.Tick(Held);
        WatchHarvest();
        if (Runtime.StorySwitch.Off && NativeBus.IsHost && DailyBread.Ready && Mod.Engine.GetFact(BlackRye.YieldFact).Value == 0
            && NetworkSingleton<Il2CppScheduleOne.Product.ProductManager>.InstanceExists && DailyBread.Discovered
            && VanceStory.HostSet(BlackRye.YieldFact, 1, "the first Daily Bread, the story is off"))
            _noticeAt = Time.unscaledTime + 14f;
        if (!PlayerSingleton<PlayerCamera>.InstanceExists || Player.Local == null) return;
        bool idle = VanceTrips.Now == VanceTrips.Phase.Idle && !VanceTripWorld.Inside;
        var eye = PlayerSingleton<PlayerCamera>.Instance.transform.position;
        bool wanted = Due && idle && !_started && (eye - Circle).sqrMagnitude < Close * Close;
        if (!wanted)
        {
            if (_place != Place.None && (!idle || _started && !idle || Unseen())) Leave(Due ? "the player is away" : "the night or the visit is over");
            return;
        }
        if (_place == Place.None)
        {
            if (Hidden(Doors)) Appear(Place.Doors, Doors, 270f);
        }
        else if (_place == Place.Doors && _met && !VanceTripUi.Talking && Unseen())
        {
            var free = Waiting.Where(Free).Cast<Vector3?>().FirstOrDefault();
            if (free == null) VanceStory.WarnOnce("offering-nave", "Barn offering: every spot in the nave is taken; Mr. Vance takes the first one all the same.");
            var at = free ?? Waiting[0];
            if (Hidden(at)) Appear(Place.Nave, at, at.x > Circle.x ? 270f : 90f);
        }
    }

    // The first ears or the first loaf in anyone's pockets start the clock.
    private static void WatchHarvest()
    {
        if (_asked || Time.unscaledTime < _nextHarvest || !PlayerSingleton<PlayerInventory>.InstanceExists) return;
        _nextHarvest = Time.unscaledTime + 2f;
        if (Harvested) return;
        var pockets = PlayerSingleton<PlayerInventory>.Instance;
        if (pockets.GetAmountOfItem(BlackRye.EarId) == 0 && pockets.GetAmountOfItem(DailyBread.ProductId) == 0) return;
        _asked = true;
        VanceStory.Request(HarvestRequest, 0, (ok, reason) =>
        {
            _asked = false;
            if (ok) Mod.Log("Barn offering: the harvest is known (" + reason + ").");
            else Mod.Warn("Barn offering: the first harvest was not recorded: " + reason + ".");
        });
    }

    internal static bool Free(Vector3 at)
    {
        foreach (var hit in Physics.OverlapCapsule(at + Vector3.up * .5f, at + Vector3.up * 1.6f, .3f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            if (hit != null && hit.GetComponentInParent<Player>() == null) return false;
        return true;
    }

    // -------------------------------------------------------------------------------------------------------------------
    // Mr. Vance at the Barn
    // -------------------------------------------------------------------------------------------------------------------

    private static bool Unseen() => _visitor == null || Hidden(_visitor.transform.position);

    // Behind the player, far off, or with a wall between.
    internal static bool Hidden(Vector3 feet)
    {
        var camera = PlayerSingleton<PlayerCamera>.Instance.transform;
        var to = feet + Vector3.up * 1.3f - camera.position;
        if (to.magnitude > 45f) return true;
        if (to.magnitude < 2.5f) return false;
        return Vector3.Angle(camera.forward, to) > 68f || Physics.Linecast(camera.position, camera.position + to, 1 << LayerMask.NameToLayer("Default"), QueryTriggerInteraction.Ignore)
            && Physics.Linecast(camera.position, camera.position + to + Vector3.up * .45f, 1 << LayerMask.NameToLayer("Default"), QueryTriggerInteraction.Ignore);
    }

    private static void Appear(Place place, Vector3 at, float yaw)
    {
        if (_visitor != null) Object.Destroy(_visitor);
        _visitor = new GameObject("Based_OfferingVance");
        if (Physics.Raycast(at + Vector3.up * 1.5f, Vector3.down, out RaycastHit ground, 3f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) && Mathf.Abs(ground.point.y - at.y) < .4f) at = ground.point;
        _visitor.transform.position = at;
        _body = null;
        MotelVanceModel.WithStandingPose(() => _body = VanceTripFigures.Standing(MotelVance.Native?.Avatar, _visitor.transform, Vector3.zero, yaw, "Vance")?.transform);
        if (_body == null)
        {
            VanceStory.WarnOnce("offering-body", "Barn offering: Mr. Vance has no body in this save; he does not come to the Barn.");
            Object.Destroy(_visitor);
            _visitor = null;
            _place = Place.None;
            return;
        }
        var beside = Quaternion.Euler(0f, yaw, 0f) * new Vector3(.55f, 0f, .18f);
        VanceTripKit.Model("23_candles", _visitor.transform, beside, Quaternion.Euler(0f, 40f, 0f), 1.3f);
        _candle = VanceTripKit.Lamp(_visitor.transform, "Candle", beside + Vector3.up * .55f + Quaternion.Euler(0f, yaw, 0f) * Vector3.forward * .35f, new Color(1f, .70f, .38f), 5.5f, 1.7f);
        if (place == Place.Doors)
            VanceTripKit.Interact(_visitor.transform, "TalkOffering", Vector3.up * .95f, new Vector3(.9f, 1.9f, .9f), () => Text.T("Talk to Mr. Vance"), Talk, () => !VanceTripUi.Talking);
        else
            VanceTripKit.Interact(_visitor.transform, "BreakBread", Vector3.up * .95f, new Vector3(.9f, 1.9f, .9f), () => Text.T(HasBread ? PromptBreak : PromptBring), Break, () => HasBread && !_started);
        _place = place;
        _nextBreath = Time.unscaledTime + 3f;
        Mod.Log("Barn offering: Mr. Vance stands " + (place == Place.Doors ? "before the doors" : "in the nave") + " at " + at.ToString("F2") + ".");
    }

    private static void Leave(string why)
    {
        if (_visitor != null) Object.Destroy(_visitor);
        _visitor = null;
        _body = null;
        _candle = null;
        _place = Place.None;
        Mod.Log("Barn offering: Mr. Vance is gone from the Barn (" + why + ").");
    }

    private static void TurnToPlayer()
    {
        if (_visitor == null || _body == null || !PlayerSingleton<PlayerCamera>.InstanceExists) return;
        if (_candle != null) _candle.intensity = 1.7f * (.8f + .3f * Mathf.PerlinNoise(Time.time * 2.2f, 4f));
        var to = PlayerSingleton<PlayerCamera>.Instance.transform.position - _visitor.transform.position;
        float far = to.magnitude;
        if (far > 14f) return;
        float yaw = Mathf.Atan2(to.x, to.z) * Mathf.Rad2Deg;
        _body.localRotation = Quaternion.RotateTowards(_body.localRotation, Quaternion.Euler(0f, yaw, 0f), 40f * Time.deltaTime);
        if (far > 6f || Time.unscaledTime < _nextBreath || VanceTripUi.Talking) return;
        _nextBreath = Time.unscaledTime + UnityEngine.Random.Range(5f, 9f);
        VanceJuice.Sound(_visitor.transform.position + Vector3.up * 1.6f, .5f, VanceSounds.Kind.Breath);
    }

    private static void Talk()
    {
        string speaker = Text.T(VanceTrips.SpeakerVance);
        if (_met)
        {
            VanceTripUi.Say(speaker, Text.T(LineWait), 3f);
            return;
        }
        _met = true;
        VanceTripUi.Say(speaker, Text.T(LineSmell), 4f);
        VanceTripUi.Say(speaker, Text.T(LineNave), 4.5f);
        Mod.Log("Barn offering: Mr. Vance asked for the bread.");
    }

    // -------------------------------------------------------------------------------------------------------------------
    // The bread
    // -------------------------------------------------------------------------------------------------------------------

    internal static bool HasBread => PlayerSingleton<PlayerInventory>.InstanceExists && PlayerSingleton<PlayerInventory>.Instance.GetAmountOfItem(DailyBread.ProductId) > 0;

    // One piece out of the pockets: a loose loaf before a baggie, a baggie before a jar.
    private static bool TakeBread()
    {
        var slots = PlayerSingleton<PlayerInventory>.Instance.hotbarSlots;
        Il2CppScheduleOne.ItemFramework.ItemSlot? best = null;
        int least = int.MaxValue;
        for (int i = 0; i < slots.Count; i++)
        {
            var item = slots[i]?.ItemInstance;
            if (item == null || item.ID != DailyBread.ProductId) continue;
            var packaging = item.TryCast<NativeProduct>()?.AppliedPackaging;
            int holds = packaging != null ? packaging.Quantity : 0;
            if (holds >= least) continue;
            least = holds;
            best = slots[i];
        }
        if (best == null) return false;
        best.ChangeQuantity(-1);
        Mod.Log("Barn offering: one Daily Bread taken (" + (least == 0 ? "loose" : "packed, " + least) + ").");
        return true;
    }

    private static void Break()
    {
        if (_started || VanceTrips.Now != VanceTrips.Phase.Idle) return;
        if (!TakeBread())
        {
            Mod.Log("Barn offering: no Daily Bread in the hotbar.");
            return;
        }
        _started = true;
        VanceJuice.Sound(null, .8f, VanceSounds.Kind.Crack);
        VanceJuice.After(.5f, "he chews", () => VanceSounds.Play(VanceSounds.Kind.Chew, .7f));
        VanceTripUi.Say(Text.T(VanceTrips.SpeakerVance), Text.T(LineGrace), 2.6f);
        VanceJuice.After(2.4f, "the offering begins", () => Begin("the bread was broken", again: false));
    }

    /// <summary>
    /// This player ate Daily Bread. True when it leads into the church: beside Mr. Vance in the nave, or at night on the
    /// burnt circle for whoever was there before.
    /// </summary>
    internal static bool Eaten()
    {
        if (Player.Local == null || _started || VanceTrips.Now != VanceTrips.Phase.Idle) return false;
        var at = Player.Local.transform.position;
        if (_place == Place.Nave && _visitor != null && (at - _visitor.transform.position).magnitude < 4f)
        {
            _started = true;
            return Begin("the bread was eaten beside him", again: false);
        }
        if (!OnCircle(at) || !Done || !VanceStory.Night()) return false;
        _started = true;
        return Begin("the bread was eaten on the circle", again: true);
    }

    /// <summary>The player stands with Mr. Vance in the nave on the night of the first offering; that bread is for him.</summary>
    internal static bool BesideHim => _place == Place.Nave && _visitor != null && Player.Local != null && (Player.Local.transform.position - _visitor.transform.position).magnitude < 4f;

    internal static bool OnCircle(Vector3 at) => new Vector2(at.x - Circle.x, at.z - Circle.z).magnitude < CircleReach && Mathf.Abs(at.y - Circle.y - 1f) < 1.5f;

    private static bool Begin(string why, bool again)
    {
        bool begun = VanceTrips.BeginOffering(why, again);
        if (!begun)
        {
            _started = false;
            Mod.Warn("Barn offering: the eyes did not close (" + why + ").");
            if (!again) GiveBack();
        }
        return begun;
    }

    /// <summary>The scene was cut short by an error; the loaf comes back.</summary>
    internal static void Dropped()
    {
        _started = false;
        GiveBack();
    }

    private static void GiveBack()
    {
        if (!VanceFavours.GiveOrHold(DailyBread.ProductId)) Mod.Error("Barn offering: the Daily Bread could not be given back.");
    }

    /// <summary>The blow fell: the host records it and the world changes.</summary>
    internal static void Offered()
    {
        _started = false;
        bool first = !Done;
        VanceStory.Request(OfferRequest, 0, (ok, reason) =>
        {
            if (!ok)
            {
                Mod.Error("Barn offering: the host did not record the offering: " + reason + ".");
                return;
            }
            Mod.Log("Barn offering: recorded (" + reason + ").");
            if (first) _noticeAt = Time.unscaledTime + 14f;
        });
    }

#if DEBUG
    internal static void DebugTalk() => Talk();
    internal static void DebugBreak() => Break();
#endif

    internal static void Reset()
    {
        _visitor = null;
        _body = null;
        _candle = null;
        _place = Place.None;
        _met = _asked = _started = false;
        _noticeAt = -1f;
        Force = false;
        BarnOfferingMarks.Reset();
    }

    internal static string Describe() => "offering: cellar " + CellarDone + ", harvest " + Mod.Engine.GetFact(HarvestFact).Value + ", finale " + VanceStory.Finished + ", night " + VanceStory.NightId()
        + ", due " + Due + ", met " + _met + ", done " + Done + ", day " + Mod.Engine.GetFact(OfferDayFact).Value + ", ears " + BlackRye.EarsPerPlant
        + ", visitor " + _place + (_visitor != null ? " at " + _visitor.transform.position.ToString("F2") : "") + ", marks " + BarnOfferingMarks.Shown;
}

// What stays in the nave's floor after the first offering: the burnt circle and remains of wax at its five points. Flat,
// without colliders; anything can stand on it.
internal static class BarnOfferingMarks
{
    private const float Across = 3.1f;
    private static GameObject? _root;

    internal static bool Shown => _root != null;

    internal static void Tick(bool wanted)
    {
        if (wanted == (_root != null)) return;
        if (!wanted)
        {
            Object.Destroy(_root);
            _root = null;
            Mod.Log("Barn offering: the circle is gone from the nave.");
            return;
        }
        _root = new GameObject("Based_OfferingCircle");
        _root.transform.position = BarnOffering.Circle;
        var burnt = VanceTripKit.Mat("offering-burn", new Color(.30f, .24f, .20f), .02f, VanceTripKit.Cached("offering-burn", () => BarnOfferingTrip.Pentagram("offering-burn", 1024, burnt: true)));
        burnt.SetFloat("_AlphaClip", 1f);
        burnt.SetFloat("_Cutoff", .5f);
        burnt.EnableKeyword("_ALPHATEST_ON");
        burnt.renderQueue = (int)UnityEngine.Rendering.RenderQueue.AlphaTest;
        // Its lower tip points to the doors.
        VanceTripKit.Panel(_root.transform, "Burnt", new Vector3(0f, .006f, 0f), Vector3.up, new Vector2(Across, Across), burnt, -90f);
        var wax = VanceTripKit.Mat("offering-wax", new Color(.80f, .74f, .60f), .35f);
        var rng = new System.Random(1971);
        float R(float a, float b) => a + (b - a) * (float)rng.NextDouble();
        for (int i = 0; i < 5; i++)
        {
            float turn = (36f + i * 72f + 90f) * Mathf.Deg2Rad;
            var tip = new Vector3(Mathf.Sin(turn), 0f, Mathf.Cos(turn)) * Across * .44f;
            // A flat puddle, the stump in it and a few drops beside.
            Blob("Puddle", tip, new Vector3(R(.13f, .19f), .016f, R(.12f, .17f)), R(0f, 180f));
            Blob("Stump", tip + new Vector3(R(-.02f, .02f), .006f, R(-.02f, .02f)), new Vector3(.055f, R(.03f, .07f), .055f), 0f);
            for (int k = 0; k < 4; k++) Blob("Drop", tip + new Vector3(R(-.24f, .24f), 0f, R(-.24f, .24f)), new Vector3(R(.02f, .05f), .010f, R(.02f, .05f)), R(0f, 180f));
        }
        void Blob(string name, Vector3 at, Vector3 size, float yaw)
        {
            var blob = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            Object.Destroy(blob.GetComponent<Collider>());
            blob.name = name;
            blob.transform.SetParent(_root!.transform, false);
            blob.transform.localPosition = at;
            blob.transform.localRotation = Quaternion.Euler(0f, yaw, 0f);
            blob.transform.localScale = size;
            var drawn = blob.GetComponent<MeshRenderer>();
            drawn.sharedMaterial = wax;
            drawn.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }
        Mod.Log("Barn offering: the burnt circle lies in the nave at " + BarnOffering.Circle + ".");
    }

    internal static void Reset() => _root = null;
}
