using Based.Content.MotelRoom;
using Il2CppScheduleOne.DevUtilities;
using Il2CppScheduleOne.PlayerScripts;
using Il2CppScheduleOne.Product;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Based.Content.Barn;

// Drinking a bottle of Last Rites. While the button is held the bottle comes before the eyes and the swing top pops open; then
// it goes to the mouth and is tipped further with each gulp until it stands on its head. The game keeps the time and applies
// the effect (Product_Equippable); this only moves the bottle it draws and makes the sounds.
internal static class BeerDrink
{
    private const float Prepare = 1.35f, Drink = 3.5f, PopAt = .62f;
    // The gulps, in seconds after the bottle is at the mouth's height.
    private static readonly float[] Gulps = { .62f, 1.08f, 1.52f, 1.94f, 2.34f };
    // Half the height of a bottle as it stands in the world. In the hand the game draws things smaller and nearer to the eye, so
    // every place before the eye is given for a bottle of this height and shrinks with the one that is held.
    private const float Half = .105f;

    private static Product_Equippable? _held;
    private static Transform? _closed, _open;
    private static Quaternion _rest;
    private static bool _popped, _was;
    private static float _drinking, _raised;
    // The bottle in the hand's own space: its middle and how it is turned; and its height against one in the world.
    private static Vector3 _middle;
    private static Quaternion _lies = Quaternion.identity;
    private static float _small = 1f;
    private static readonly HashSet<string> Fired = new();

    /// <summary>
    /// What S1API hangs on the product: the mushroom's way of being eaten without its chewing, with the times of a drink and
    /// the game's own beer bottle in the hand the other players see.
    /// </summary>
    internal static GameObject? Prefab()
    {
        var mushroom = Il2CppScheduleOne.Registry.GetItem("shroom")?.TryCast<ProductDefinition>();
        if (mushroom == null || mushroom.ConsumeAnimation == null)
        {
            Mod.Error("Last Rites: the game's mushroom has no way of being eaten to copy; the beer is chewed.");
            return null;
        }
        var copy = BreadModels.Copy(mushroom.ConsumeAnimation.gameObject, "based_lastrites-drink");
        var way = copy.GetComponent<ProductConsumeAnimation>();
        way.ConsumeSound = null;
        way.PrepareDuration = Prepare;
        way.EffectsApplyDelay = Drink;
        way.ConsumeDescription = "Drink";
        var bottle = Resources.Load("Avatar/Equippables/Beer")?.TryCast<GameObject>()?.GetComponent<Il2CppScheduleOne.AvatarFramework.Equipping.AvatarEquippable>();
        if (bottle != null) way._thirdPersonEquippable = bottle;
        else Mod.Warn("Last Rites: the game's beer bottle for other players' hands is missing; they see a mushroom.");
        return copy;
    }

    private static Product_Equippable? InHand()
    {
        if (!PlayerSingleton<PlayerInventory>.InstanceExists) return null;
        var pockets = PlayerSingleton<PlayerInventory>.Instance;
        if (pockets.Equippable == null || pockets.EquippedItem?.ID != Beer.ProductId) return null;
        return pockets.Equippable.TryCast<Product_Equippable>();
    }

