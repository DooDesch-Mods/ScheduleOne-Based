using Based.Core;
using Based.Runtime;
using Based.UI;
using Il2CppScheduleOne;
using Il2CppScheduleOne.DevUtilities;
using Il2CppScheduleOne.PlayerScripts;
using Il2CppScheduleOne.UI;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Based.Content.MotelRoom;

// Mr. Vance's ten long toenails and the cutting of them by hand. The nails hang on his toe bones until the favour is done.
// Cutting works like harvesting a plant: the camera goes in front of his toes, the mouse is free, scissors show over a nail
// and a click cuts it. The two big toes hold on for three clicks. Escape or the right button stops; nails that are off stay
// off for this session, and the favour counts once all ten are off.
internal static class VanceNails
{
    internal const string Instruction = "Click a nail to cut it ({0}/10)";
    private const int Count = 10, BigHits = 3;
    private const float StubShare = .2f, GrabShare = .03f, Fov = 46f, SettleSeconds = .6f, LastLook = 3.4f;

    // The model's toes, big toe first (Art/SecretD/vance/build_vance.py): offset from the foot's middle, radius, tip.
    private static readonly float[] ToeSide = { -.0215f, -.0105f, 0f, .0095f, .0175f };
    private static readonly float[] ToeRadius = { .0095f, .0072f, .0065f, .0058f, .005f };
    private static readonly float[] ToeTip = { .152f, .143f, .136f, .128f, .117f };
    private static readonly float[] Length = { .056f, .04f, .042f, .034f, .031f };
    private const float FootMiddle = .1215f, ToeBoneSide = .1235f, ToeBoneAhead = .0855f;

    private sealed class Nail
    {
        public Transform Root = null!, Long = null!;
        public MeshRenderer Shell = null!, Stub = null!;
        public Vector3 Base, Middle, Tip;
        public Quaternion Rest;
        public bool Left, Big, Off;
        public int Hits;
    }

    private static readonly List<Nail> Nails = new();
    private static readonly List<Object> Assets = new();
    private static Material? _plain, _lit;
    private static bool _cutting, _failed, _shown = true;
    private static float _readyAt, _nextAim, _doneAt;
    private static Vector3 _towards, _aimed;
    private static string _lastLine = "";
    private static Nail? _hover;
    private static GameObject? _lamp;
    private static Vector2? _testPointer;

    internal static bool Ready => Nails.Count == Count && Nails[0].Root != null;
    private static int Off => Nails.Count(n => n.Off);

    /// <summary>The middle of his toes, wherever he stands and however he is turned; null without his own model.</summary>
    internal static Vector3? Toes => Ready ? (Nails[2].Root.position + Nails[7].Root.position) * .5f : null;

    internal static void Tick()
    {
        bool done = VanceStory.Has(VanceStory.Milestone.Nails);
        if (Nails.Count > 0 && Nails[0].Root == null) Drop("his model is gone");
        if (Nails.Count == 0)
        {
            if (!done && !_failed && MotelVanceModel.Active) Grow();
            return;
        }
        if (done && !_cutting && Off < Count)
        {
            Drop("they are cut already");
            return;
        }
        if (_shown != MotelVanceModel.Shown)
        {
            _shown = MotelVanceModel.Shown;
            foreach (var nail in Nails)
            {
                nail.Stub.enabled = _shown;
                if (!nail.Off) nail.Shell.enabled = _shown;
            }
        }
        if (_cutting) Cut();
    }

    // ---- the cutting ------------------------------------------------------------------------------------------------

    /// <summary>Puts the player in front of his toes with a free mouse; false, with the reason logged, when that is not possible.</summary>
    internal static bool Begin(string firstLine, string lastLine, Action onDone)
    {
        if (_cutting || !Ready || Player.Local == null)
        {
            Mod.Warn("Vance nails: the cutting does not start (" + (_cutting ? "it runs already" : !Ready ? "there are no nails on him" : "no player") + ").");
            return false;
        }
        var toes = Toes!.Value;
        var towards = Player.Local.transform.position - toes;
        towards.y = 0f;
        _towards = towards.sqrMagnitude > .01f ? towards.normalized : Vector3.back;
        _aimed = toes;
        var beats = new List<VanceScene.Beat> { new(.8f, () => VanceScene.Subtitle(firstLine, 3.2f)) };
        if (!VanceScene.Begin("nails", Eye(toes), Look(toes), SettleSeconds, beats, float.MaxValue, why =>
            {
                bool all = Off >= Count;
                Release();
                if (all) onDone();
                else Mod.Log("Vance nails: stopped (" + why + ") with " + Off + " of " + Count + " off; the rest can be cut later.");
            })) return false;
        _cutting = true;
        _doneAt = 0f;
        _readyAt = Time.unscaledTime + SettleSeconds;
        _nextAim = _readyAt;
        _lastLine = lastLine;
        PlayerSingleton<PlayerCamera>.Instance.OverrideFOV(Fov, SettleSeconds);
        MouseController.FreeMouse();
        Hands(false);
        _lamp = new GameObject("Based_VanceNailLight");
        var light = _lamp.AddComponent<Light>();
        light.type = LightType.Point;
        light.color = new Color(1f, .86f, .62f);
        light.range = 1.6f;
        light.intensity = .9f;
        _lamp.transform.position = toes + _towards * .3f + Vector3.up * .5f;
        ShowCount();
        Mod.Log("Vance nails: the cutting starts at " + toes + " with " + Off + " of " + Count + " off.");
        return true;
    }

