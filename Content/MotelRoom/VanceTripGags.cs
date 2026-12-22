using Based.Core;
using Il2CppScheduleOne.DevUtilities;
using Il2CppScheduleOne.PlayerScripts;
using UnityEngine;
using NativeAvatar = Il2CppScheduleOne.AvatarFramework.Avatar;
using NativeNpc = Il2CppScheduleOne.NPCs.NPC;
using Object = UnityEngine.Object;

namespace Based.Content.MotelRoom;

// What only the tripping player sees on the surface (plan section 6), built on this peer alone while its player is under
// Vigil and taken away the moment the effect ends. Sober players run none of it, so they see nothing.
//
// - The baseball bat looks like a gun: in the player's own hands and in everyone else's, the bat's meshes are hidden and
//   the pump shotgun's are shown in its place, still swung like a bat.
// - Mr. Vance's head sits on other players and on townspeople nearby: the triangles round his head bone, cut from his
//   own model once, worn on their head bone.
// - Hallucinated figures: now and then the congregation stands in robes behind the player, gone once looked at; the sewer
//   goblin peeks round a corner ahead and is gone when looked at.
// The tally path (VanceTripPath) is the fourth gag; it is wanted only for a player under Vigil at night as well.
internal static class VanceTripGags
{
    private const string BatId = "baseballbat", GunId = "pumpshotgun";
    private const float HeadRange = 30f, HeadDrop = 40f, HeadWidth = .42f, RifleRange = 45f;
    private const int MaxHeads = 16;

    /// <summary>Debug: the gags run without Vigil.</summary>
    internal static bool Force;
    /// <summary>Debug only: the figures stay where they are, neither looks nor time send them away (for shots).</summary>
    internal static bool Hold;

    private static bool _on;
    private static float _nextScan, _nextCongregation, _nextGoblin;
    private static GameObject? _templates;
    private static string _state = "off";

    internal static bool On => _on;

    internal static void Tick()
    {
        bool want = (Force || VanceTrips.Vigil()) && Player.Local != null;
        if (want != _on)
        {
            if (want) Start();
            else Stop(Force || VanceTrips.Vigil() ? "the player is gone" : "the Vigil wore off");
        }
        if (!_on) return;
        try
        {
            FiguresStep();
            if (Time.unscaledTime < _nextScan) return;
            _nextScan = Time.unscaledTime + .3f;
            Rifles();
            Heads();
            FiguresSpawn();
        }
        catch (Exception error)
        {
            Mod.Error("Vance gags: a gag failed and all of them stop until the next Vigil: " + error);
            Stop("error");
            _failed = true;
        }
    }

    private static bool _failed;

    private static void Start()
    {
        if (_failed)
        {
            VanceTripKit.WarnOnce("gags-failed", "Vance gags: they failed earlier in this scene and stay off.");
            return;
        }
        _on = true;
        if (_templates == null) _templates = NewTemplates();
        _nextCongregation = Time.unscaledTime + 20f + UnityEngine.Random.value * 15f;
        _nextGoblin = Time.unscaledTime + 10f + UnityEngine.Random.value * 15f;
        _state = "on";
        Mod.Log("Vance gags: on for the tripping player (" + (Force ? "forced" : "under Vigil") + ").");
    }

    private static void Stop(string why)
    {
        if (!_on) return;
        _on = false;
        int rifles = Disguises.Count, heads = HeadsWorn.Count;
        foreach (var d in Disguises.Values) Undress(d);
        Disguises.Clear();
        foreach (var h in HeadsWorn.Values) if (h != null) Object.Destroy(h);
        HeadsWorn.Clear();
        foreach (var key in HeadsHidden.Keys.ToList()) ShowOwnHead(key);
        ClearFigures();
        // His head is cut again next time, from the pose he has then.
        if (_vanceHead != null) Object.Destroy(_vanceHead);
        _vanceHead = null;
        _headTried = false;
        _state = "off (" + why + ")";
        Mod.Log("Vance gags: off (" + why + "); " + rifles + " gun(s) are bats again, " + heads + " Vance head(s) taken off.");
    }

    private static GameObject NewTemplates()
    {
        var t = new GameObject("Based_VanceGagTemplates");
        t.SetActive(false);
        Object.DontDestroyOnLoad(t);
        return t;
    }

