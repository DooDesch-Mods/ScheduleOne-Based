using Based.Core;
using Il2CppScheduleOne.DevUtilities;
using Il2CppScheduleOne.Interaction;
using Il2CppScheduleOne.PlayerScripts;
using UnityEngine;
using UnityEngine.Events;
using Object = UnityEngine.Object;
using Text = Based.UI.Text;

namespace Based.Content.MotelRoom;

// The Sewer King's garbage throne in the Sewer Office gets a sit interaction. The throne stays as it is, undecorated. Sober, the
// player sits (the camera lowers to the seat) and stands up again. Under the mix of Mr. Vance's three wares in the right order
// the camera lowers, "Not yet." shows on the screen, eyes flash on the walls and the player stands up.
internal static class VanceQuestThrone
{
    private const string BlockName = "Based_VanceThrone";
    private const string Path = "Sewer Office Contents Container/GarbageThrone_Built(Clone)";
    private const float Near = 80f, SoberSeconds = 3.2f, VigilSeconds = 3.6f;

    // The throne's footprint from the scene dump: x 53.87-55.07, y -9 to -6.8, z 71.12-72.98, against the east wall, facing west.
    private static readonly Vector3 Centre = new(54.47f, -8.3f, 72.05f);
    private static readonly Vector3 SeatEye = new(54.35f, -7.85f, 72.05f);

    private enum Phase { Idle, Lowering, Sitting, Standing }

    private static GameObject? _root;
    private static Phase _phase;
    private static float _since;
    private static bool _vigil, _flashed, _blocked, _foundScene;

    internal static bool Sitting => _phase != Phase.Idle;

    internal static void SlowTick(bool questActive)
    {
        bool built = _root != null;
        var player = Player.Local;
        bool near = player != null && Vector3.Distance(player.transform.position, Centre) < Near;
        if (near && !built) Build();
        else if (!near && built && !Sitting) Drop("the player is far away");
    }

    private static void Build()
    {
        try
        {
            var scene = GameObject.Find(Path);
            _foundScene = scene != null;
            _root = new GameObject("Based_VanceThroneSeat");
            _root.transform.position = Centre;
            int doorLayer = LayerMask.NameToLayer("Door");
            _root.layer = doorLayer >= 0 ? doorLayer : 0;
            var box = _root.AddComponent<BoxCollider>();
            box.isTrigger = true;
            box.size = new Vector3(1.3f, 1.5f, 1.7f);
            var talk = _root.AddComponent<InteractableObject>();
            talk.MaxInteractionRange = 3.2f;
            talk.SetMessage(Text.T("Sit on the throne"));
            talk.onHovered.AddListener((UnityAction)(() =>
            {
                bool free = !Sitting;
                talk.SetMessage(Text.T("Sit on the throne"));
                talk.SetInteractableState(free ? InteractableObject.EInteractableState.Default : InteractableObject.EInteractableState.Invalid);
            }));
            talk.onInteractStart.AddListener((UnityAction)(() =>
            {
                try { Sit("interaction"); }
                catch (Exception error) { Mod.Error("Vance quest: sitting on the throne failed: " + error); Stand("error"); }
            }));
            Mod.Log("Vance quest: the throne seat is built at " + Centre + " (" + (_foundScene ? "the throne object was found in the scene" : "the throne object was not found, the seat uses the dumped footprint") + ").");
        }
        catch (Exception error)
        {
            Mod.Error("Vance quest: the throne seat could not be built: " + error);
            if (_root != null) Object.Destroy(_root);
            _root = null;
        }
    }

    private static void Drop(string why)
    {
        if (_root != null) Object.Destroy(_root);
        _root = null;
        Mod.Log("Vance quest: the throne seat is removed (" + why + ").");
    }

