using Based.Core;
using Based.Runtime;
using Il2CppFishNet;
using Il2CppFishNet.Object;
using Il2CppScheduleOne.DevUtilities;
using Personnel.Model;
using S1API.Entities;
using UnityEngine;
using NativeNpc = Il2CppScheduleOne.NPCs.NPC;
using Object = UnityEngine.Object;
using Text = Based.UI.Text;

namespace Based.Content.MotelRoom;

// Mr. Vance, who has lived under Room One since 1994. He stays out of sight until the cellar is finished, then kneels in
// the cellar's north-west corner facing the wall. A player who comes within four metres makes him stand and turn his
// head, then his body. His talk follows the cellar's story step; once he is told the rent is paid, he becomes a supplier
// on the next morning. The host places him; every peer runs his posture, head lamp and flies for its own player.
internal static class MotelVance
{
    internal const string Id = "based_motel_vance";
    internal const string DeadDrop = "d66b3fd6-7b7f-4e98-b000-6d5a197f7437";

    internal static readonly Vector3 Spot = new(-72.55f, MotelCellar.CellarFloor, 85.95f + MotelCellar.NorthShift);
    private static readonly Vector3 Wall = new(-72.55f, -1.6f, 86.6f + MotelCellar.NorthShift);
    private static readonly Vector3 SpawnAt = new(-67.4f, 0f, 73.4f);
    private const float StandDistance = 4f, HeadFirst = .7f, ScanInterval = 1f, DriftCheck = 3f, DriftLimit = 1.2f;
    private const string Container = "based_motel_vance";
    private const string InteriorArea = "PropertyInterior";
    private const string ChoiceWho = "VANCE_WHO", ChoiceWant = "VANCE_WANT", ChoicePay = "VANCE_IF_I_PAY", ChoiceTold = "VANCE_RENT_PAID", ChoiceMix = "VANCE_SHOW_MIX";

    // Player-visible lines, as in the approved persona.
    internal const string LineFound = "Landlord! You found me. I found you first. Years ago.";
    internal const string LineRoomOne = "Room one. Paid through ninety-four. After that the walls started paying me.";
    internal const string LineRent = "Donna wants her rent. Thirty years. Nineteen hundred and ninety-four dollars. I counted. I count everything. I counted your steps up there.";
    internal const string LineDeal = "You pay her, I work for you. I don't sleep. I haven't slept since ninety-four.";
    internal const string LinePaid = "Paid? Paid. I'm a tenant. I'll be so quiet, landlord. You'll never know where I am.";
    internal const string LineSupplier = "Got a guy. Well. I am the guy. Text me. I know you're awake.";
    internal const string ChoiceWhoText = "Who are you?", ChoiceWantText = "What do you want?", ChoicePayText = "And if I pay?", ChoiceToldText = "Donna got her rent.";

    private static readonly string[] General =
    {
        "I watch you sleep sometimes. Not every night. Most nights.",
        "You got anything? Anything. I'm not picky. Look around. I'm not picky.",
        "Those are my teeth. By year. Ninety-eight was a bad year.",
        "Rain comes in through the grate. I drink it before it touches the floor.",
        "Don't sit on the mattress. Something still lives in it. It doesn't pay rent either.",
        "You smell like outside. Stand closer. Closer.",
        "I dug all this with a spoon. You got a bigger spoon?",
        "The last guy who came down here left. He left. Most of him."
    };

    private static bool _registered, _hooked, _placed, _shown, _standing, _attachFailed, _waresReported;
    private static Personnel.PersonnelNpc? _npc;
    private static NativeNpc? _native;
    private static readonly List<(Collider Collider, bool Enabled)> Colliders = new();
    private static float _nextScan, _nextDrift, _standSince;
    private static int _lastLine = -1, _missedWarps, _dialogueStep = -1;
    private static Light? _lamp;
    // Weak: the wall is a hand's breadth from his face, and a stronger spot made that patch the brightest spot in the room
    // after the TV, seen from across the cellar.
    private static float _lampBase = .18f, _nextFlicker;
    private static readonly List<(Transform Fly, float Phase, float Radius, float Height)> Flies = new();
    private static readonly HashSet<string> Warned = new();

    internal static NativeNpc? Native => _native;
    internal static bool Present => _shown;