    /// <summary>After the game moved its hands: the bottle's place is the drinker's.</summary>
    internal static void LateTick()
    {
        var now = InHand();
        if (now == null || now.ModelContainer == null)
        {
            _held = null;
            return;
        }
        if (_held == null || _held.Pointer != now.Pointer)
        {
            _held = now;
            _closed = _open = null;
            (_middle, _lies, _small) = (Vector3.zero, Quaternion.identity, 1f);
            _rest = now.ModelContainer.localRotation;
            _popped = _was = false;
            _drinking = _raised = 0f;
            Fired.Clear();
        }
#if DEBUG
        Hold(now);
#endif
        var hand = now.ModelContainer;
        float dt = Time.deltaTime, ready = now.consumingInProgress ? 1f : Mathf.Clamp01(now.consumeTime / Prepare);
        bool busy = ready > 0f;
        // The game may fill the hand a moment after it has it.
        if (busy && !_was && _closed == null) Measure(hand);
        if (busy && !_was) VanceJuice.Sound(null, .22f, "Glass_Bottle_Impact_Hit_And_Bounce_04");
        _was = busy;
        _raised = Mathf.MoveTowards(_raised, busy ? 1f : 0f, dt / .32f);
        if (now.consumingInProgress) _drinking += dt;
        else _drinking = 0f;
        if (_raised <= 0f)
        {
            hand.localRotation = _rest;
            return;
        }
        if (!_popped && ready >= PopAt) Pop(hand);
        // Before the eyes the bottle leans to the thumb that works the wire; it shakes until the top gives.
        var eye = PlayerSingleton<PlayerCamera>.Instance.transform;
        float strain = _popped ? 0f : Mathf.Clamp01(ready / PopAt), after = _popped ? Mathf.Clamp01((ready - PopAt) / .3f) : 0f;
        var show = new Vector3(.055f - .03f * after, -.085f + .012f * strain, .40f - .05f * strain);
        show += new Vector3(Mathf.PerlinNoise(Time.time * 34f, 0f) - .5f, Mathf.PerlinNoise(0f, Time.time * 34f) - .5f, 0f) * (.007f * strain * strain);
        var lean = Quaternion.Euler(-12f, 0f, 14f - 10f * after) * Vector3.up;
        // At the mouth: it stands on its head at the last gulp.
        float at = Mathf.SmoothStep(0f, 1f, _drinking / .45f), down = Mathf.SmoothStep(0f, 1f, (_drinking - Gulps[^1] - .35f) / .4f);
        int gone = Gulps.Count(g => _drinking >= g);
        float swallowed = Mathf.Clamp01((gone + Mathf.Clamp01((_drinking - (gone > 0 ? Gulps[gone - 1] : 0f)) / .45f) - 1f) / Gulps.Length);
        float tip = Mathf.Lerp(74f, 128f, Mathf.Max(0f, swallowed));
        var up = Quaternion.Euler(-tip, 0f, 0f) * Vector3.up;
        // The mouth of the bottle is below what the eyes see; its belly rises before them.
        var mouth = new Vector3(0f, -.082f + .004f * Mathf.Sin(_drinking * 14f), .085f);
        var place = Vector3.Lerp(show, mouth - up * Half, at * (1f - down)) * _small;
        var way = Vector3.Slerp(lean, up, at * (1f - down));
        var turn = eye.rotation * Quaternion.FromToRotation(Vector3.up, way) * Quaternion.Euler(0f, 180f, 0f) * Quaternion.Inverse(_lies);
        float share = Mathf.SmoothStep(0f, 1f, _raised);
        hand.SetPositionAndRotation(Vector3.Lerp(hand.position, eye.position + eye.rotation * place - turn * _middle, share), Quaternion.Slerp(hand.parent.rotation * _rest, turn, share));
        if (!now.consumingInProgress) return;
        for (int i = 0; i < Gulps.Length; i++)
        {
            if (_drinking < Gulps[i] || !Fired.Add("gulp " + i)) continue;
            VanceJuice.Sound(null, .85f, VanceSounds.Kind.Gulp, 1.02f - i * .05f);
            VanceJuice.Kick(-.9f - .12f * i);
            VanceJuice.Punch(-1.1f);
            if (i % 2 == 1) VanceJuice.Spray(eye.TransformPoint(new Vector3(.02f, -.075f, .15f)), eye.forward * .25f, .22f, 3, .005f, BrewModels.Black, eye.position.y - 1.6f, 1.5f);
        }
        if (_drinking >= .42f && Fired.Add("slurp")) VanceJuice.Sound(null, .30f, "Slurping");
        if (_drinking >= Gulps[^1] + .50f && Fired.Add("breath")) VanceJuice.Sound(null, .55f, VanceSounds.Kind.Breath, 1.15f);
        if (_drinking >= Gulps[^1] + .85f && Fired.Add("hic"))
        {
            TripSounds.Play("hiccup", null, null, .55f, false, .92f);
            VanceJuice.Kick(-2.2f, 0f, 1.2f);
        }
    }

