using Based.Content.MotelRoom;
using Il2CppScheduleOne.PlayerScripts;
using UnityEngine;
using NativeAvatar = Il2CppScheduleOne.AvatarFramework.Avatar;
using Object = UnityEngine.Object;

namespace Based.Content.Barn;

// How somebody on Last Rites looks from outside: the body sways about its feet, a beard of foam, a hiccup that lifts them off
// the ground, and the song hummed through closed teeth.
internal sealed class Drunk
{
    private readonly NativeAvatar _avatar;
    private readonly string _name;
    private readonly float _seed = UnityEngine.Random.Range(0f, 40f);
    private readonly Quaternion _turn;
    private readonly Vector3 _place;
    private Transform? _beard;
    private AudioSource? _hum;
    private float _nextHiccup, _hiccup = -9f, _level;

    internal Drunk(NativeAvatar avatar, string name)
    {
        (_avatar, _name) = (avatar, name);
        _turn = avatar.transform.localRotation;
        _place = avatar.transform.localPosition;
        _nextHiccup = Time.time + UnityEngine.Random.Range(3f, 7f);
    }

    /// <summary>One frame, after the animator.</summary>
    internal void Draw()
    {
        _level = Mathf.MoveTowards(_level, 1f, Time.deltaTime / 2f);
        float t = Time.time + _seed, age = Time.time - _hiccup;
        float hop = age < .32f ? Mathf.Sin(age / .32f * Mathf.PI) * .11f : 0f;
        _avatar.transform.localRotation = _turn * Quaternion.Euler(4.5f * Mathf.Sin(t * 1.15f) * _level, 7f * Mathf.Sin(t * .6f) * _level, 8.5f * Mathf.Sin(t * 1.9f) * _level);
        _avatar.transform.localPosition = _place + Vector3.up * hop;
        if (Time.time >= _nextHiccup)
        {
            _nextHiccup = Time.time + UnityEngine.Random.Range(5f, 12f);
            _hiccup = Time.time;
            TripSounds.Play("hiccup", _avatar.transform, Vector3.up * 1.6f, .7f, false, UnityEngine.Random.Range(.85f, 1.25f), 18f);
        }
        var eyes = _avatar.Eyes;
        if (eyes == null || eyes.LeftEye == null || eyes.RightEye == null)
        {
            VanceTripKit.WarnOnce("drunk-eyes", "Barn trips: " + _name + " has no eyes to hang the foam under; there is no beard.");
            return;
        }
        if (_beard == null)
        {
            _beard = Beard(eyes);
            _hum = TripSounds.Play("song", _avatar.transform, Vector3.up * 1.6f, .22f, true, UnityEngine.Random.Range(.94f, 1.03f), 13f);
            if (_hum != null) _hum.time = UnityEngine.Random.Range(0f, 8f);
        }
    }

    // Hung on the head once: the game bends the head after this frame's turn, and a beard placed by hand would stay behind.
    private Transform Beard(Il2CppScheduleOne.AvatarFramework.EyeController eyes)
    {
        var head = VanceTripKit.Bone(_avatar, "Head") ?? _avatar.transform;
        Vector3 left = TripBodies.EyeAt(eyes.LeftEye), right = TripBodies.EyeAt(eyes.RightEye), middle = (left + right) * .5f;
        var up = head.up;
        var ahead = Vector3.Cross(right - left, up).normalized;
        if (Vector3.Dot(ahead, middle - head.position) < 0f) ahead = -ahead;
        // Faintly lit by itself, or the foam turns green in the shade.
        var beard = BeerTrip.Froth(_avatar.transform, "Based_FoamBeard", 11, .046f, VanceTripKit.Glow("beer-beard", new Color(1f, .97f, .9f), .28f));
        beard.localScale = new Vector3(1.3f, 1f, .8f);
        beard.SetPositionAndRotation(middle - up * .108f + ahead * .008f, Quaternion.LookRotation(ahead, up) * Quaternion.Euler(80f, 0f, 0f));
        beard.SetParent(head, true);
        return beard;
    }

    internal void Sober()
    {
        if (_beard != null) Object.Destroy(_beard.gameObject);
        if (_hum != null) Object.Destroy(_hum.gameObject);
        _beard = null;
        _hum = null;
        if (_avatar == null) return;
        _avatar.transform.localRotation = _turn;
        _avatar.transform.localPosition = _place;
    }
}

// The other players on bread or beer, as this peer sees them. The game carries what a player took to every peer
// (Player.ConsumedProduct), so nothing is sent.
internal static class TripBodies
{
    private sealed class Seer
    {
        internal Player Player = null!;
        internal Transform? Left, Right;
        internal AudioSource? Murmur;
    }

    private static readonly Dictionary<IntPtr, Seer> Seers = new();
    private static readonly Dictionary<IntPtr, (Player Player, Drunk Look)> Drunks = new();
    private static float _next;

