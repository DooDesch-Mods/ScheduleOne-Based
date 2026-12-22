using Based.Content.MotelRoom;
using Il2CppScheduleOne.DevUtilities;
using Il2CppScheduleOne.PlayerScripts;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Based.Content.Sewer;

// Large soft clouds that roll out of a blown wall, spread and sink. The game's particle puffs are gone within a second;
// these stay in the room for as long as dust does. Each cloud is one quad that faces the camera.
internal static class SewerDust
{
    private const int Most = 70;

    private sealed class Cloud
    {
        internal Transform T = null!;
        internal Material Look = null!;
        internal Vector3 Speed;
        internal Color Tint;
        internal float From, Seconds, Small, Large, Roll, Turn;
    }

    private static readonly List<Cloud> Clouds = new();

    internal static int Count => Clouds.Count;

    /// <summary>One cloud that starts small, slows down while it spreads and draws out.</summary>
    internal static void Puff(Vector3 at, Vector3 speed, float small, float large, float seconds, Color tint)
    {
        if (Clouds.Count >= Most || VanceJuice.Haze() is not { } haze) return;
        var quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
        quad.name = "Based_SewerDust";
        Object.Destroy(quad.GetComponent<Collider>());
        var look = new Material(haze) { color = new Color(tint.r, tint.g, tint.b, 0f) };
        var renderer = quad.GetComponent<MeshRenderer>();
        renderer.sharedMaterial = look;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        quad.transform.position = at;
        quad.transform.localScale = Vector3.one * small;
        Clouds.Add(new Cloud
        {
            T = quad.transform, Look = look, Speed = speed, Tint = tint, From = Time.unscaledTime, Seconds = seconds, Small = small, Large = large,
            Roll = UnityEngine.Random.Range(0f, 360f), Turn = UnityEngine.Random.Range(-14f, 14f)
        });
    }

    /// <summary>The front that comes out of an opening: a fast dense core and a slow wide veil behind it.</summary>
    internal static void Blast(Vector3 middle, Vector3 towards)
    {
        var along = Vector3.Cross(Vector3.up, towards);
        for (int i = 0; i < 34; i++)
        {
            bool core = i < 14;
            var at = middle + along * UnityEngine.Random.Range(-1.3f, 1.3f) + Vector3.up * UnityEngine.Random.Range(-.9f, .9f) + towards * UnityEngine.Random.Range(.05f, .5f);
            var speed = towards * UnityEngine.Random.Range(core ? 2.6f : .5f, core ? 6.5f : 2.4f) + along * UnityEngine.Random.Range(-1.6f, 1.6f) + Vector3.up * UnityEngine.Random.Range(-.3f, .7f);
            float shade = UnityEngine.Random.Range(.8f, 1.15f);
            Puff(at, speed, UnityEngine.Random.Range(.6f, 1.1f), UnityEngine.Random.Range(core ? 2.2f : 2.8f, core ? 3.4f : 4.4f), UnityEngine.Random.Range(core ? 5f : 8f, core ? 8f : 13f),
                new Color(.23f * shade, .195f * shade, .155f * shade, core ? .62f : .42f));
        }
    }

    internal static void Tick()
    {
        if (Clouds.Count == 0) return;
        var eye = PlayerSingleton<PlayerCamera>.InstanceExists ? PlayerSingleton<PlayerCamera>.Instance.transform : null;
        float now = Time.unscaledTime, dt = Mathf.Min(Time.unscaledDeltaTime, .1f);
        for (int i = Clouds.Count - 1; i >= 0; i--)
        {
            var cloud = Clouds[i];
            float age = (now - cloud.From) / cloud.Seconds;
            if (cloud.T == null || age >= 1f)
            {
                Drop(cloud);
                Clouds.RemoveAt(i);
                continue;
            }
            cloud.Speed *= Mathf.Exp(-2.1f * dt);
            var at = cloud.T.position + (cloud.Speed + Vector3.down * .05f) * dt;
            cloud.T.position = at;
            cloud.T.localScale = Vector3.one * Mathf.Lerp(cloud.Small, cloud.Large, 1f - Mathf.Pow(1f - age, 3f));
            float alpha = Mathf.Clamp01(age * cloud.Seconds / .12f) * Mathf.Pow(1f - age, 1.4f);
            if (eye != null)
            {
                var gaze = at - eye.position;
                float away = gaze.magnitude;
                if (away > .01f) cloud.T.rotation = Quaternion.LookRotation(gaze / away) * Quaternion.Euler(0f, 0f, cloud.Roll + cloud.Turn * age * cloud.Seconds);
                // A quad that passes through the eye would cut across the whole view.
                alpha *= Mathf.Clamp01((away - .35f) / 1.2f);
            }
            cloud.Look.color = new Color(cloud.Tint.r, cloud.Tint.g, cloud.Tint.b, cloud.Tint.a * alpha);
        }
    }

    private static void Drop(Cloud cloud)
    {
        if (cloud.T != null) Object.Destroy(cloud.T.gameObject);
        if (cloud.Look != null) Object.Destroy(cloud.Look);
    }

    internal static void Reset()
    {
        foreach (var cloud in Clouds) Drop(cloud);
        Clouds.Clear();
    }
}