    internal static void Initialize()
    {
        if (_registered) return;
        if (!Personnel.API.TryGet(Id, out _))
        {
            var definition = new NpcDef
            {
                Id = Id, SaveId = Id, Source = "Based", DisplayName = "Mr. Vance",
                Spawn = new NpcSpawn { Physical = true, Auto = false, Region = "Northtown", Position = SpawnAt },
                Contact = new NpcContact { Visible = false, MapMarker = false },
                Behavior = new NpcBehavior { Aggression = 0, Conversation = "none", MaxHealth = 100, Scale = 1 },
                Supplier = new NpcSupplier { Items = MotelVanceWares.Ids.ToList(), StashDeadDrop = DeadDrop },
                Appearance = Look()
            };
            if (!Personnel.API.Register(definition)) throw new InvalidOperationException("Based could not register the Personnel definition " + Id);
        }
        _registered = true;
        Mod.Log("Mr. Vance: Personnel definition " + Id + " registered (supplier of " + string.Join(", ", MotelVanceWares.Ids) + ", dead drop " + DeadDrop + ").");
    }

    // Grey-green and starved, balding with greasy strands, a black mouth, wounds, a filthy robe over yellowed underwear,
    // barefoot, with long arms and a slightly small head.
    private static NpcAppearance Look()
    {
        var skin = new Color(.55f, .58f, .45f, 1f);
        return new NpcAppearance
        {
            Gender = 0,
            Height = 1.06f,
            Weight = 0f,
            SkinColor = skin,
            LeftEyeLidColor = skin,
            RightEyeLidColor = skin,
            HairPath = "Avatar/Hair/Balding/Balding",
            HairColor = new Color(.12f, .11f, .09f, 1f),
            EyebrowScale = .3f,
            EyebrowThickness = .4f,
            LeftEyeTop = .78f,
            LeftEyeBottom = .3f,
            RightEyeTop = .32f,
            RightEyeBottom = .08f,
            EyeBallTint = new Color(.9f, .86f, .62f, 1f),
            PupilDilation = 1f,
            FaceLayers = new List<NpcLayer>
            {
                new() { Path = "Avatar/Layers/Face/Face_Agape", Tint = Color.black },
                new() { Path = "Avatar/Layers/Face/TiredEyes", Tint = new Color(.2f, .12f, .1f, 1f) },
                new() { Path = "Avatar/Layers/Face/OldPersonWrinkles", Tint = new Color(.25f, .22f, .16f, 1f) },
                new() { Path = "Avatar/Layers/Face/EyeShadow", Tint = new Color(.12f, .1f, .08f, 1f) },
                new() { Path = "Avatar/Layers/Face/FaceTattoos1", Tint = new Color(.42f, .05f, .04f, 1f) }
            },
            BodyLayers = new List<NpcLayer>
            {
                new() { Path = "Avatar/Layers/Top/UpperBodyTattoos", Tint = new Color(.3f, .16f, .08f, 1f) },
                new() { Path = "Avatar/Layers/Top/V-Neck", Tint = new Color(.78f, .72f, .45f, 1f) },
                new() { Path = "Avatar/Layers/Bottom/MaleUnderwear", Tint = new Color(.74f, .68f, .46f, 1f) }
            },
            Accessories = new List<NpcLayer>
            {
                new() { Path = "Avatar/Accessories/Waist/PriestGown/PriestGown", Tint = new Color(.3f, .26f, .19f, 1f) }
            },
            Distortion = new Dictionary<string, BoneDistortion>
            {
                ["LeftShoulder"] = new() { Scale = new Vector3(1.22f, 1.22f, 1.22f) },
                ["RightShoulder"] = new() { Scale = new Vector3(1.22f, 1.22f, 1.22f) },
                ["HeadBone"] = new() { Scale = new Vector3(.95f, .95f, .95f) }
            }
        };
    }