    internal static void Sit(string how)
    {
        if (Sitting)
        {
            Mod.Log("Vance quest: sit on the throne ignored, the player sits already.");
            return;
        }
        if (!PlayerSingleton<PlayerCamera>.InstanceExists || !PlayerSingleton<PlayerMovement>.InstanceExists)
        {
            Mod.Warn("Vance quest: no sit on the throne, the player camera or movement is missing.");
            return;
        }
        var camera = PlayerSingleton<PlayerCamera>.Instance;
        if (camera.activeUIElements.Count > 0)
        {
            Mod.Log("Vance quest: no sit on the throne, a menu is open.");
            return;
        }
        _vigil = VanceQuest.UnderVigil();
        _flashed = false;
        PlayerSingleton<PlayerMovement>.Instance.CanMove = false;
        camera.AddActiveUIElement(BlockName);
        _blocked = true;
        camera.OverrideTransform(SeatEye, Quaternion.LookRotation(Vector3.left), .9f);
        _phase = Phase.Lowering;
        _since = Time.unscaledTime;
        Mod.Log("Vance quest: the player sits on the throne (" + how + "), " + (_vigil ? "under the mix: it will not take them yet" : "sober") + ".");
    }

    internal static void Tick()
    {
        if (_phase == Phase.Idle) return;
        float age = Time.unscaledTime - _since;
        switch (_phase)
        {
            case Phase.Lowering when age >= .9f:
                _phase = Phase.Sitting;
                _since = Time.unscaledTime;
                Mod.Log("Vance quest: seated on the throne.");
                break;
            case Phase.Sitting:
                if (_vigil && !_flashed && age >= .8f)
                {
                    _flashed = true;
                    VanceQuestUi.Flash(Text.T(VanceQuest.LineNotYet), 2f);
                    VanceQuestUi.ShowEyes(1f);
                    VanceQuestUi.Whisper();
                    Mod.Log("Vance quest: the throne answers \"" + VanceQuest.LineNotYet + "\" and the eyes open.");
                }
                if (age >= (_vigil ? VigilSeconds : SoberSeconds)) Stand("time");
                break;
            case Phase.Standing when age >= .7f:
                Release();
                break;
        }
    }

    private static void Stand(string why)
    {
        if (_phase == Phase.Idle) return;
        if (_phase != Phase.Standing && PlayerSingleton<PlayerCamera>.InstanceExists) PlayerSingleton<PlayerCamera>.Instance.StopTransformOverride(.6f);
        _phase = Phase.Standing;
        _since = Time.unscaledTime;
        Mod.Log("Vance quest: the player stands up from the throne (" + why + ").");
    }

    private static void Release()
    {
        _phase = Phase.Idle;
        if (_blocked)
        {
            _blocked = false;
            if (PlayerSingleton<PlayerMovement>.InstanceExists) PlayerSingleton<PlayerMovement>.Instance.CanMove = true;
            else Mod.Warn("Vance quest: the player's movement could not be given back, it is gone.");
            if (PlayerSingleton<PlayerCamera>.InstanceExists) PlayerSingleton<PlayerCamera>.Instance.RemoveActiveUIElement(BlockName);
        }
        Mod.Log("Vance quest: the player is free again.");
    }

    internal static void Reset()
    {
        if (_phase != Phase.Idle)
        {
            Mod.Warn("Vance quest: the scene changed while the player sat on the throne; the seat is dropped.");
            Release();
        }
        _root = null;
        _vigil = _flashed = false;
    }

    internal static string Describe() =>
        "throne: seat " + (_root != null ? "built" : "not built") + ", scene object " + (_foundScene ? "found" : "not found") + ", phase " + _phase + (_vigil ? ", under the mix" : "");

#if DEBUG
    internal static string Debug(List<string> args)
    {
        string sub = args.Count > 2 ? args[2].ToLowerInvariant() : "status";
        if (sub == "status") return Describe();
        if (sub != "sit") throw new ArgumentException("quest throne <status|sit>");
        Sit("console");
        return "quest throne: " + Describe();
    }
#endif
}