    private static Vector3 Eye(Vector3 toes) => toes + _towards * .3f + Vector3.up * .34f;
    private static Vector3 Look(Vector3 toes) => toes + _towards * .02f + Vector3.up * .015f;

    private static void Cut()
    {
        if (!VanceScene.Active)
        {
            Mod.Warn("Vance nails: the scene ended without a word; the mouse goes back.");
            Release();
            return;
        }
        float now = Time.unscaledTime;
        if (_doneAt > 0f)
        {
            if (now >= _doneAt) VanceScene.End("all ten are off");
            return;
        }
        if (now < _readyAt) return;
        if (Input.GetMouseButtonDown(1))
        {
            VanceScene.End("right button");
            return;
        }
        if (now >= _nextAim)
        {
            // He turns to whoever looks at him, and his feet go along.
            _nextAim = now + .35f;
            var toes = Toes!.Value;
            if ((toes - _aimed).sqrMagnitude > .0004f)
            {
                _aimed = toes;
                VanceScene.Aim(Eye(toes), Look(toes), .3f);
            }
        }
        Vector3 mouse = GameInput.GetPointerPosition();
        var pointer = _testPointer ?? new Vector2(mouse.x, mouse.y);
        bool click = _testPointer != null || GameInput.GetButtonDown(GameInput.ButtonCode.PrimaryClick);
        _testPointer = null;
        var under = Under(pointer);
        if (!ReferenceEquals(under, _hover)) Hover(under);
        if (!click) return;
        if (under == null)
        {
            Mod.Log("Vance nails: a click beside the nails.");
            return;
        }
        Snip(under);
    }

    // The nail closest to the pointer on the screen, within a thumb's width.
    private static Nail? Under(Vector2 pointer)
    {
        var camera = PlayerSingleton<PlayerCamera>.Instance.Camera;
        Nail? best = null;
        float nearest = Screen.height * GrabShare;
        foreach (var nail in Nails)
        {
            if (nail.Off) continue;
            var a = camera.WorldToScreenPoint(nail.Root.TransformPoint(nail.Base));
            var b = camera.WorldToScreenPoint(nail.Root.TransformPoint(nail.Middle));
            var c = camera.WorldToScreenPoint(nail.Root.TransformPoint(nail.Tip));
            if (a.z <= 0f || b.z <= 0f || c.z <= 0f) continue;
            float d = Mathf.Min(ToLine(pointer, a, b), ToLine(pointer, b, c));
            if (d >= nearest) continue;
            nearest = d;
            best = nail;
        }
        return best;
    }

    private static float ToLine(Vector2 p, Vector2 a, Vector2 b)
    {
        var along = b - a;
        float t = along.sqrMagnitude < .001f ? 0f : Mathf.Clamp01(Vector2.Dot(p - a, along) / along.sqrMagnitude);
        return (a + along * t - p).magnitude;
    }

    private static void Hover(Nail? nail)
    {
        if (_hover != null && _hover.Shell != null) _hover.Shell.sharedMaterial = _plain;
        _hover = nail;
        if (nail != null) nail.Shell.sharedMaterial = _lit;
        if (!Singleton<CursorManager>.InstanceExists) return;
        Singleton<CursorManager>.Instance.SetCursorAppearance(nail != null ? CursorManager.ECursorType.Scissors : CursorManager.ECursorType.Default);
    }