    internal static void Tick()
    {
        if (!_registered) return;
        if (!_waresReported)
        {
            _waresReported = true;
            MotelVanceWares.ReportMixing();
        }
        if ((_npc == null || _npc.gameObject == null) && Time.unscaledTime >= _nextScan)
        {
            _nextScan = Time.unscaledTime + ScanInterval;
            Scan();
        }
        if (_npc != null && _native != null && _npc.gameObject != null) MotelVanceStash.Tick(_native, _npc.Relationship.IsUnlocked);
        if (_npc == null || _native == null || _npc.gameObject == null || !_npc.gameObject.activeInHierarchy) return;
        var cellar = Mod.Engine.GetUpgrade(MotelDefinition.BaseId, MotelDefinition.CellarId);
        // The game picks his talk when the player presses the key, before the conversation-start hook runs; a story step
        // that moved since (his own choice, Donna's payment, the host's sync) needs his talk rebuilt right away.
        if (TalkKey(cellar.StoryStep) != _dialogueStep && !_npc.Dialogue.IsDialogueInProgress) RefreshDialogue();
        bool present = cellar.Stage == UpgradeStage.Complete && Runtime.StorySwitch.On;
        if (!present)
        {
            if (_shown || _placed) Mod.Log("Mr. Vance leaves sight: the cellar is not finished or the story is off.");
            SetShown(false);
            MotelVanceModel.Keep(false);
            _placed = false;
            return;
        }
        if (InstanceFinder.IsServer) Place();
        SetShown(true);
        // While he feeds the player, his living copy stands in his place.
        MotelVanceModel.Keep(!VanceFeeding.Active);
        Posture();
        Animate();
    }

    /// <summary>Breaks off the talk with him if one runs.</summary>
    internal static void EndTalk()
    {
        if (_npc != null && _npc.Dialogue.IsDialogueInProgress) _npc.Dialogue.End();
        if (_native != null && _native.DialogueHandler != null) _native.DialogueHandler.HideWorldspaceDialogue();
    }

    private static void Scan()
    {
        foreach (var npc in NPC.All)
        {
            if (npc is not MotelVanceNpc vance || vance.gameObject == null) continue;
            var network = vance.gameObject.GetComponent<NetworkObject>();
            if (network == null || !network.IsSpawned || !vance.gameObject.activeInHierarchy)
            {
                WarnOnce("spawn", "Mr. Vance waits for his network spawn: " + (network == null ? "no NetworkObject" : "spawned=" + network.IsSpawned + ", active=" + vance.gameObject.activeInHierarchy) + ".", info: true);
                return;
            }
            if (_attachFailed) return;
            try { Attach(vance); }
            catch (Exception error)
            {
                _attachFailed = true;
                Mod.Error("Mr. Vance could not be attached: " + error);
            }
            return;
        }
    }

    private static void Attach(Personnel.PersonnelNpc npc)
    {
        var native = npc.gameObject.GetComponent<NativeNpc>() ?? throw new InvalidOperationException("Mr. Vance has no vanilla NPC component.");
        _npc = npc;
        _native = native;
        _placed = false;
        _shown = native.isVisible;
        Colliders.Clear();
        foreach (var collider in npc.gameObject.GetComponentsInChildren<Collider>(true)) Colliders.Add((collider, collider.enabled));
        var talk = npc.gameObject.GetComponentInChildren<Il2CppScheduleOne.Dialogue.DialogueController>(true)?._interactable;
        if (talk != null)
        {
            // He faces the wall; vanilla only talks from the front half.
            talk.LimitInteractionAngle = false;
            talk.Priority = 1;
            if (talk.gameObject.name != "Based_VanceTalk")
            {
                // The NPC's own object carries the template's generic name; this one names him for traces and the test bridge.
                talk.gameObject.name = "Based_VanceTalk";
                // Vanilla sets "Talk to " + his first name on every hover, which is only "Mr."; this listener runs after it.
                var prompt = talk;
                talk.onHovered.AddListener((UnityEngine.Events.UnityAction)(() =>
                {
                    if (prompt._interactionState == Il2CppScheduleOne.Interaction.InteractableObject.EInteractableState.Default)
                        prompt.SetMessage(Text.T("Talk to Mr. Vance"));
                }));
            }
        }
        else Mod.Warn("Mr. Vance has no talk interaction; he can only be talked to from his front.");
        if (!_hooked)
        {
            npc.Dialogue.OnConversationStart(RefreshDialogue);
            npc.Dialogue.OnChoiceSelected(ChoicePay, () => Advance(MotelDefinition.StoryTalked, "he named his deal"));
            npc.Dialogue.OnChoiceSelected(ChoiceTold, () => Advance(MotelDefinition.StoryTold, "the player told him the rent is paid"));
            npc.Dialogue.OnChoiceSelected(ChoiceMix, VanceQuest.MixShown);
            // The hints he gives are counted when the answer that held them is displayed; the extra choices of his talk run their own part.
            npc.Dialogue.OnNodeDisplayed("ENTRY", () => VanceHangouts.AnswerShown(0));
            npc.Dialogue.OnNodeDisplayed("MIX", () => VanceHangouts.AnswerShown(1));
            foreach (string id in VanceHangouts.ChoiceIds)
            {
                string choice = id;
                npc.Dialogue.OnChoiceSelected(choice, () => VanceHangouts.ChoiceSelected(choice));
            }
            _hooked = true;
        }
        RefreshDialogue();
        MotelVanceHurt.Apply(native);
        MotelVanceModel.Attach(native);
        BuildLamp();
        BuildFlies();
        Mod.Log("Mr. Vance attached (" + npc.ID + "); host=" + InstanceFinder.IsServer + ", supplier root=" + npc.Supplier.IsSupplier + ".");
    }