    // ---------------------------------------------------------------------------------------------------------------
    // The bat as a gun
    // ---------------------------------------------------------------------------------------------------------------

    private sealed class Disguise
    {
        public Object Target = null!;
        public GameObject? Copy;
        public readonly List<(Renderer Renderer, bool Was)> Hidden = new();
    }

    private static readonly Dictionary<IntPtr, Disguise> Disguises = new();
    private static GameObject? _gunView, _gunHeld;
    private static Vector3 _gunViewPos, _gunViewEuler, _gunViewScale = Vector3.one;
    private static Vector3 _gunAlignPos;
    private static Quaternion _gunAlignRot = Quaternion.identity;
    private static bool _gunLooked;

    private static bool Gun()
    {
        if (_gunLooked) return _gunView != null || _gunHeld != null;
        _gunLooked = true;
        var definition = Il2CppScheduleOne.Registry.GetItem(GunId);
        var view = definition?.Equippable?.TryCast<Il2CppScheduleOne.Equipping.Equippable_Viewmodel>();
        if (view == null)
        {
            Mod.Warn("Vance gags: the " + GunId + " has no held model; the bat keeps its look.");
            return false;
        }
        _gunView = VanceTripKit.CopyVisual(view.gameObject, _templates!.transform, "GunView", colliders: false);
        _gunViewPos = view.localPosition;
        _gunViewEuler = view.localEulerAngles;
        _gunViewScale = view.localScale;
        var held = view.AvatarEquippable;
        if (held != null)
        {
            _gunHeld = VanceTripKit.CopyVisual(held.gameObject, _templates.transform, "GunHeld", colliders: false);
            var align = held.AlignmentPoint;
            if (align != null)
            {
                _gunAlignPos = held.transform.InverseTransformPoint(align.position);
                _gunAlignRot = Quaternion.Inverse(held.transform.rotation) * align.rotation;
            }
        }
        Mod.Log("Vance gags: the gun for the bat is read: first person " + (_gunView != null ? "yes" : "no") + ", in hands " + (_gunHeld != null ? "yes" : "no") + ".");
        return _gunView != null || _gunHeld != null;
    }

    private static void Rifles()
    {
        foreach (var key in Disguises.Where(p => p.Value.Target == null).Select(p => p.Key).ToList()) Disguises.Remove(key);
        if (!Gun()) return;
        // The player's own bat, in first person.
        if (PlayerSingleton<PlayerInventory>.InstanceExists && _gunView != null)
        {
            var inventory = PlayerSingleton<PlayerInventory>.Instance;
            var equippable = inventory.Equippable;
            if (equippable != null && inventory.equippedSlot?.ItemInstance?.ID == BatId && !Disguises.ContainsKey(equippable.Pointer))
                Dress(equippable, equippable.transform, _gunView, local =>
                {
                    // Where the gun's own model sits in the hand container, kept on the bat when it moves.
                    var parent = equippable.transform.parent;
                    local.SetParent(parent, false);
                    local.localPosition = _gunViewPos;
                    local.localEulerAngles = _gunViewEuler;
                    local.localScale = _gunViewScale;
                    local.SetParent(equippable.transform, true);
                }, "the player's own bat");
        }
        if (_gunHeld == null) return;
        var eye = Camera.main != null ? Camera.main.transform.position : Player.Local!.transform.position;
        foreach (var avatar in Avatars(RifleRange, eye))
        {
            var held = avatar.CurrentEquippable;
            if (held == null || Disguises.ContainsKey(held.Pointer)) continue;
            string path = held.AssetPath ?? "";
            if (path.IndexOf("bat", StringComparison.OrdinalIgnoreCase) < 0 && held.name.IndexOf("bat", StringComparison.OrdinalIgnoreCase) < 0) continue;
            var anchor = held.AlignmentPoint != null ? held.AlignmentPoint : held.transform;
            Dress(held, held.transform, _gunHeld, local =>
            {
                local.SetParent(anchor, false);
                var inverse = Quaternion.Inverse(_gunAlignRot);
                local.localRotation = inverse;
                local.localPosition = -(inverse * _gunAlignPos);
                local.localScale = Vector3.one;
            }, "a bat in " + avatar.name + "'s hand");
        }
    }

