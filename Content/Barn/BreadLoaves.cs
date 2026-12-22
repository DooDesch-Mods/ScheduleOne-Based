using Based.Content.MotelRoom;
using Il2CppScheduleOne;
using Il2CppScheduleOne.DevUtilities;
using Il2CppScheduleOne.ObjectScripts;
using Il2CppScheduleOne.PlayerScripts;
using Il2CppScheduleOne.PlayerTasks;
using Il2CppScheduleOne.Variables;
using S1API.Building;
using UnityEngine;
using Object = UnityEngine.Object;
using Text = Based.UI.Text;

namespace Based.Content.Barn;

// Real loaves on the lab oven's tray. While black rye bakes, one loaf for each ear lies there and rises instead of the game's
// slab, for every peer. Taking them out is the player's work with a bread knife: a cross into every loaf, instead of the
// hammer. The game's own task keeps running underneath; only its hammer is put away and its last step is done here.
internal static class BreadLoaves
{
    private const float LoafAcross = .172f, LoafHigh = .068f, Ready = 1.05f, OpenTime = .10f;
    private const float OutAfter = .55f, AwayAfter = .95f;
    private static readonly int[] Scale = { 0, 2, 4, 7, 9, 12, 14, 16, 19, 21 };

    private sealed class Loaf
    {
        internal Transform T = null!;
        internal readonly Transform?[] Cuts = new Transform?[2];
        internal readonly bool[] Cut = new bool[2];
        internal readonly float[] Open = new float[2];
        internal Vector3 Home;
        internal Vector2 Moved;
        internal float Hop, HopSpeed, Squash, Yaw;
        internal bool Done => Cut[0] && Cut[1];
    }

    private sealed class Batch
    {
        internal LabOven Oven = null!;
        internal Transform Root = null!;
        internal readonly List<Loaf> Loaves = new();
        internal float Size;
    }

    private static readonly List<LabOven> Ovens = new();
    private static readonly List<Batch> Batches = new();
    private static bool _listening;
    private static float _next;

    // The work with the knife.
    private static FinalizeLabOven? _task;
    private static Batch? _work;
    private static Transform? _knife;
    private static Light? _glow;
    private static float _from, _doneAt, _nextAuto;
    private static bool _out, _away, _sliding;
    private static Vector3? _last;
    private static int _crosses;

    /// <summary>Debug: a script's hand cuts by itself.</summary>
    internal static bool Auto;

    internal static void Listen()
    {
        if (_listening) return;
        _listening = true;
        BuildEvents.OnBuildableItemInitialized += built =>
        {
            var oven = built.GameObject != null ? built.GameObject.GetComponent<LabOven>() : null;
            if (oven != null && !oven.isGhost) Ovens.Add(oven);
        };
    }

    // -------------------------------------------------------------------------------------------------------------------
    // The loaves in the oven
    // -------------------------------------------------------------------------------------------------------------------

    internal static void Tick()
    {
        if (Time.unscaledTime >= _next)
        {
            _next = Time.unscaledTime + .25f;
            Look();
        }
        Work();
    }

    private static void Look()
    {
        for (int i = Ovens.Count - 1; i >= 0; i--)
        {
            var oven = Ovens[i];
            if (oven == null) { Ovens.RemoveAt(i); continue; }
            var baking = oven.CurrentOperation;
            bool ours = baking != null && baking.IngredientID == BlackRye.EarId;
            var batch = Batches.FirstOrDefault(b => b.Oven == oven);
            if (!ours)
            {
                if (batch != null && batch != _work) Remove(batch);
                continue;
            }
            if (batch == null && (batch = Lay(oven, Mathf.Clamp(baking!.IngredientQuantity, 1, 10))) == null) continue;
            if (batch == _work) continue;
            float share = Mathf.Clamp01(baking!.CookProgress / (float)Mathf.Max(1, baking.GetCookDuration()));
            // Dough lies flat and narrow at first; it has its full height after two thirds of the time.
            float rise = Mathf.SmoothStep(0f, 1f, share * 1.5f);
            foreach (var loaf in batch.Loaves)
                loaf.T.localScale = new Vector3(Mathf.Lerp(.80f, 1f, rise), Mathf.Lerp(.42f, 1f, rise), Mathf.Lerp(.80f, 1f, rise)) * batch.Size;
        }
        Batches.RemoveAll(b => b.Oven == null || b.Root == null);
    }