    // Host: he kneels at his spot and is put back there when the game moved him off it.
    private static void Place()
    {
        if (_npc == null) return;
        if (_placed)
        {
            if (Time.unscaledTime < _nextDrift || _npc.Dialogue.IsDialogueInProgress) return;
            _nextDrift = Time.unscaledTime + DriftCheck;
            float drift = Vector3.Distance(_npc.Position, Spot);
            if (drift <= DriftLimit)
            {
                _missedWarps = 0;
                FaceWall("check");
                return;
            }
            Mod.Log("Mr. Vance drifted " + drift.ToString("F1") + " m from his corner; put back.");
        }
        HoldStill();
        _npc.Movement.Warp(Spot);
        _npc.Movement.FacePoint(Wall);
        _placed = true;
        _nextDrift = Time.unscaledTime + DriftCheck;
        float off = Vector3.Distance(_npc.Position, Spot);
        if (off > DriftLimit && ++_missedWarps == 3)
            Mod.Warn("Mr. Vance's warp to his corner lands " + off.ToString("F1") + " m off at " + _npc.Position + " three times in a row; the cellar's walking map is out of his reach.");
        Mod.Log("Mr. Vance placed in the cellar at " + Spot + (off > DriftLimit ? ", landed " + off.ToString("F1") + " m off" : "") + ".");
    }

    // The game turns his whole body to whoever talks to him, and the look controller only undoes its own turn on top of
    // that; he turns back to the wall when he kneels again and whenever the host finds him turned away.
    private static void FaceWall(string why)
    {
        if (_npc?.gameObject == null) return;
        float off = WallOff();
        if (off < 15f) return;
        if (_npc.Dialogue.IsDialogueInProgress)
        {
            Mod.Log("Mr. Vance stays turned " + off.ToString("F0") + " deg from the wall while he talks (" + why + ").");
            return;
        }
        _npc.Movement.FacePoint(Wall);
        Mod.Log("Mr. Vance turns back to the wall from " + off.ToString("F0") + " deg (" + why + ").");
    }

#if DEBUG
    // Debug: turns his body about the vertical axis, the way a talk turns him to the player.
    internal static string DebugTurn(float degrees)
    {
        if (_npc?.gameObject == null) return "Mr. Vance is not there";
        _npc.gameObject.transform.Rotate(0f, degrees, 0f, Space.World);
        return "Mr. Vance turned " + degrees.ToString("0") + " deg, now " + WallOff().ToString("F0") + " deg off the wall";
    }
#endif

    // How far his body (the NPC's root, without the look controller's turn on top) points away from the wall, in degrees.
    private static float WallOff()
    {
        if (_npc?.gameObject == null) return 0f;
        var forward = _npc.gameObject.transform.forward;
        var toWall = Wall - _npc.Position;
        toWall.y = 0f;
        return Vector3.Angle(new Vector3(forward.x, 0f, forward.z), toWall);
    }

    // The NPC template brings schedule actions; an active walk sends him up to the street and back every few seconds.
    // He has no day of his own, so his schedule stays off while he lives in the cellar.
    private static void HoldStill()
    {
        // MapExpansions bakes the cellar's walking map as the property interior area, which a customer's agent leaves
        // out: a warp to his corner would land on the nearest map he may use, on the lawn above.
        var agent = _native?.GetComponentInChildren<UnityEngine.AI.NavMeshAgent>(true);
        int interior = UnityEngine.AI.NavMesh.GetAreaFromName(InteriorArea);
        if (agent == null) WarnOnce("agent", "Mr. Vance has no NavMesh agent; his warp cannot reach the cellar's walking map.");
        else if (interior < 0) WarnOnce("area", "Mr. Vance: this game defines no NavMesh area '" + InteriorArea + "'; his warp may miss the cellar.");
        else if ((agent.areaMask & (1 << interior)) == 0)
        {
            agent.areaMask |= 1 << interior;
            Mod.Log("Mr. Vance may now stand on the property interior area (agent type " + agent.agentTypeID + ", mask " + agent.areaMask + ").");
        }
        var schedule = _native?.GetComponentInChildren<Il2CppScheduleOne.NPCs.NPCScheduleManager>(true);
        if (schedule == null)
        {
            WarnOnce("schedule", "Mr. Vance has no schedule manager; nothing to switch off.", info: true);
            return;
        }
        if (!schedule.ScheduleEnabled && schedule.ActiveAction == null) return;
        string action = schedule.ActiveAction != null ? schedule.ActiveAction.GetName() : "none";
        schedule.DisableSchedule();
        if (schedule.ActiveAction != null)
        {
            schedule.ActiveAction.Interrupt();
            schedule.ActiveAction = null;
        }
        if (_native != null && _native.Movement != null && _native.Movement.IsMoving) _native.Movement.Stop();
        Mod.Log("Mr. Vance's schedule switched off (active action " + action + ").");
    }

