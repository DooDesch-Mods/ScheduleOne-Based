using Based.Core;
using Based.Runtime;
using Il2CppScheduleOne.DevUtilities;
using Il2CppScheduleOne.PlayerScripts;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Based.Content.MotelRoom;

// The mouth in the rent till's wall (Art/SecretD/mouth, bundle group "mouth"): a hole torn through the wallpaper with gums,
// teeth, a tongue and an eye in the throat. It breathes through clenched teeth, watches the player, gapes when they come
// close and puts its tongue out for the money; the rent makes it snap shut, chew and swallow.
//
// The model's own space: x right and y up as seen from the room, the wall's face at z 0, the throat behind it.
internal sealed class VanceRentMouth
{
    private const string Group = "mouth";
    internal const float HoleHalf = .42f;
    private const float SnapAt = 2.5f, ChewFor = 2.6f, GulpFor = 1f;

    private readonly List<SkinnedMeshRenderer> _skins = new();
    private readonly Transform _root;
    private Transform? _eye;
    private Quaternion _eyeRest;
    private float _open = .1f, _snarl = .7f, _tongue, _blink;
    private float _nextBlink = 2f, _paidAt = -1f;
    private int _bites;
    private bool _gulped;
    private Vector3 _glance;
    private float _nextGlance;

    private VanceRentMouth(Transform root) => _root = root;

    /// <summary>Where the money goes in.</summary>
    internal Vector3 Maw => _root.TransformPoint(new Vector3(0f, 0f, .12f));

    /// <summary>True when the model is there, so the wall needs its hole.</summary>
    internal static bool Available => SecretDAssets.Has(Group, "mouth");

    /// <summary>Puts the mouth on a wall; the root's -z looks into the room.</summary>
    internal static VanceRentMouth? Build(Transform root, Material wallpaper)
    {
        var mouth = new VanceRentMouth(root);
        var turn = root.rotation * Quaternion.Euler(0f, 180f, 0f);
        foreach (string part in new[] { "mouth", "mouth_tongue", "mouth_eye", "mouth_veins", "mouth_strips" })
        {
            var source = SecretDAssets.Find(Group, part);
            if (source == null)
            {
                Mod.Warn("Vance trips: the rent mouth lacks its part '" + part + "'.");
                continue;
            }
            // Every part keeps its place in the model; only the eye has its own pivot, in the throat.
            var placed = SecretDAssets.Spawn(Group, part, root, root.position + turn * source.localPosition, turn);
            if (placed == null) continue;
            foreach (var still in placed.GetComponentsInChildren<MeshRenderer>(true)) MakeMovable(still);
            foreach (var skin in placed.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                skin.updateWhenOffscreen = true;
                mouth._skins.Add(skin);
            }
            foreach (var renderer in placed.GetComponentsInChildren<Renderer>(true))
            {
                renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                var materials = renderer.sharedMaterials;
                bool changed = false;
                for (int i = 0; i < materials.Length; i++)
                {
                    // The torn strips are the room's own wallpaper.
                    if (materials[i] == null || !materials[i].name.Contains("mouth_wall")) continue;
                    materials[i] = wallpaper;
                    changed = true;
                }
                if (changed) renderer.sharedMaterials = materials;
            }
            if (part != "mouth_eye") continue;
            mouth._eye = placed.transform;
            mouth._eyeRest = placed.transform.rotation;
        }
        if (mouth._skins.Count == 0)
        {
            Mod.Warn("Vance trips: the rent mouth has no moving part; the drawn one takes its place.");
            for (int i = root.childCount - 1; i >= 0; i--) UnityEngine.Object.Destroy(root.GetChild(i).gameObject);
            return null;
        }
        // A sick light from down the throat, so the eye and the teeth read in the dark of the hole.
        VanceTripKit.Lamp(root, "Throat", new Vector3(0f, .05f, .34f), new Color(1f, .28f, .16f), 1.1f, .9f);
        VanceTripKit.Lamp(root, "Gums", new Vector3(0f, .25f, -.75f), new Color(1f, .86f, .7f), 1.9f, .9f);
        Mod.Log("Vance trips: the rent mouth is in the wall, " + mouth._skins.Count + " moving parts, keys " + string.Join(",", mouth.Keys()) + (mouth._eye != null ? "" : ", no eye") + ".");
        return mouth;
    }

    // A model imported without a rig comes with plain renderers, and those ignore blend shapes: a part that has shapes gets a
    // skinned renderer in their place.
    private static void MakeMovable(MeshRenderer still)
    {
        var filter = still.GetComponent<MeshFilter>();
        var mesh = filter != null ? filter.sharedMesh : null;
        if (mesh == null || mesh.blendShapeCount == 0) return;
        var go = still.gameObject;
        var materials = still.sharedMaterials;
        UnityEngine.Object.DestroyImmediate(still);
        UnityEngine.Object.DestroyImmediate(filter);
        var skin = go.AddComponent<SkinnedMeshRenderer>();
        skin.sharedMesh = mesh;
        skin.sharedMaterials = materials;
        skin.localBounds = mesh.bounds;
    }

    private HashSet<string> Keys()
    {
        var keys = new HashSet<string>();
        foreach (var skin in _skins)
            for (int i = 0; i < skin.sharedMesh.blendShapeCount; i++) keys.Add(Key(skin.sharedMesh.GetBlendShapeName(i)));
        return keys;
    }