    private static Batch? Lay(LabOven oven, int count)
    {
        var bed = oven.CookedLiquidCollider;
        if (bed == null || oven.SquareTray == null || BreadModels.Node("loaf-raw") == null)
        {
            VanceStory.WarnOnce("bread-loaves", "Daily Bread: no loaves on the tray (" + (bed == null ? "the oven has no slab" : oven.SquareTray == null ? "the oven has no tray" : "no model") + "); the game's slab and hammer stay.");
            return null;
        }
        // The slab's box tells where the tray's bed is, whatever the parts above it are scaled to.
        // Its own axes are turned against the oven, so height, width and depth are read from how they lie in the room.
        var frame = bed.transform;
        var sides = new[] { frame.TransformVector(Vector3.right * bed.size.x), frame.TransformVector(Vector3.up * bed.size.y), frame.TransformVector(Vector3.forward * bed.size.z) };
        var up = sides.OrderByDescending(s => Mathf.Abs(Vector3.Dot(s.normalized, oven.transform.up))).First();
        var flat = sides.Where(s => s != up).OrderByDescending(s => s.magnitude).ToArray();
        float high = up.magnitude, wide = flat[0].magnitude, deep = flat[1].magnitude;
        if (Vector3.Dot(up, oven.transform.up) < 0f) up = -up;
        var root = new GameObject("Based_Loaves") { layer = oven.CookedLiquidMesh.gameObject.layer }.transform;
        root.position = frame.TransformPoint(bed.center) - up * .5f;
        // Right along the longer side.
        root.rotation = Quaternion.LookRotation(Vector3.Cross(flat[0], up), up);
        root.SetParent(oven.SquareTray, true);
        int rows = count > 3 ? 2 : 1, columns = Mathf.CeilToInt(count / (float)rows);
        float cell = Mathf.Min(wide / columns, deep / rows);
        var batch = new Batch { Oven = oven, Root = root, Size = Mathf.Min(.62f, cell * .96f / LoafAcross) };
        var rng = new System.Random(oven.GetInstanceID());
        for (int i = 0; i < count; i++)
        {
            int row = i / columns, inRow = row == rows - 1 ? count - row * columns : columns;
            var loaf = new Loaf
            {
                Home = new Vector3((i % columns - (inRow - 1) * .5f) * wide / columns, 0f, (row - (rows - 1) * .5f) * deep / rows),
                Yaw = ((float)rng.NextDouble() - .5f) * 16f,
                T = new GameObject("Loaf") { layer = root.gameObject.layer }.transform
            };
            loaf.T.SetParent(root, false);
            loaf.T.localPosition = loaf.Home;
            loaf.T.localRotation = Quaternion.Euler(0f, loaf.Yaw, 0f);
            loaf.T.localScale = Vector3.one * batch.Size;
            BreadModels.Put("loaf-raw", loaf.T, Vector3.zero, Quaternion.identity, 1f);
            for (int a = 0; a < 2; a++)
            {
                loaf.Cuts[a] = BreadModels.Put("cut-" + a, loaf.T, Vector3.zero, Quaternion.identity, 1f)?.transform;
                loaf.Cuts[a]?.gameObject.SetActive(false);
            }
            batch.Loaves.Add(loaf);
        }
        Slab(oven, false);
        Batches.Add(batch);
        Mod.Log("Daily Bread: " + count + " loaves lie in the oven at " + oven.transform.position.ToString("F2") + ", bed " + wide.ToString("0.00") + " x " + deep.ToString("0.00") + " x " + high.ToString("0.000") + " m, size " + batch.Size.ToString("0.00") + ".");
        return batch;
    }

    private static void Slab(LabOven oven, bool drawn)
    {
        if (oven.LiquidMesh != null) oven.LiquidMesh.enabled = drawn;
        if (oven.CookedLiquidMesh != null) oven.CookedLiquidMesh.enabled = drawn;
    }

    private static void Remove(Batch batch)
    {
        if (batch.Root != null) Object.Destroy(batch.Root.gameObject);
        if (batch.Oven != null) Slab(batch.Oven, true);
        Batches.Remove(batch);
    }

    // -------------------------------------------------------------------------------------------------------------------
    // The knife
    // -------------------------------------------------------------------------------------------------------------------