    private static void SetShown(bool shown)
    {
        if (_native == null) return;
        if (_native.isVisible != shown) _native.SetVisible(shown, false);
        if (_lamp != null && _lamp.enabled != shown) _lamp.enabled = shown;
        foreach (var (fly, _, _, _) in Flies) if (fly != null && fly.gameObject.activeSelf != shown) fly.gameObject.SetActive(shown);
        if (_shown == shown) return;
        _shown = shown;
        foreach (var state in Colliders) if (state.Collider != null) state.Collider.enabled = shown && state.Enabled;
        Mod.Log("Mr. Vance " + (shown ? "shown in the cellar." : "hidden."));
    }

    // Kneeling at the wall; within four metres of this peer's player he stands, turns his head, then his body.
    private static void Posture()
    {
        var avatar = _native?.Avatar;
        var player = Il2CppScheduleOne.PlayerScripts.Player.Local;
        if (avatar == null || player == null || _npc == null) return;
        var eye = PlayerSingleton<Il2CppScheduleOne.PlayerScripts.PlayerCamera>.InstanceExists
            ? PlayerSingleton<Il2CppScheduleOne.PlayerScripts.PlayerCamera>.Instance.transform.position
            : player.transform.position + Vector3.up * 1.6f;
        var flat = eye - _npc.Position;
        bool near = Mathf.Abs(flat.y) < 3f && new Vector2(flat.x, flat.z).magnitude < StandDistance;
        // Asleep he kneels still, whoever comes near.
        bool stand = (near || _npc.Dialogue.IsDialogueInProgress) && !VanceStory.Asleep;
        if (stand != _standing)
        {
            _standing = stand;
            _standSince = Time.time;
            // His own model kneels and stands with its clips and hands over to the animator once he is up.
            MotelVanceModel.SetStanding(stand, eye);
            if (!stand) FaceWall("kneel");
            if (!MotelVanceModel.Active)
            {
                if (avatar.Animation != null) avatar.Animation.SetCrouched(!stand);
                else WarnOnce("anim", "Mr. Vance has no avatar animation; he cannot kneel.");
            }
        }
        else if (!stand && !MotelVanceModel.Active && avatar.Animation != null && Time.frameCount % 30 == 0) avatar.Animation.SetCrouched(true);
        if (stand && avatar.LookController != null)
            avatar.LookController.OverrideLookTarget(eye, 100, Time.time - _standSince > HeadFirst);
    }