    private static void Snip(Nail nail)
    {
        int number = Nails.IndexOf(nail);
        var at = nail.Root.TransformPoint(nail.Base);
        nail.Hits++;
        VanceSounds.Play(VanceSounds.Kind.Crack, nail.Big ? .95f : .8f);
        if (nail.Big && nail.Hits < BigHits)
        {
            // Torn in: the nail stands up from its bed and hangs on.
            nail.Root.localRotation = nail.Rest * Quaternion.Euler(-13f * nail.Hits, (nail.Left ? -5f : 5f) * nail.Hits, 0f);
            MotelVanceModel.JerkFoot(nail.Left, 9f + 5f * nail.Hits);
            VanceJuiceMoments.NailTear(at, _towards, nail.Hits);
            Mod.Log("Vance nails: nail " + number + " tears, " + nail.Hits + " of " + BigHits + ".");
            return;
        }
        Hover(null);
        nail.Off = true;
        nail.Root.localRotation = nail.Rest;
        int off = Off;
        bool last = off >= Count;
        if (nail.Big) MotelVanceModel.JerkFoot(nail.Left, 24f);
        nail.Long.SetParent(null, true);
        var side = Vector3.Cross(Vector3.up, _towards) * UnityEngine.Random.Range(-.7f, .7f);
        VanceJuice.Throw(nail.Long, Vector3.up * UnityEngine.Random.Range(1.5f, 2.1f) + _towards * UnityEngine.Random.Range(.1f, .6f) + side, MotelCellar.CellarFloor, 9f, .6f,
            VanceJuiceMoments.Pings);
        VanceJuiceMoments.NailCut(at, _towards, nail.Big || last);
        ShowCount();
        Mod.Log("Vance nails: nail " + number + " is off, " + off + " of " + Count + ".");
        if (!last) return;
        _doneAt = Time.unscaledTime + LastLook + .6f;
        VanceJuice.After(.6f, "the last nail", () => VanceScene.Subtitle(_lastLine, LastLook - .2f));
    }

    private static void ShowCount()
    {
        if (Singleton<HUD>.InstanceExists) Singleton<HUD>.Instance.ShowTopScreenText(string.Format(Text.T(Instruction), Off));
    }

    // The hotbar and what the player holds are away while the mouse cuts, as in the game's own tasks.
    private static void Hands(bool on)
    {
        if (!PlayerSingleton<PlayerInventory>.InstanceExists)
        {
            Mod.Warn("Vance nails: no player inventory to switch " + (on ? "on" : "off") + ".");
            return;
        }
        PlayerSingleton<PlayerInventory>.Instance.SetEquippingEnabled(on);
        PlayerSingleton<PlayerInventory>.Instance.SetInventoryEnabled(on);
    }

    private static void Release()
    {
        if (!_cutting) return;
        Hover(null);
        _cutting = false;
        if (Singleton<HUD>.InstanceExists) Singleton<HUD>.Instance.HideTopScreenText();
        if (_lamp != null) Object.Destroy(_lamp);
        _lamp = null;
        MouseController.LockMouse();
        if (PlayerSingleton<PlayerCamera>.InstanceExists) PlayerSingleton<PlayerCamera>.Instance.StopFOVOverride(.5f);
        Hands(true);
        Mod.Log("Vance nails: the mouse, the view and the hands are back.");
    }

    // ---- the nails --------------------------------------------------------------------------------------------------

    private static void Grow()
    {
        try
        {
            Materials();
            _shown = true;
            for (int i = 0; i < Count; i++)
            {
                bool left = i < 5;
                if (!MotelVanceModel.Toe(left, out var bone, out var home))
                {
                    Mod.Warn("Vance nails: his " + (left ? "left" : "right") + " toe bone is missing; he keeps his painted nails and the favour is done without cutting.");
                    _failed = true;
                    Drop("a bone is missing");
                    return;
                }
                Nails.Add(Make(i, left, bone!, home));
            }
            Mod.Log("Vance nails: ten long nails on his toes at " + Toes + ".");
        }
        catch (Exception error)
        {
            _failed = true;
            Mod.Error("Vance nails: they could not be built: " + error);
            Drop("they are broken");
        }
    }