    private static void Work()
    {
        var current = Singleton<TaskManager>.InstanceExists ? Singleton<TaskManager>.Instance.CurrentTask : null;
        if (_task != null && (current == null || current.Pointer != _task.Pointer)) Stop();
        if (current == null) return;
        if (_task == null)
        {
            var finishing = current.TryCast<FinalizeLabOven>();
            var batch = finishing != null ? Batches.FirstOrDefault(b => b.Oven == finishing.Oven) : null;
            if (batch == null) return;
            Start(finishing!, batch);
        }
        var work = _work!;
        if (work.Root == null) { Stop(); return; }
        float age = Time.unscaledTime - _from, dt = Mathf.Min(Time.unscaledDeltaTime, .05f);
        if (age > Ready && !_sliding)
        {
            _sliding = true;
            VanceJuice.Burst(VanceJuice.Dirt.Steam, work.Root.position + Vector3.up * .06f, .9f, 3f);
            VanceJuice.Sound(work.Root.position, .5f, "Metal light ding");
        }
        _task!.CurrentInstruction = age < Ready || _out ? "" : Text.T("Hold and cut a cross into every loaf ({0}/{1})", _crosses, work.Loaves.Count);
        if (age > Ready && !_out) Hand(work, dt);
        Move(work, dt);
        if (_glow != null) _glow.intensity = Mathf.MoveTowards(_glow.intensity, 0f, dt * 7f);
        if (_crosses < work.Loaves.Count) return;
        float since = Time.unscaledTime - _doneAt;
        if (since > OutAfter && !_out) TakeOut(work);
        if (since > AwayAfter && _out) Away(work, since - AwayAfter);
    }

    private static void Start(FinalizeLabOven task, Batch batch)
    {
        _task = task;
        _work = batch;
        _from = Time.unscaledTime;
        _out = _away = _sliding = false;
        _last = null;
        _crosses = 0;
        if (task.hammer != null) task.hammer.gameObject.SetActive(false);
        foreach (var loaf in batch.Loaves)
        {
            loaf.T.localScale = Vector3.one * batch.Size;
            loaf.Moved = Vector2.zero;
            for (int a = 0; a < 2; a++)
            {
                loaf.Cut[a] = false;
                loaf.Open[a] = 0f;
                loaf.Cuts[a]?.gameObject.SetActive(false);
            }
        }
        var knife = new GameObject("Based_BreadKnife") { layer = batch.Root.gameObject.layer };
        knife.transform.SetParent(batch.Oven.transform, true);
        BreadModels.Put("knife", knife.transform, Vector3.zero, Quaternion.identity, 1.15f);
        knife.SetActive(false);
        _knife = knife.transform;
        _glow = VanceTripKit.Lamp(batch.Oven.transform, "BreadGlow", Vector3.zero, new Color(1f, .62f, .25f), .6f, 0f);
        Mod.Log("Daily Bread: the knife is out, " + batch.Loaves.Count + " loaves.");
    }

    private static void Stop()
    {
        var work = _work;
        bool taken = _out;
        _task = null;
        _work = null;
        if (_knife != null) Object.Destroy(_knife.gameObject);
        if (_glow != null) Object.Destroy(_glow.gameObject);
        _knife = null;
        _glow = null;
        Auto = false;
        Mod.Log("Daily Bread: the knife is away, " + _crosses + " crosses cut" + (taken ? ", the bread is out." : ", the bread stays in the oven."));
        if (work != null && taken) Remove(work);
        else if (work != null)
            foreach (var loaf in work.Loaves)
            {
                loaf.T.localPosition = loaf.Home;
                loaf.Cuts[0]?.gameObject.SetActive(false);
                loaf.Cuts[1]?.gameObject.SetActive(false);
            }
    }