    private static void BuildLamp()
    {
        if (_lamp != null || _native?.Avatar == null) return;
        var animator = _native.Avatar.GetComponentInChildren<Animator>(true);
        var head = animator != null ? animator.GetBoneTransform(HumanBodyBones.Head) : null;
        if (head == null)
        {
            Mod.Warn("Mr. Vance's head lamp skipped: no head bone.");
            return;
        }
        var root = _native.transform;
        var lamp = new GameObject("Based_VanceHeadLamp");
        lamp.transform.position = head.position + root.forward * .11f + root.up * .1f;
        lamp.transform.rotation = Quaternion.LookRotation(root.forward + Vector3.down * .25f);
        lamp.transform.SetParent(head, true);
        if (MotelVanceModel.HasLamp)
        {
            // His model wears the lamp; only the light is added.
            AddLampLight(lamp, head);
            return;
        }
        var housing = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        housing.name = "Housing";
        Object.Destroy(housing.GetComponent<Collider>());
        housing.transform.SetParent(lamp.transform, false);
        housing.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
        housing.transform.localScale = new Vector3(.05f, .015f, .05f);
        var lit = Shader.Find("Universal Render Pipeline/Lit");
        var unlit = Shader.Find("Universal Render Pipeline/Unlit");
        if (lit != null)
        {
            var dark = new Material(lit) { name = "Based_VanceLampHousing" };
            dark.SetColor("_BaseColor", new Color(.08f, .08f, .07f));
            housing.GetComponent<MeshRenderer>().sharedMaterial = dark;
        }
        if (unlit != null)
        {
            var glass = GameObject.CreatePrimitive(PrimitiveType.Quad);
            glass.name = "Glass";
            Object.Destroy(glass.GetComponent<Collider>());
            glass.transform.SetParent(lamp.transform, false);
            glass.transform.localPosition = new Vector3(0f, 0f, .016f);
            glass.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
            glass.transform.localScale = Vector3.one * .04f;
            var bright = new Material(unlit) { name = "Based_VanceLampGlass" };
            bright.SetColor("_BaseColor", new Color(1f, .86f, .45f) * 2f);
            glass.GetComponent<MeshRenderer>().sharedMaterial = bright;
        }
        AddLampLight(lamp, head);
    }

    private static void AddLampLight(GameObject lamp, Transform head)
    {
        _lamp = lamp.AddComponent<Light>();
        _lamp.type = LightType.Spot;
        _lamp.color = new Color(1f, .9f, .72f);
        _lamp.range = 2.5f;
        _lamp.spotAngle = 110f;
        // No hard core: the light fades from the middle to the cone's edge, so the patch on the wall 30 cm in front of him
        // is a soft dim pool without a rim.
        _lamp.innerSpotAngle = 1f;
        _lamp.intensity = _lampBase;
        // No shadows: the wall sits just past the shadow's near plane, and the depth steps drew dark rings round the patch.
        // The spot points at the wall in front of him, so there is nothing for it to shade.
        _lamp.shadows = LightShadows.None;
        Mod.Log("Mr. Vance's head lamp built on " + head.name + (MotelVanceModel.HasLamp ? " (the model's lamp)" : " (primitive lamp)") + ".");
    }

    // Small black flies circle his head and chest. Meshes, since the game's IL2CPP build has no particle systems.
    private static void BuildFlies()
    {
        if (Flies.Count > 0) return;
        var lit = Shader.Find("Universal Render Pipeline/Lit");
        if (lit == null)
        {
            Mod.Warn("Mr. Vance's flies skipped: the URP Lit shader is not loaded.");
            return;
        }
        var black = new Material(lit) { name = "Based_VanceFly" };
        black.SetColor("_BaseColor", new Color(.02f, .02f, .02f));
        var root = new GameObject("Based_VanceFlies");
        for (int i = 0; i < 9; i++)
        {
            // The corner's fly model when the bundle has it, else a squashed sphere.
            var model = SecretDAssets.Spawn("corner", "fly", root.transform, Vector3.zero, Quaternion.identity);
            if (model != null)
            {
                model.name = "Fly-" + i;
                foreach (var r in model.GetComponentsInChildren<Renderer>(true)) r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                Flies.Add((model.transform, i * 2.399f, .25f + (i % 3) * .1f, .9f + (i % 4) * .22f));
                continue;
            }
            var fly = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            fly.name = "Fly-" + i;
            Object.Destroy(fly.GetComponent<Collider>());
            fly.transform.SetParent(root.transform, false);
            fly.transform.localScale = new Vector3(.012f, .008f, .016f);
            var renderer = fly.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = black;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            Flies.Add((fly.transform, i * 2.399f, .25f + (i % 3) * .1f, .9f + (i % 4) * .22f));
        }
    }

    private static void Animate()
    {
        if (_npc == null) return;
        float t = Time.time;
        var centre = _npc.Position;
        foreach (var (fly, phase, radius, height) in Flies)
        {
            if (fly == null) continue;
            float a = t * (2.6f + phase % 1.3f) + phase;
            float wobble = Mathf.PerlinNoise(phase, t * 3f) - .5f;
            fly.position = centre + new Vector3(Mathf.Cos(a) * (radius + wobble * .12f), height + Mathf.Sin(a * 1.7f) * .12f + wobble * .1f, Mathf.Sin(a) * (radius - wobble * .1f));
            fly.rotation = Quaternion.LookRotation(new Vector3(-Mathf.Sin(a), 0f, Mathf.Cos(a)));
        }
        if (_lamp == null || t < _nextFlicker) return;
        // A cheap lamp: mostly steady, with short dips and stutters.
        bool dip = UnityEngine.Random.value < .12f;
        _lamp.intensity = dip ? _lampBase * UnityEngine.Random.Range(.05f, .35f) : _lampBase * UnityEngine.Random.Range(.85f, 1.05f);
        _nextFlicker = t + (dip ? UnityEngine.Random.Range(.04f, .12f) : UnityEngine.Random.Range(.15f, .6f));
    }