    private static Nail Make(int index, bool left, Transform bone, Matrix4x4 home)
    {
        int toe = index % 5;
        bool big = toe == 0;
        var rng = new System.Random(1994 + index * 7);
        float Jitter(float amount) => ((float)rng.NextDouble() * 2f - 1f) * amount;
        float radius = ToeRadius[toe], width = radius * (big ? 1.75f : 1.6f), length = Length[toe] * (1f + Jitter(.14f));
        // From the bone at rest: to the foot's outer side, up onto the toe, and ahead to its tip.
        Vector3 at = home.GetColumn(3);
        float outer = Mathf.Sign(at.x);
        at += new Vector3(outer * (FootMiddle + ToeSide[toe] - ToeBoneSide), radius * 1.52f, ToeTip[toe] - .009f - ToeBoneAhead);

        var root = new GameObject("Based_VanceNail_" + index);
        root.transform.SetParent(bone, false);
        root.transform.localPosition = home.inverse.MultiplyPoint3x4(at);
        var rest = Quaternion.Inverse(home.rotation) * Quaternion.Euler(-12f, outer * (toe * 3.5f - 3f) + Jitter(4f), 0f);
        root.transform.localRotation = rest;
        var scale = home.lossyScale;
        root.transform.localScale = new Vector3(1f / Mathf.Max(1e-5f, scale.x), 1f / Mathf.Max(1e-5f, scale.y), 1f / Mathf.Max(1e-5f, scale.z));
        root.layer = bone.gameObject.layer;

        var shape = new Shape(length, width, big ? .0024f : .0016f, (big ? 52f : 46f) + Jitter(8f), Jitter(.3f), rng.Next());
        var stub = Part(root.transform, "Stub", shape.Build(0f, StubShare, Vector3.zero, ragged: false));
        var centre = shape.At(.55f, 0f);
        var shell = Part(root.transform, "Nail", shape.Build(StubShare, 1f, centre, ragged: true));
        shell.transform.localPosition = centre;
        return new Nail
        {
            Root = root.transform, Long = shell.transform, Shell = shell, Stub = stub, Rest = rest, Left = left, Big = big,
            Base = shape.At(StubShare, 0f), Middle = centre, Tip = shape.At(1f, 0f)
        };
    }

    private static MeshRenderer Part(Transform parent, string name, Mesh mesh)
    {
        Assets.Add(mesh);
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.layer = parent.gameObject.layer;
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var renderer = go.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = _plain;
        return renderer;
    }

    // A nail as a curved plate: it grows forward from the toe, bends down like a claw and drifts to one side.
    private sealed class Shape
    {
        private const int Across = 6;
        private readonly float _length, _width, _thick, _bend, _drift;
        private readonly float[] _tip = new float[Across + 1];

        internal Shape(float length, float width, float thick, float bendDegrees, float drift, int seed)
        {
            (_length, _width, _thick, _bend, _drift) = (length, width, thick, bendDegrees * Mathf.Deg2Rad, drift);
            var rng = new System.Random(seed);
            for (int j = 0; j <= Across; j++) _tip[j] = (float)rng.NextDouble() * .09f;
        }

        // A point of the plate: u along it, v across it from -1 to 1, some way below its upper face.
        internal Vector3 At(float u, float v, float below = 0f)
        {
            float a = u * _bend, r = _length / _bend, half = _width * .5f * (1f - .22f * u);
            var up = new Vector3(0f, Mathf.Cos(a), Mathf.Sin(a));
            var spine = new Vector3(_drift * _length * u * u, -r * (1f - Mathf.Cos(a)), r * Mathf.Sin(a));
            return spine + new Vector3(v * half, 0f, 0f) - up * (v * v * half * .55f + below);
        }

        internal Mesh Build(float from, float to, Vector3 pivot, bool ragged)
        {
            int along = Mathf.Max(2, Mathf.RoundToInt((to - from) * 12f));
            var points = new List<Vector3>();
            var maps = new List<Vector2>();
            var tris = new List<int>();
            int Add(int i, int j, bool under)
            {
                float u = Mathf.Lerp(from, to - (ragged ? _tip[j] : 0f), i / (float)along), v = j / (float)Across * 2f - 1f;
                points.Add(At(u, v, under ? _thick * (1f - v * v * .6f) : 0f) - pivot);
                maps.Add(new Vector2(j / (float)Across, under ? u * .5f + .5f : u));
                return points.Count - 1;
            }
            void Quad(int a, int b, int c, int d) => tris.AddRange(new[] { a, b, c, c, b, d });
            foreach (bool under in new[] { false, true })
            {
                int first = points.Count;
                for (int i = 0; i <= along; i++)
                for (int j = 0; j <= Across; j++)
                    Add(i, j, under);
                int Id(int i, int j) => first + i * (Across + 1) + j;
                for (int i = 0; i < along; i++)
                for (int j = 0; j < Across; j++)
                    if (!under) Quad(Id(i, j), Id(i + 1, j), Id(i, j + 1), Id(i + 1, j + 1));
                    else Quad(Id(i, j), Id(i, j + 1), Id(i + 1, j), Id(i + 1, j + 1));
            }
            for (int i = 0; i < along; i++)
            {
                Quad(Add(i, 0, false), Add(i, 0, true), Add(i + 1, 0, false), Add(i + 1, 0, true));
                Quad(Add(i, Across, false), Add(i + 1, Across, false), Add(i, Across, true), Add(i + 1, Across, true));
            }
            for (int j = 0; j < Across; j++)
            {
                Quad(Add(along, j, false), Add(along, j, true), Add(along, j + 1, false), Add(along, j + 1, true));
                Quad(Add(0, j, false), Add(0, j + 1, false), Add(0, j, true), Add(0, j + 1, true));
            }
            var mesh = new Mesh { name = "Based_VanceNail" };
            mesh.vertices = points.ToArray();
            mesh.uv = maps.ToArray();
            mesh.triangles = tris.ToArray();
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }
    }