    // The pointer on the plane through the loaves' tops; what it is dragged across is cut.
    private static void Hand(Batch work, float dt)
    {
        var camera = PlayerSingleton<PlayerCamera>.Instance.Camera;
        Vector3 at;
        bool held;
        float high = LoafHigh * work.Size;
        if (Auto)
        {
            var next = work.Loaves.FirstOrDefault(l => !l.Done);
            if (next == null) return;
            int axis = next.Cut[0] ? 1 : 0;
            at = next.Home + Vector3.up * high;
            held = true;
            if (Time.unscaledTime >= _nextAuto)
            {
                _nextAuto = Time.unscaledTime + .16f;
                Cut(work, next, axis);
            }
        }
        else
        {
            var plane = new Plane(work.Root.up, work.Root.position + work.Root.up * high);
            var ray = camera.ScreenPointToRay(GameInput.GetPointerPosition());
            if (!plane.Raycast(ray, out float far)) return;
            at = work.Root.InverseTransformPoint(ray.GetPoint(far));
            held = GameInput.GetButton(GameInput.ButtonCode.PrimaryClick);
            if (held && _last.HasValue) Drag(work, _last.Value, at);
            _last = held ? at : null;
            if (!held) foreach (var loaf in work.Loaves) loaf.Moved = Vector2.zero;
        }
        if (_knife == null) return;
        var tip = work.Root.TransformPoint(at + Vector3.up * (held ? -.006f : .045f));
        var eye = camera.transform;
        var up = (eye.up * .55f + eye.right * .62f - eye.forward * .55f).normalized;
        if (!_knife.gameObject.activeSelf)
        {
            _knife.gameObject.SetActive(true);
            _knife.position = tip;
        }
        var way = tip - _knife.position;
        _knife.position = Vector3.Lerp(_knife.position, tip, dt * 26f);
        _knife.rotation = Quaternion.Slerp(_knife.rotation, Quaternion.FromToRotation(Vector3.up, (up + way * 2.5f).normalized), dt * 14f);
    }

    // In short pieces, so a fast stroke over several loaves misses none of them.
    private static void Drag(Batch work, Vector3 from, Vector3 to)
    {
        float reach = LoafAcross * .5f * work.Size;
        int parts = Mathf.Clamp(Mathf.CeilToInt((to - from).magnitude / (reach * .3f)), 1, 40);
        var step = (to - from) / parts;
        for (int i = 1; i <= parts; i++)
        {
            var at = from + step * i;
            foreach (var loaf in work.Loaves)
            {
                if (loaf.Done) continue;
                if (new Vector2(at.x - loaf.Home.x, at.z - loaf.Home.z).magnitude > reach * 1.05f) { loaf.Moved = Vector2.zero; continue; }
                loaf.Moved += new Vector2(Mathf.Abs(step.x), Mathf.Abs(step.z));
                // The stroke belongs to the direction it mostly goes.
                if (loaf.Moved.x > reach * .95f && loaf.Moved.x > loaf.Moved.y * 1.2f) { loaf.Moved = Vector2.zero; Cut(work, loaf, 0); }
                else if (loaf.Moved.y > reach * .95f && loaf.Moved.y > loaf.Moved.x * 1.2f) { loaf.Moved = Vector2.zero; Cut(work, loaf, 1); }
            }
        }
    }

    private static void Cut(Batch work, Loaf loaf, int axis)
    {
        if (loaf.Cut[axis]) return;
        loaf.Cut[axis] = true;
        loaf.Cuts[axis]?.gameObject.SetActive(true);
        loaf.Squash = 1f;
        var top = loaf.T.position + work.Root.up * LoafHigh * work.Size;
        VanceJuice.Sound(top, .75f, VanceSounds.Kind.Crack, UnityEngine.Random.Range(1.25f, 1.5f));
        VanceJuice.Burst(VanceJuice.Dirt.Steam, top, loaf.Done ? .34f : .20f, 1.6f);
        VanceJuice.Spray(top, work.Root.up * .5f, .5f, 5, .004f, VanceTripKit.Mat("bread-crumb", new Color(.42f, .28f, .17f), .05f), work.Root.position.y, 2f);
        VanceJuice.Kick(.12f, 0f, axis == 0 ? .3f : -.3f);
        if (!loaf.Done) return;
        // Each finished cross plays the next note.
        VanceJuice.Hit(top, .5f, .62f * Mathf.Pow(2f, Scale[Mathf.Min(_crosses, Scale.Length - 1)] / 12f), VanceTripKit.Clip("glossy_success_13"));
        _crosses++;
        loaf.HopSpeed = .55f;
        VanceJuice.Punch(.5f);
        if (_glow != null)
        {
            _glow.transform.position = top + work.Root.up * .05f;
            _glow.intensity = 2.4f;
        }
        if (_crosses < work.Loaves.Count) return;
        _doneAt = Time.unscaledTime;
        BrewWork.Shout(Text.T("DAILY BREAD"), new Color(1f, .82f, .30f));
        VanceTripKit.Play("choir", work.Oven.transform, null, .35f, false);
        VanceJuice.Punch(-1.6f);
        for (int i = 0; i < work.Loaves.Count; i++) work.Loaves[i].HopSpeed = .75f + .05f * i;
        VanceJuice.Burst(VanceJuice.Dirt.Steam, work.Root.position + work.Root.up * .05f, 1f, 3f);
    }