    // His talk follows the cellar's story step, read from the synced state as the talk starts.
    private static void RefreshDialogue()
    {
        if (_npc == null) return;
        try
        {
            int step = Mod.Engine.GetUpgrade(MotelDefinition.BaseId, MotelDefinition.CellarId).StoryStep;
            int key = TalkKey(step);
            string? tunnel = MotelTunnel.VanceLine();
            var mix = VanceQuest.MixOffer(refresh: true);
            if (key != _dialogueStep) Mod.Log("Mr. Vance's talk follows story step " + step + (tunnel != null ? " and his tunnel (" + tunnel + ")" : "") + (mix != VanceQuest.Mix.None ? " and the mix the player carries (" + mix + ")" : "") + ".");
            _dialogueStep = key;
            _npc.Dialogue.BuildAndRegisterContainer(Container, b =>
            {
                switch (step)
                {
                    case 0:
                        b.AddNode("ENTRY", Text.T(LineFound), c => c.Add(ChoiceWho, Text.T(ChoiceWhoText), "ROOM"));
                        b.AddNode("ROOM", Text.T(LineRoomOne), c => c.Add(ChoiceWant, Text.T(ChoiceWantText), "RENT"));
                        b.AddNode("RENT", Text.T(LineRent), c => c.Add(ChoicePay, Text.T(ChoicePayText), "DEAL"));
                        b.AddNode("DEAL", Text.T(LineDeal));
                        break;
                    case MotelDefinition.StoryTalked:
                        b.AddNode("ENTRY", Text.T(LineRent));
                        break;
                    case MotelDefinition.StoryPaid:
                        b.AddNode("ENTRY", Text.T(NextGeneral()), c => c.Add(ChoiceTold, Text.T(ChoiceToldText), "PAID"));
                        b.AddNode("PAID", Text.T(LinePaid));
                        break;
                    default:
                    {
                        // The quest's hangouts add to his talk: asleep he only snores, else the flyer, the tunnel and what is due
                        // come first, then his general lines; the gift, the letters and the trash bags are extra choices, and
                        // while the player carries a mix of his three wares he offers to look at it.
                        VanceHangouts.ClearPending();
                        bool asleep = VanceStory.Asleep;
                        var offers = VanceHangouts.Offers();
                        string entry = asleep
                            ? VanceHangouts.EntryLine() ?? NextGeneral()
                            : VanceQuest.FlyerLine() ?? tunnel ?? VanceHangouts.EntryLine() ?? NextGeneral();
                        bool showMix = mix != VanceQuest.Mix.None && !asleep;
                        b.AddNode("ENTRY", Text.T(entry), c =>
                        {
                            if (showMix) c.Add(ChoiceMix, Text.T(VanceQuest.ChoiceMixText), "MIX");
                            foreach (var offer in offers) c.Add(offer.Choice, Text.T(offer.Text), offer.Node);
                        });
                        if (showMix) b.AddNode("MIX", VanceHangouts.MixLine(mix));
                        foreach (var offer in offers) b.AddNode(offer.Node, offer.Reply);
                        break;
                    }
                }
            });
            if (!_npc.Dialogue.UseContainerOnInteract(Container)) Mod.Warn("Mr. Vance's talk could not bind to his interaction (story step " + step + ").");
        }
        catch (Exception error) { Mod.Error("Mr. Vance's talk could not be built: " + error); }
    }

    // His talk changes with the cellar's story and, once he was told, with his tunnel.
    private static int TalkKey(int step) => HashCode.Combine(step * 100 + MotelTunnel.TalkKey() + VanceQuest.TalkKey() * 100000, VanceHangouts.TalkKey());

    // A random general line; at night after the flyer the hidden quest adds the lines about shrooms from below.
    private static string NextGeneral()
    {
        var extra = VanceQuest.ExtraGeneral();
        int total = General.Length + extra.Length;
        int next = UnityEngine.Random.Range(0, total);
        if (next == _lastLine) next = (next + 1) % total;
        _lastLine = next;
        return next < General.Length ? General[next] : extra[next - General.Length];
    }