    /// <summary>The other players who ate the bread.</summary>
    internal static IEnumerable<Player> OnBread() => Seers.Values.Where(s => s.Player != null).Select(s => s.Player);

    internal static IEnumerable<Player> OnBeer() => Drunks.Values.Where(d => d.Player != null).Select(d => d.Player);

    private static string? Took(Player player) => player.ConsumedProduct?.ID;

    internal static void Tick()
    {
        if (Time.time < _next) return;
        _next = Time.time + .5f;
        var players = Player.PlayerList;
        if (players == null) return;
        var bread = new HashSet<IntPtr>();
        var beer = new HashSet<IntPtr>();
        for (int i = 0; i < players.Count; i++)
        {
            var player = players[i];
            if (player == null || player.IsLocalPlayer || player.Avatar == null) continue;
            string? took = Took(player);
            if (took == DailyBread.ProductId)
            {
                bread.Add(player.Pointer);
                if (!Seers.ContainsKey(player.Pointer))
                {
                    Seers[player.Pointer] = new Seer { Player = player };
                    Mod.Log("Barn trips: " + player.PlayerName + " ate the bread; the eyes glow.");
                }
            }
            else if (took == Beer.ProductId)
            {
                beer.Add(player.Pointer);
                if (!Drunks.ContainsKey(player.Pointer))
                {
                    Drunks[player.Pointer] = (player, new Drunk(player.Avatar, player.PlayerName));
                    Mod.Log("Barn trips: " + player.PlayerName + " drank the beer and staggers.");
                }
            }
        }
        foreach (var key in Seers.Keys.Where(k => !bread.Contains(k)).ToArray())
        {
            LetGo(Seers[key]);
            Seers.Remove(key);
        }
        foreach (var key in Drunks.Keys.Where(k => !beer.Contains(k)).ToArray())
        {
            Drunks[key].Look.Sober();
            Drunks.Remove(key);
        }
    }

    internal static void LateTick()
    {
        foreach (var (player, look) in Drunks.Values)
            if (player != null && player.Avatar != null && !player.Avatar.Ragdolled) look.Draw();
        foreach (var seer in Seers.Values)
        {
            var eyes = seer.Player != null && seer.Player.Avatar != null ? seer.Player.Avatar.Eyes : null;
            if (eyes == null || eyes.LeftEye == null || eyes.RightEye == null) continue;
            if (seer.Left == null)
            {
                seer.Left = Ball(eyes.LeftEye);
                seer.Right = Ball(eyes.RightEye);
                seer.Murmur = VanceTripKit.Play("mumble", seer.Player!.Avatar.transform, Vector3.up * 1.6f, .4f, true);
            }
            float size = .078f * (1f + .1f * Mathf.Sin(Time.time * 2.3f));
            Swell(seer.Left, size);
            Swell(seer.Right!, size);
        }
    }

    /// <summary>The middle of the eyeball one sees. The eye's own object sits eleven centimetres behind it, inside the head.</summary>
    internal static Vector3 EyeAt(Il2CppScheduleOne.AvatarFramework.Eye eye) =>
        eye._eyeballRenderer != null ? eye._eyeballRenderer.bounds.center : eye.transform.position;

    // The eyeball is squeezed flat, so each axis is freed of its parent's scale.
    private static void Swell(Transform ball, float size)
    {
        var held = ball.parent.lossyScale;
        ball.localScale = new Vector3(size / Mathf.Max(.0001f, Mathf.Abs(held.x)), size / Mathf.Max(.0001f, Mathf.Abs(held.y)), size / Mathf.Max(.0001f, Mathf.Abs(held.z)));
    }

    // A child of the eyeball: the game bends the head after this frame's turn, and a ball placed by hand would stay behind.
    private static Transform Ball(Il2CppScheduleOne.AvatarFramework.Eye eye)
    {
        var ball = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        Object.Destroy(ball.GetComponent<Collider>());
        ball.name = "Based_GlowingEye";
        ball.transform.SetParent(eye._eyeballRenderer != null ? eye._eyeballRenderer.transform : eye.transform, false);
        ball.transform.position = EyeAt(eye);
        ball.GetComponent<MeshRenderer>().sharedMaterial = VanceTripKit.Glow("trip-seer-eye", new Color(1f, .82f, .36f), 4.5f);
        return ball.transform;
    }

    private static void LetGo(Seer seer)
    {
        if (seer.Left != null) Object.Destroy(seer.Left.gameObject);
        if (seer.Right != null) Object.Destroy(seer.Right.gameObject);
        if (seer.Murmur != null) Object.Destroy(seer.Murmur.gameObject);
    }

    internal static void Reset()
    {
        Seers.Clear();
        Drunks.Clear();
    }

    internal static string Describe() => "others: bread " + Seers.Count + ", beer " + Drunks.Count;
}