    private static void Move(Batch work, float dt)
    {
        foreach (var loaf in work.Loaves)
        {
            loaf.HopSpeed -= 5.2f * dt;
            loaf.Hop += loaf.HopSpeed * dt;
            if (loaf.Hop < 0f)
            {
                if (loaf.HopSpeed < -.3f) loaf.Squash = 1f;
                loaf.Hop = 0f;
                loaf.HopSpeed = 0f;
            }
            loaf.Squash = Mathf.MoveTowards(loaf.Squash, 0f, dt * 6f);
            float flat = Mathf.Sin(loaf.Squash * Mathf.PI) * .16f;
            if (!_away)
            {
                loaf.T.localPosition = loaf.Home + Vector3.up * loaf.Hop;
                loaf.T.localScale = new Vector3(1f + flat * .6f, 1f - flat, 1f + flat * .6f) * work.Size;
            }
            for (int a = 0; a < 2; a++)
            {
                var cut = loaf.Cuts[a];
                if (!loaf.Cut[a] || cut == null || loaf.Open[a] >= 1f) continue;
                loaf.Open[a] = Mathf.Min(1f, loaf.Open[a] + dt / OpenTime);
                cut.localScale = a == 0 ? new Vector3(loaf.Open[a], 1f, 1f) : new Vector3(1f, 1f, loaf.Open[a]);
            }
        }
    }

    // What the game does when its slab breaks: the product into the slot, the order cleared on every peer.
    private static void TakeOut(Batch work)
    {
        _out = true;
        _knife?.gameObject.SetActive(false);
        var oven = work.Oven;
        var baked = oven.CurrentOperation;
        if (baked == null)
        {
            Mod.Error("Daily Bread: the oven lost its order while the crosses were cut; there is nothing to take out.");
            return;
        }
        int count = baked.Cookable.ProductQuantity * baked.IngredientQuantity;
        oven.OutputVisuals.BlockRefreshes = true;
        oven.OutputSlot.AddItem(baked.GetProductItem(count));
        if (NetworkSingleton<VariableDatabase>.InstanceExists)
        {
            var known = NetworkSingleton<VariableDatabase>.Instance;
            known.SetVariableValue("Oven_Cooks_Completed", (known.GetValue<float>("Oven_Cooks_Completed") + 1f).ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
        oven.SendCookOperation(null);
        Mod.Log("Daily Bread: " + count + " loaves out of the oven.");
    }

    // One after the other they fly past the eyes.
    private static void Away(Batch work, float since)
    {
        _away = true;
        var eye = PlayerSingleton<PlayerCamera>.Instance.transform;
        var goal = eye.position + eye.forward * .28f - eye.up * .30f;
        bool all = true;
        for (int i = 0; i < work.Loaves.Count; i++)
        {
            var loaf = work.Loaves[i];
            float t = Mathf.Clamp01((since - i * .055f) / .34f);
            if (t < 1f) all = false;
            if (t <= 0f) continue;
            if (t >= 1f)
            {
                if (!loaf.T.gameObject.activeSelf) continue;
                loaf.T.gameObject.SetActive(false);
                VanceJuice.Sound(null, .35f, VanceSounds.Kind.Thud, 1.5f + i * .06f);
                continue;
            }
            var from = work.Root.TransformPoint(loaf.Home);
            float smooth = t * t * (3f - 2f * t);
            loaf.T.position = Vector3.Lerp(from, goal, smooth) + Vector3.up * .10f * Mathf.Sin(t * Mathf.PI);
            loaf.T.Rotate(0f, 300f * Time.unscaledDeltaTime, 0f, Space.Self);
            loaf.T.localScale = Vector3.one * work.Size * (1f - .55f * smooth);
        }
        if (all && _task != null && _task.TaskActive) _task.Success();
    }

    internal static void Reset()
    {
        // The scene took everything with it.
        Ovens.Clear();
        Batches.Clear();
        _task = null;
        _work = null;
        _knife = null;
        _glow = null;
        Auto = false;
        _next = 0f;
    }

    internal static string Describe() => "loaves: ovens " + Ovens.Count + ", batches " + Batches.Count + (Batches.Count > 0 ? " of " + string.Join("/", Batches.Select(b => b.Loaves.Count)) + ", size " + string.Join("/", Batches.Select(b => b.Size.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture))) : "")
        + ", knife " + (_task != null) + ", crosses " + _crosses;
}