    private static void Advance(int step, string why)
    {
        var site = Mod.Sites.FirstOrDefault(s => s.Base.Id == MotelDefinition.BaseId);
        if (site == null)
        {
            Mod.Warn("Mr. Vance's story could not move to step " + step + ": the motel site is not registered.");
            return;
        }
        Secrets.AdvanceStory(site, MotelDefinition.CellarId, step);
        Mod.Log("Mr. Vance's story asked to move to step " + step + ": " + why + ".");
    }

    // Host, after a sleep: the morning after he was told, he opens his trade and texts the player.
    internal static void SleepEnded()
    {
        int step = Mod.Engine.GetUpgrade(MotelDefinition.BaseId, MotelDefinition.CellarId).StoryStep;
        if (step < MotelDefinition.StoryTold) return;
        if (_npc == null)
        {
            Mod.Warn("Mr. Vance could not open his trade this morning: he is not in this save yet.");
            return;
        }
        if (_npc.Relationship.IsUnlocked)
        {
            Mod.Log("Mr. Vance's trade is open already.");
            return;
        }
        UnlockSupplier("the morning after he was told");
    }

    /// <summary>Host: a text from Mr. Vance to every player; the game keeps it in his conversation.</summary>
    internal static void SendText(string line, string why)
    {
        if (_npc == null)
        {
            Mod.Warn("Mr. Vance could not text (" + why + "): he is not attached.");
            return;
        }
        _npc.SendTextMessage(Text.T(line), null, 1f, true);
        Mod.Log("Mr. Vance texted (" + why + "): " + line);
    }

    internal static void UnlockSupplier(string why)
    {
        if (_npc == null) throw new InvalidOperationException("Mr. Vance is not attached.");
        _npc.Supplier.Unlock();
        _npc.SendTextMessage(Text.T(LineSupplier), null, 1f, true);
        Mod.Log("Mr. Vance's trade opened (" + why + ") and he texted: " + LineSupplier);
    }

    internal static string Describe()
    {
        if (!_registered) return "Mr. Vance: not registered";
        if (_npc == null) return "Mr. Vance: not attached" + (_attachFailed ? " (attach failed)" : "");
        var state = Mod.Engine.GetUpgrade(MotelDefinition.BaseId, MotelDefinition.CellarId);
        return "Mr. Vance: at " + _npc.Position + ", shown=" + _shown + ", placed=" + _placed + ", standing=" + _standing
            + ", off wall " + WallOff().ToString("F0") + " deg"
            + ", story=" + state.StoryStep + ", supplier=" + _npc.Supplier.IsSupplier + ", contact unlocked=" + _npc.Relationship.IsUnlocked
            + ", deliveries=" + _npc.Supplier.DeliveriesEnabled + ", lamp=" + (_lamp != null) + ", flies=" + Flies.Count
            + ", talking=" + _npc.Dialogue.IsDialogueInProgress + ", open ui=[" + OpenUi() + "]";
    }

    // What holds the player's camera (dialogue, menus): any entry blocks interaction.
    private static string OpenUi()
    {
        if (!PlayerSingleton<Il2CppScheduleOne.PlayerScripts.PlayerCamera>.InstanceExists) return "no camera";
        var names = new List<string>();
        foreach (var name in PlayerSingleton<Il2CppScheduleOne.PlayerScripts.PlayerCamera>.Instance.ActiveUIElements) names.Add(name);
        return string.Join(", ", names);
    }

    internal static void Reset()
    {
        _dialogueStep = -1;
        _npc = null;
        _native = null;
        _placed = false;
        _missedWarps = 0;
        _shown = false;
        _standing = false;
        _attachFailed = false;
        _hooked = false;
        _waresReported = false;
        _lamp = null;
        MotelVanceModel.Reset();
        Colliders.Clear();
        foreach (var (fly, _, _, _) in Flies) if (fly != null) Object.Destroy(fly.parent != null ? fly.parent.gameObject : fly.gameObject);
        Flies.Clear();
        Warned.Clear();
        _nextScan = 0;
    }

    private static void WarnOnce(string key, string message, bool info = false)
    {
        if (!Warned.Add(key)) return;
        if (info) Mod.Log(message);
        else Mod.Warn(message);
    }
}

public sealed class MotelVanceNpc : Personnel.PersonnelNpc { protected override string DefId => MotelVance.Id; }