    private static void Measure(Transform hand)
    {
        (_middle, _lies, _small) = (Vector3.zero, Quaternion.identity, 1f);
        foreach (var bottle in hand.GetComponentsInChildren<Transform>(false))
        {
            if (!bottle.name.StartsWith("Based_beer", StringComparison.Ordinal)) continue;
            // The glass is the highest of its parts.
            MeshFilter? glass = null;
            foreach (var part in bottle.GetComponentsInChildren<MeshFilter>(true))
                if (part.sharedMesh != null && (glass == null || part.sharedMesh.bounds.size.y > glass.sharedMesh.bounds.size.y)) glass = part;
            if (glass == null) continue;
            _closed = bottle;
            var back = Quaternion.Inverse(hand.rotation);
            _middle = back * (glass.transform.TransformPoint(glass.sharedMesh.bounds.center) - hand.position);
            _lies = back * bottle.rotation;
            _small = Mathf.Clamp(glass.sharedMesh.bounds.extents.y * Mathf.Abs(glass.transform.lossyScale.y) / Half, .02f, 4f);
            return;
        }
        VanceTripKit.WarnOnce("beer-measure", "Last Rites: the bottle was not found in the hand; it is held as if it had its true height.");
    }

    // The porcelain top flies up on its wire, foam jumps out after it.
    private static void Pop(Transform hand)
    {
        _popped = true;
        if (_closed == null) VanceTripKit.WarnOnce("beer-closed", "Last Rites: the closed bottle was not found in the hand; it stays closed to the eye.");
        else
        {
            _open = BreadModels.Put("beer-open", _closed.parent, _closed.localPosition, _closed.localRotation, _closed.localScale.x)?.transform;
            if (_open != null)
            {
                foreach (var t in _open.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = _closed.gameObject.layer;
                _closed.gameObject.SetActive(false);
            }
        }
        var eye = PlayerSingleton<PlayerCamera>.Instance.transform;
        // The foam is of the world: it starts where a bottle of its true height would have its mouth.
        var lip = eye.position + (hand.position + hand.rotation * (_middle + _lies * Vector3.up * (Half * _small)) - eye.position) / _small;
        VanceJuice.Sound(null, .95f, "Cork pop");
        VanceJuice.Sound(null, .60f, "Pop_Off_Plastic_Lid_02");
        VanceJuice.After(.05f, "the beer hisses", () => VanceJuice.Sound(null, .45f, "Can open"));
        VanceJuice.After(.09f, "the top swings on its wire", () => VanceJuice.Sound(null, .22f, "Glass_Bottle_Impact_Hit_And_Bounce_03"));
        VanceJuice.Kick(-1.8f, 0f, 1.1f);
        VanceJuice.Punch(-3.5f);
        VanceJuice.Shake(.10f);
        VanceJuice.Splash(lip, Vector3.up * 1.0f + eye.forward * .2f, .45f, 16, .007f, BrewModels.Foam, eye.position.y - 1.6f, 1.8f);
        VanceJuice.Burst(VanceJuice.Dirt.Steam, lip, .10f, 1.2f);
        Mod.Log("Last Rites: the bottle pops open.");
    }

    internal static void Reset()
    {
        _held = null;
        _closed = _open = null;
        Fired.Clear();
    }

#if DEBUG
    /// <summary>A script's hand: takes the first slot with a bottle and holds the button until it is drunk.</summary>
    internal static void Press()
    {
        var slots = PlayerSingleton<PlayerInventory>.Instance.hotbarSlots;
        for (int i = 0; i < slots.Count; i++)
        {
            if (slots[i].ItemInstance?.ID != Beer.ProductId) continue;
            // A second time would leave the first bottle standing in the picture.
            if (InHand() == null) PlayerSingleton<PlayerInventory>.Instance.Equip(slots[i]);
            _press = .001f;
            return;
        }
        throw new InvalidOperationException("no bottle in the hotbar");
    }

    private static float _press;

    // The game takes the held time back in its own update, so it is given again after it.
    private static void Hold(Product_Equippable bottle)
    {
        if (_press <= 0f || bottle.consumingInProgress) return;
        _press += Time.deltaTime;
        bottle.consumeTime = Mathf.Min(_press, Prepare);
        if (_press < Prepare) return;
        _press = 0f;
        bottle.Consume();
    }
#endif

    internal static string Describe() => "drink: in hand " + (_held != null) + ", open " + _popped + ", second " + _drinking.ToString("0.0") + ", size " + _small.ToString("0.000") + ", middle " + _middle.ToString("F3");
}