    private static string Key(string name) => name[(name.LastIndexOf('.') + 1)..];

    private void Set(string key, float weight)
    {
        foreach (var skin in _skins)
        {
            if (skin == null) continue;
            var mesh = skin.sharedMesh;
            for (int i = 0; i < mesh.blendShapeCount; i++)
                if (Key(mesh.GetBlendShapeName(i)) == key) skin.SetBlendShapeWeight(i, weight * 100f);
        }
    }

    /// <summary>The rent is on its way: the mouth waits for the last bill, then snaps shut.</summary>
    internal void Pay()
    {
        _paidAt = Time.time;
        _bites = 0;
        _gulped = false;
    }

    internal void Step()
    {
        if (_root == null || !PlayerSingleton<PlayerCamera>.InstanceExists) return;
        var eye = PlayerSingleton<PlayerCamera>.Instance.transform.position;
        float distance = Vector3.Distance(eye, _root.position), now = Time.time, chew = 0f, gulp = 0f, speed = 5f;
        // Breathing: the teeth part a little and the gums draw back.
        float breath = .5f + .5f * Mathf.Sin(now * 1.7f);
        float open = .06f + .1f * breath, snarl = .62f + .2f * breath, tongue = 0f;
        float since = _paidAt < 0f ? -1f : now - _paidAt;
        if (since >= 0f && since < SnapAt)
        {
            open = .95f + .05f * Mathf.Sin(now * 13f);
            snarl = .35f;
            tongue = since < SnapAt - .35f ? 1f : 0f;
            speed = 9f;
        }
        else if (since >= SnapAt && since < SnapAt + ChewFor)
        {
            float bite = (since - SnapAt) * 2.7f;
            open = .28f * Mathf.Abs(Mathf.Sin(bite * Mathf.PI));
            snarl = .25f;
            chew = .5f - .5f * Mathf.Cos(bite * Mathf.PI * 2f);
            speed = 26f;
            if ((int)bite >= _bites)
            {
                VanceJuice.Sound(_root.position, _bites == 0 ? 1f : .7f, _bites % 2 == 0 ? VanceSounds.Kind.Chew : VanceSounds.Kind.Squelch, .75f + .12f * (_bites % 3));
                VanceJuice.Shake(_bites == 0 ? .35f : .1f);
                _bites++;
            }
        }
        else if (since >= SnapAt + ChewFor && since < SnapAt + ChewFor + GulpFor)
        {
            float t = (since - SnapAt - ChewFor) / GulpFor;
            open = 0f;
            snarl = 0f;
            gulp = Mathf.Sin(t * Mathf.PI);
            speed = 12f;
            if (!_gulped)
            {
                _gulped = true;
                VanceJuice.Sound(_root.position, 1f, VanceSounds.Kind.Gulp, .7f);
            }
        }
        else if (since >= 0f)
        {
            // Fed: it hangs a little open, licks itself now and then.
            open = .16f + .08f * breath;
            snarl = .1f;
            tongue = Mathf.Clamp01(Mathf.Sin(now * .8f) * 3f - 2f);
            speed = 3f;
        }
        else if (distance < 3.4f)
        {
            float near = Mathf.InverseLerp(3.4f, 2f, distance);
            open = Mathf.Lerp(open, .9f + .06f * Mathf.Sin(now * 5f), near);
            snarl = Mathf.Lerp(snarl, .35f, near);
            tongue = near > .65f ? .8f + .2f * Mathf.Sin(now * 2.3f) : 0f;
            speed = 3.5f;
        }
        float step = 1f - Mathf.Exp(-speed * Time.deltaTime);
        _open = Mathf.Lerp(_open, open, step);
        _snarl = Mathf.Lerp(_snarl, snarl, step);
        _tongue = Mathf.Lerp(_tongue, tongue, step * .7f);

        if (now > _nextBlink)
        {
            _nextBlink = now + UnityEngine.Random.Range(1.8f, 5f);
            _blink = 1f;
        }
        _blink = Mathf.MoveTowards(_blink, 0f, Time.deltaTime * 4.5f);
        Set("open", _open);
        Set("snarl", _snarl);
        Set("tongue", _tongue);
        Set("chew", chew);
        Set("gulp", gulp);
        Set("blink", Mathf.Sin(_blink * Mathf.PI));
        // Two beats and a rest, like a heart.
        float beat = now * 1.25f % 1f;
        Set("pulse", Mathf.Exp(-14f * beat) + .7f * Mathf.Exp(-14f * Mathf.Abs(beat - .28f)));
        Look(eye, now);
    }

    // The eye follows the player, with the small jumps a real one makes.
    private void Look(Vector3 at, float now)
    {
        if (_eye == null) return;
        if (now > _nextGlance)
        {
            _nextGlance = now + UnityEngine.Random.Range(.15f, 1.3f);
            _glance = UnityEngine.Random.insideUnitSphere * .22f;
        }
        var ahead = -_root.forward;
        var want = Vector3.RotateTowards(ahead, (at + _glance - _eye.position).normalized, 38f * Mathf.Deg2Rad, 0f);
        _eye.rotation = Quaternion.Slerp(_eye.rotation, Quaternion.FromToRotation(ahead, want) * _eyeRest, 1f - Mathf.Exp(-16f * Time.deltaTime));
    }
}