    private static void Dress(Object target, Transform bat, GameObject template, Action<Transform> place, string what)
    {
        var d = new Disguise { Target = target };
        int layer = -1;
        foreach (var r in bat.GetComponentsInChildren<Renderer>(true))
        {
            if (r == null) continue;
            if (layer < 0) layer = r.gameObject.layer;
            d.Hidden.Add((r, r.enabled));
            r.enabled = false;
        }
        var copy = Object.Instantiate(template);
        copy.name = "Based_VanceGagGun";
        place(copy.transform);
        if (layer >= 0)
            foreach (var t in copy.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = layer;
        copy.SetActive(true);
        d.Copy = copy;
        Disguises[target.Pointer] = d;
        Mod.Log("Vance gags: " + what + " looks like a gun now (" + d.Hidden.Count + " bat part(s) hidden).");
    }

    private static void Undress(Disguise d)
    {
        foreach (var (renderer, was) in d.Hidden)
            if (renderer != null) renderer.enabled = was;
        if (d.Copy != null) Object.Destroy(d.Copy);
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Mr. Vance's head on everyone else
    // ---------------------------------------------------------------------------------------------------------------

    private static readonly Dictionary<IntPtr, GameObject?> HeadsWorn = new();
    // The wearer's own head is shrunk away under Mr. Vance's: head bone, the scale it had, and how his head is turned
    // against that bone, by avatar.
    private static readonly Dictionary<IntPtr, (Transform Bone, Vector3 Scale, Quaternion Turn)> HeadsHidden = new();
    private const float HiddenHead = .01f;
    private static GameObject? _vanceHead;
    private static bool _headTried;
    // How much his head is blown up to cover a townsperson's big cartoon head (HeadWidth across).
    private static float _headFit = 1f;

    private static void Heads()
    {
        if (_vanceHead == null && !_headTried)
        {
            _headTried = true;
            _vanceHead = CutVanceHead();
        }
        if (_vanceHead == null) return;
        var eye = Camera.main != null ? Camera.main.transform.position : Player.Local!.transform.position;
        foreach (var key in HeadsWorn.Where(p => p.Value == null || Vector3.Distance(p.Value.transform.position, eye) > HeadDrop).Select(p => p.Key).ToList())
        {
            if (HeadsWorn[key] != null) Object.Destroy(HeadsWorn[key]);
            HeadsWorn.Remove(key);
            ShowOwnHead(key);
        }
        if (HeadsWorn.Count >= MaxHeads) return;
        var vance = MotelVance.Native?.Avatar;
        foreach (var avatar in Avatars(HeadRange, eye).OrderBy(a => (a.transform.position - eye).sqrMagnitude))
        {
            if (HeadsWorn.Count >= MaxHeads) break;
            if (HeadsWorn.ContainsKey(avatar.Pointer) || (vance != null && avatar.Pointer == vance.Pointer)) continue;
            var head = HeadBone(avatar.transform);
            if (head == null)
            {
                HeadsWorn[avatar.Pointer] = null;
                VanceTripKit.WarnOnce("head-" + avatar.name, "Vance gags: " + avatar.name + " has no head bone to put Mr. Vance's head on.");
                continue;
            }
            var copy = Object.Instantiate(_vanceHead);
            copy.name = "Based_VanceGagHead";
            // Turned to where the wearer's body faces; LateTick then keeps it on the head bone, nodding and turning with it. It
            // does not hang below the bone: the game writes the bone's scale again, and the copy would grow with it.
            var facing = Quaternion.LookRotation(Flat(avatar.transform.forward), Vector3.up);
            copy.transform.SetPositionAndRotation(head.position, facing);
            copy.transform.localScale = Vector3.one * _headFit;
            HeadsHidden[avatar.Pointer] = (head, head.localScale, Quaternion.Inverse(head.rotation) * facing);
            copy.SetActive(true);
            HeadsWorn[avatar.Pointer] = copy;
        }
    }

    // After the animator of this frame: his heads follow the bones they are worn on, and the wearer's skull, face, hair and
    // hat, which all hang on that bone, stay shrunk away inside.
    internal static void LateTick()
    {
        if (!_on || HeadsHidden.Count == 0) return;
        foreach (var (avatar, own) in HeadsHidden)
        {
            if (!HeadsWorn.TryGetValue(avatar, out var copy) || copy == null) continue;
            bool there = own.Bone != null && own.Bone.gameObject.activeInHierarchy;
            if (copy.activeSelf != there) copy.SetActive(there);
            if (!there) continue;
            own.Bone!.localScale = own.Scale * HiddenHead;
            copy.transform.SetPositionAndRotation(own.Bone.position, own.Bone.rotation * own.Turn);
        }
    }

    /// <summary>Gives a wearer of his head their own back for the rest of this frame, so a statue of them has one.</summary>
    internal static void OwnHeadForNow(Il2CppScheduleOne.AvatarFramework.Avatar avatar)
    {
        if (HeadsHidden.TryGetValue(avatar.Pointer, out var own) && own.Bone != null) own.Bone.localScale = own.Scale;
    }

    private static void ShowOwnHead(IntPtr avatar)
    {
        if (!HeadsHidden.TryGetValue(avatar, out var own)) return;
        HeadsHidden.Remove(avatar);
        if (own.Bone != null) own.Bone.localScale = own.Scale;
        else Mod.Log("Vance gags: a wearer of his head is gone from the scene; there is no head to give back.");
    }

    // The head bone of an avatar: the Mixamo skeleton every avatar of the game shares names its bone "...Head".
    private static Transform? HeadBone(Transform root)
    {
        foreach (var t in root.GetComponentsInChildren<Transform>(true))
            if (t.name.EndsWith("Head", StringComparison.Ordinal) && !t.name.Contains("Top")) return t;
        return null;
    }

    // Cuts the triangles within reach of Mr. Vance's head bone out of his drawn meshes, in that bone's space, so the copy
    // can sit on any avatar's head bone (all avatars share the skeleton). His own model when it is on, else his vanilla body.
    private static GameObject? CutVanceHead()
    {
        var native = MotelVance.Native;
        if (native?.Avatar == null)
        {
            Mod.Log("Vance gags: Mr. Vance is not in this save; nobody wears his head.");
            return null;
        }
        var head = MotelVanceModel.Active && MotelVanceModel.Head != null ? MotelVanceModel.Head : HeadBone(native.Avatar.transform);
        if (head == null)
        {
            Mod.Warn("Vance gags: Mr. Vance has no head bone; nobody wears his head.");
            return null;
        }
        var renderers = new List<Renderer>();
        if (MotelVanceModel.Active) renderers.AddRange(MotelVanceModel.Meshes.Where(m => m != null).Select(m => (Renderer)m));
        else renderers.AddRange(native.Avatar.GetComponentsInChildren<Renderer>(false).Where(r => r != null && r.enabled));
        var root = new GameObject("VanceHead");
        root.transform.SetParent(_templates!.transform, false);
        // The cut lives in a frame at the head bone that faces where his body faces, with world up: his own model's
        // skeleton need not share the axes of the game's, and the copy is turned to each wearer's body the same way.
        var toHead = Matrix4x4.TRS(head.position, Quaternion.LookRotation(Flat(native.Avatar.transform.forward), Vector3.up), Vector3.one).inverse;
        // The bones of the head itself: the head bone and everything under it (jaw, eyes, hair).
        var headBones = new HashSet<IntPtr>();
        foreach (var t in head.GetComponentsInChildren<Transform>(true)) headBones.Add(t.Pointer);
        int parts = 0, kept = 0;
        foreach (var renderer in renderers)
        {
            Mesh? source;
            Matrix4x4 toWorld;
            bool[]? ofHead = null;
            if (renderer.TryCast<SkinnedMeshRenderer>() is { } skinned)
            {
                if (skinned.sharedMesh == null) continue;
                source = new Mesh();
                skinned.BakeMesh(source, true);
                // A baked mesh is in the renderer's space without its scale.
                toWorld = Matrix4x4.TRS(skinned.transform.position, skinned.transform.rotation, Vector3.one);
                ofHead = HeadVertices(skinned, headBones);
            }
            else if (renderer.TryCast<MeshRenderer>() != null)
            {
                source = renderer.GetComponent<MeshFilter>()?.sharedMesh;
                if (source == null || !source.isReadable) continue;
                toWorld = renderer.transform.localToWorldMatrix;
            }
            else continue;
            var cut = Cut(source, toHead * toWorld, ofHead, out int triangles);
            // Weights that name no head bone (a model skinned to other names) fall back to the reach of the skull.
            if (cut == null && ofHead != null) cut = Cut(source, toHead * toWorld, null, out triangles);
            if (cut == null) continue;
            var part = new GameObject(renderer.name);
            part.transform.SetParent(root.transform, false);
            part.AddComponent<MeshFilter>().sharedMesh = cut;
            var draw = part.AddComponent<MeshRenderer>();
            draw.sharedMaterials = renderer.sharedMaterials;
            var block = new MaterialPropertyBlock();
            renderer.GetPropertyBlock(block);
            draw.SetPropertyBlock(block);
            draw.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            parts++;
            kept += triangles;
        }
        if (parts == 0)
        {
            Object.Destroy(root);
            Mod.Warn("Vance gags: no triangles of Mr. Vance's head were found; nobody wears it.");
            return null;
        }
        var bounds = new Bounds();
        bool first = true;
        foreach (var filter in root.GetComponentsInChildren<MeshFilter>(true))
        {
            if (filter.sharedMesh == null) continue;
            if (first) { bounds = filter.sharedMesh.bounds; first = false; }
            else bounds.Encapsulate(filter.sharedMesh.bounds);
        }
        // His head bone need not sit where a townsperson's does: the copy's origin is moved to the middle of his head,
        // which goes on the wearer's head bone (the middle of the game's big heads), so his face covers theirs.
        var shift = -bounds.center;
        foreach (var filter in root.GetComponentsInChildren<MeshFilter>(true)) filter.transform.localPosition += shift;
        float width = Mathf.Max(bounds.size.x, bounds.size.z);
        _headFit = width > .01f ? Mathf.Clamp(HeadWidth / width, .6f, 3f) : 1f;
        Mod.Log("Vance gags: Mr. Vance's head is cut from his " + (MotelVanceModel.Active ? "own model" : "vanilla body") + ": " + parts + " part(s), " + kept
            + " triangles, " + width.ToString("0.00") + " m across, worn at x" + _headFit.ToString("0.00") + ".");
        return root;
    }

    private static Vector3 Flat(Vector3 v)
    {
        v.y = 0f;
        return v.sqrMagnitude > 1e-6f ? v.normalized : Vector3.forward;
    }

    // Per vertex: is its heaviest bone the head or one under it? Null when the mesh carries no weights.
    private static bool[]? HeadVertices(SkinnedMeshRenderer skinned, HashSet<IntPtr> headBones)
    {
        var bones = skinned.bones;
        var weights = skinned.sharedMesh.boneWeights;
        if (bones == null || weights == null || weights.Length != skinned.sharedMesh.vertexCount) return null;
        var isHead = new bool[bones.Length];
        for (int b = 0; b < bones.Length; b++) isHead[b] = bones[b] != null && headBones.Contains(bones[b].Pointer);
        var result = new bool[weights.Length];
        for (int i = 0; i < weights.Length; i++)
        {
            int bone = weights[i].boneIndex0;
            result[i] = bone >= 0 && bone < isHead.Length && isHead[bone];
        }
        return result;
    }

    // The triangles whose corners all belong to the head, per submesh: by bone weight where the mesh has weights, else
    // above the neck and within the skull's reach of the head bone. Either way nothing far from the skull (a raised hand).
    private static Mesh? Cut(Mesh mesh, Matrix4x4 toHead, bool[]? ofHead, out int triangles)
    {
        triangles = 0;
        var vertices = mesh.vertices;
        var normals = mesh.normals;
        var uv = mesh.uv;
        var moved = new Vector3[vertices.Length];
        var inside = new bool[vertices.Length];
        bool weighted = ofHead != null && ofHead.Length == vertices.Length;
        for (int i = 0; i < vertices.Length; i++)
        {
            var p = toHead.MultiplyPoint3x4(vertices[i]);
            moved[i] = p;
            var flat = new Vector2(p.x, p.z);
            bool nearSkull = p.y > -.08f && p.y < .45f && flat.magnitude < .24f;
            inside[i] = nearSkull && (weighted ? ofHead![i] : p.y > -.05f);
        }
        var map = new Dictionary<int, int>();
        var outVerts = new List<Vector3>();
        var outNormals = new List<Vector3>();
        var outUv = new List<Vector2>();
        var subs = new List<List<int>>();
        for (int s = 0; s < mesh.subMeshCount; s++)
        {
            var tris = mesh.GetTriangles(s);
            var list = new List<int>();
            for (int t = 0; t + 2 < tris.Length; t += 3)
            {
                int a = tris[t], b = tris[t + 1], c = tris[t + 2];
                if (!inside[a] || !inside[b] || !inside[c]) continue;
                foreach (int v in new[] { a, b, c })
                {
                    if (!map.TryGetValue(v, out int n))
                    {
                        n = outVerts.Count;
                        map[v] = n;
                        outVerts.Add(moved[v]);
                        outNormals.Add(v < normals.Length ? toHead.MultiplyVector(normals[v]).normalized : Vector3.up);
                        outUv.Add(v < uv.Length ? uv[v] : Vector2.zero);
                    }
                    list.Add(n);
                }
                triangles++;
            }
            subs.Add(list);
        }
        if (triangles == 0) return null;
        var cut = new Mesh { name = "Based_VanceGagHead" };
        if (outVerts.Count > 65000) cut.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
        cut.vertices = outVerts.ToArray();
        cut.normals = outNormals.ToArray();
        cut.uv = outUv.ToArray();
        cut.subMeshCount = subs.Count;
        for (int s = 0; s < subs.Count; s++) cut.SetTriangles(subs[s].ToArray(), s);
        cut.RecalculateBounds();
        return cut;
    }

    // Every avatar within range other than the local player's: other players first, then townspeople.
    private static IEnumerable<NativeAvatar> Avatars(float range, Vector3 eye)
    {
        var players = Player.PlayerList;
        if (players != null)
            for (int i = 0; i < players.Count; i++)
            {
                var p = players[i];
                if (p == null || p.IsLocalPlayer || p.Avatar == null) continue;
                if (VanceTripWorld.InBand(p.transform.position) != VanceTripWorld.Inside) continue;
                if ((p.transform.position - eye).sqrMagnitude < range * range) yield return p.Avatar;
            }
        var registry = Il2CppScheduleOne.NPCs.NPCManager.NPCRegistry;
        if (registry == null) yield break;
        for (int i = 0; i < registry.Count; i++)
        {
            NativeNpc? npc = registry[i];
            if (npc == null || npc.Avatar == null || !npc.gameObject.activeInHierarchy) continue;
            if ((npc.Avatar.transform.position - eye).sqrMagnitude < range * range) yield return npc.Avatar;
        }
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Hallucinated figures
    // ---------------------------------------------------------------------------------------------------------------

    private sealed class Figure
    {
        public GameObject Root = null!;
        public float Born, Seen, Life, Glance, Near;
        public string Kind = "";
    }

    private static readonly List<Figure> Figures = new();
    private static GameObject? _goblin;
    private static readonly List<GameObject> Robed = new();
    private static bool _figuresTried;

    private static void Templates()
    {
        if (_figuresTried) return;
        _figuresTried = true;
        var rng = new System.Random(1994);
        var faces = VanceTripFigures.Pick(rng, 3);
        for (int k = 0; k < 3; k++)
        {
            var robe = VanceTripFigures.Robed(k < faces.Count ? faces[k] : null, _templates!.transform, Vector3.zero, 0f, "Robed " + k, sitting: false);
            Robed.Add(robe);
        }
        var goblin = VanceTripFigures.Find<Il2CppScheduleOne.NPCs.CharacterClasses.SewerGoblin>();
        _goblin = VanceTripFigures.Standing(goblin?.Avatar, _templates!.transform, Vector3.zero, 0f, "Goblin", .8f)
            ?? VanceTripFigures.Robed(null, _templates.transform, Vector3.zero, 0f, "Goblin", sitting: false, scale: .7f);
        Mod.Log("Vance gags: the figures are ready: " + Robed.Count + " robed member(s) (" + faces.Count + " with a face), the goblin " + (goblin != null ? "baked" : "as a small robe") + ".");
    }

    private static void FiguresSpawn()
    {
        if (VanceTripWorld.Inside || !PlayerSingleton<PlayerCamera>.InstanceExists) return;
        float now = Time.unscaledTime;
        if (now >= _nextCongregation)
        {
            _nextCongregation = now + 30f + UnityEngine.Random.value * 25f;
            Templates();
            Congregation();
        }
        if (now >= _nextGoblin)
        {
            _nextGoblin = now + 22f + UnityEngine.Random.value * 20f;
            Templates();
            Goblin();
        }
    }

    // Three members of the congregation in a loose row behind the player, facing them.
    private static void Congregation()
    {
        if (Robed.Count == 0) return;
        var cam = PlayerSingleton<PlayerCamera>.Instance.transform;
        var back = -Vector3.ProjectOnPlane(cam.forward, Vector3.up).normalized;
        if (back.sqrMagnitude < .1f) back = Vector3.back;
        for (int attempt = 0; attempt < 6; attempt++)
        {
            var dir = Quaternion.Euler(0f, (UnityEngine.Random.value - .5f) * 120f, 0f) * back;
            float distance = 9f + UnityEngine.Random.value * 7f;
            var centre = cam.position + dir * distance;
            if (Physics.Raycast(cam.position, dir, distance, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)) continue;
            if (!Ground(centre, out var feet) || !Level(feet)) continue;
            var across = Vector3.Cross(Vector3.up, dir);
            int placed = 0;
            for (int k = 0; k < Robed.Count; k++)
            {
                if (!Ground(feet + across * (k - 1) * 1.1f + dir * ((k % 2) * .6f) + Vector3.up * 1.5f, out var at) || Mathf.Abs(at.y - feet.y) > .6f) continue;
                Spawn(Robed[k], at, cam.position, "congregation", 25f);
                placed++;
            }
            if (placed > 0)
            {
                Mod.Log("Vance gags: " + placed + " member(s) of the congregation stand behind the player at " + feet.ToString("F1") + ".");
                return;
            }
        }
        Mod.Log("Vance gags: no free ground behind the player for the congregation this time.");
    }

    // The goblin just behind a corner ahead: two neighbouring rays, one hitting a wall near, the next going far past its edge.
    private static void Goblin()
    {
        if (_goblin == null) return;
        var cam = PlayerSingleton<PlayerCamera>.Instance.transform;
        var forward = Vector3.ProjectOnPlane(cam.forward, Vector3.up).normalized;
        if (forward.sqrMagnitude < .1f) return;
        var origin = cam.position;
        float Cast(Vector3 dir) => Physics.Raycast(origin, dir, out RaycastHit hit, 30f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) ? hit.distance : 30f;
        for (int a = -50; a < 50; a += 5)
        {
            var near = Quaternion.Euler(0f, a, 0f) * forward;
            var far = Quaternion.Euler(0f, a + 5, 0f) * forward;
            float dn = Cast(near), df = Cast(far);
            bool edge = dn > 4f && dn < 16f && df > dn + 2.5f;
            if (!edge)
            {
                // The edge may lie on the other side of the wall.
                (near, far) = (far, near);
                (dn, df) = (df, dn);
                edge = dn > 4f && dn < 16f && df > dn + 2.5f;
            }
            if (!edge) continue;
            var dir = Vector3.Lerp(near, far, .62f).normalized;
            if (!Ground(origin + dir * (dn + .5f), out var feet) || !Level(feet)) continue;
            Spawn(_goblin, feet, origin, "goblin", 7f);
            Mod.Log("Vance gags: the goblin peeks round a corner at " + feet.ToString("F1") + ".");
            return;
        }
    }

    // Whether a spot is about as high as the player stands: a roof or a car behind the corner is no place for a figure. The
    // player's transform sits a metre over the feet.
    private static bool Level(Vector3 feet) => Mathf.Abs(feet.y - (Player.Local!.transform.position.y - 1f)) < 1f;

    private static bool Ground(Vector3 at, out Vector3 feet)
    {
        feet = at;
        if (!Physics.Raycast(at + Vector3.up * 1.5f, Vector3.down, out RaycastHit hit, 6f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)) return false;
        feet = hit.point;
        // A person standing there is no ground: a figure would be put on their head.
        return hit.collider.GetComponentInParent<Il2CppScheduleOne.NPCs.NPC>() == null && hit.collider.GetComponentInParent<Player>() == null;
    }

    private static void Spawn(GameObject template, Vector3 feet, Vector3 lookAt, string kind, float life)
    {
        var copy = Object.Instantiate(template);
        copy.name = "Based_VanceGagFigure_" + kind;
        var flat = lookAt - feet;
        flat.y = 0f;
        copy.transform.position = feet;
        copy.transform.rotation = flat.sqrMagnitude > .01f ? Quaternion.LookRotation(flat) : Quaternion.identity;
        copy.SetActive(true);
        Figures.Add(new Figure { Root = copy, Born = Time.unscaledTime, Life = life, Kind = kind, Glance = kind == "goblin" ? .25f : .8f, Near = kind == "goblin" ? 4f : 5f });
    }

    // A figure goes once it was looked at for a moment, when the player comes close, or when its time is up.
    private static void FiguresStep()
    {
        if (Figures.Count == 0 || Hold || !PlayerSingleton<PlayerCamera>.InstanceExists) return;
        var cam = PlayerSingleton<PlayerCamera>.Instance.transform;
        for (int i = Figures.Count - 1; i >= 0; i--)
        {
            var f = Figures[i];
            if (f.Root == null) { Figures.RemoveAt(i); continue; }
            var centre = f.Root.transform.position + Vector3.up * (f.Kind == "goblin" ? 1.1f : 1.4f);
            var to = centre - cam.position;
            float angle = Vector3.Angle(cam.forward, to);
            bool looked = angle < (f.Kind == "goblin" ? 7f : 22f) && !Physics.Raycast(cam.position, to.normalized, to.magnitude - .6f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            f.Seen = looked ? f.Seen + Time.unscaledDeltaTime : 0f;
            string why = f.Seen >= f.Glance ? "looked at" : to.magnitude < f.Near ? "the player came close" : Time.unscaledTime - f.Born > f.Life ? "its time was up" : "";
            if (why.Length == 0) continue;
            Object.Destroy(f.Root);
            Figures.RemoveAt(i);
            Mod.Log("Vance gags: the " + f.Kind + " figure is gone (" + why + ").");
        }
    }

    private static void ClearFigures()
    {
        foreach (var f in Figures) if (f.Root != null) Object.Destroy(f.Root);
        Figures.Clear();
    }

    /// <summary>Debug: shows a figure now, "goblin" or "congregation".</summary>
    internal static string Summon(string kind)
    {
        if (!_on) return "the gags are off";
        Templates();
        int before = Figures.Count;
        if (kind == "goblin") Goblin();
        else Congregation();
        return Figures.Count > before ? kind + " shown" : "no spot found for the " + kind;
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Misc
    // ---------------------------------------------------------------------------------------------------------------

    internal static void Reset()
    {
        if (_on) Mod.Log("Vance gags: the scene changed; they start again under the next Vigil.");
        _on = false;
        Disguises.Clear();
        HeadsWorn.Clear();
        HeadsHidden.Clear();
        Figures.Clear();
        Robed.Clear();
        _goblin = null;
        _vanceHead = null;
        _gunView = _gunHeld = null;
        _gunLooked = _headTried = _figuresTried = _failed = false;
        if (_templates != null) Object.Destroy(_templates);
        _templates = null;
        _state = "off";
    }

    internal static string Describe() =>
        "gags: " + _state + (Force ? " (forced)" : "") + (Hold ? " (figures held)" : "") + ", " + Disguises.Count + " bat(s) as guns, " + HeadsWorn.Count(h => h.Value != null) + " Vance head(s), " + Figures.Count + " figure(s)"
        + (Figures.Count > 0 ? " (" + string.Join(",", Figures.Select(f => f.Kind + "@" + (f.Root != null ? f.Root.transform.position.ToString("F1") : "gone"))) + ")" : "")
        + ", head " + (_vanceHead != null ? "cut" : _headTried ? "missing" : "not cut yet")
        + (HeadInSight() is { } worn ? ", a head at " + worn.transform.position.ToString("F2") : "");

    // The nearest head worn in the open: not by someone inside a building or a car.
    private static GameObject? HeadInSight()
    {
        var eye = Camera.main != null ? Camera.main.transform.position : Vector3.zero;
        GameObject? nearest = null;
        foreach (var (avatar, own) in HeadsHidden)
        {
            if (own.Bone == null || !HeadsWorn.TryGetValue(avatar, out var copy) || copy == null || !copy.activeInHierarchy) continue;
            var npc = own.Bone.GetComponentInParent<Il2CppScheduleOne.NPCs.NPC>();
            if (npc != null && (npc.IsInVehicle || npc.isInBuilding)) continue;
            if (nearest == null || (copy.transform.position - eye).sqrMagnitude < (nearest.transform.position - eye).sqrMagnitude) nearest = copy;
        }
        return nearest;
    }
}