    // Old horn: pale at the bed, yellow, then brown towards the tip, with ridges along it and dirt in them.
    private static void Materials()
    {
        if (_plain != null && _lit != null) return;
        const int W = 48, H = 128;
        var px = new Color32[W * H];
        var rng = new System.Random(1994);
        var ridge = new float[W];
        for (int x = 0; x < W; x++) ridge[x] = .82f + (float)rng.NextDouble() * .2f;
        Color bed = new(.72f, .5f, .38f), horn = new(.8f, .68f, .33f), old = new(.42f, .29f, .12f);
        for (int y = 0; y < H; y++)
        for (int x = 0; x < W; x++)
        {
            float u = y / (float)(H - 1), edge = Mathf.Abs(x / (float)(W - 1) * 2f - 1f);
            var colour = u < .22f ? Color.Lerp(bed, horn, u / .22f) : Color.Lerp(horn, old, Mathf.Pow((u - .22f) / .78f, 1.5f));
            float shade = ridge[x] * (1f - .3f * edge * edge) * (.86f + .28f * Mathf.PerlinNoise(x * .35f, y * .05f));
            if (Mathf.PerlinNoise(x * .22f + 9f, y * .11f) > .72f) shade *= .6f;
            px[y * W + x] = new Color(colour.r * shade, colour.g * shade, colour.b * shade, 1f);
        }
        var map = new Texture2D(W, H, TextureFormat.RGBA32, true) { name = "Based_VanceNail", wrapMode = TextureWrapMode.Clamp };
        map.SetPixels32(px);
        map.Apply(true, false);
        Assets.Add(map);
        var shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null) throw new InvalidOperationException("the URP Lit shader is not loaded");
        Material New(string name, Color colour)
        {
            var material = new Material(shader) { name = name };
            material.SetColor("_BaseColor", colour);
            material.SetTexture("_BaseMap", map);
            material.SetFloat("_Smoothness", .42f);
            Assets.Add(material);
            return material;
        }
        _plain = New("Based_VanceNail", Color.white);
        _lit = New("Based_VanceNailHover", new Color(1.9f, 1.8f, 1.5f));
    }

    private static void Drop(string why)
    {
        if (_cutting && VanceScene.Active) VanceScene.End("the nails are gone");
        Release();
        if (Nails.Count > 0) Mod.Log("Vance nails: removed (" + why + ").");
        foreach (var nail in Nails)
            if (nail.Root != null) Object.Destroy(nail.Root.gameObject);
        Nails.Clear();
        _hover = null;
    }

    internal static void Reset()
    {
        Release();
        Drop("reset");
        foreach (var asset in Assets) if (asset != null) Object.Destroy(asset);
        Assets.Clear();
        _plain = _lit = null;
        _failed = false;
        _testPointer = null;
    }

    internal static string Describe() => "nails: " + (Ready ? Off + " of " + Count + " off, toes at " + Toes : _failed ? "failed" : "none") + (_cutting ? ", cutting" : "")
        + ", mouse " + (MouseController.IsMouseVisible ? "free" : "locked") + ".";

#if DEBUG
    /// <summary>Clicks where nail <paramref name="index"/> stands on the screen, through the same picking the mouse uses; -1 clicks beside them.</summary>
    internal static string DebugClick(int index)
    {
        if (!_cutting) return "no cutting runs";
        if (index < 0)
        {
            _testPointer = new Vector2(4f, 4f);
            return "clicks beside the nails";
        }
        if (index >= Nails.Count) return "nail " + index + " does not exist";
        var nail = Nails[index];
        var at = PlayerSingleton<PlayerCamera>.Instance.Camera.WorldToScreenPoint(nail.Root.TransformPoint(nail.Middle));
        _testPointer = new Vector2(at.x, at.y);
        return "clicks nail " + index + " at " + at.x.ToString("0") + ", " + at.y.ToString("0") + " of " + Screen.width + " x " + Screen.height + (nail.Off ? " (off already)" : "");
    }
#endif
}
