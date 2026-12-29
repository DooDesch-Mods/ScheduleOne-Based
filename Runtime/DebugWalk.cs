#if DEBUG
using System;
using System.Collections.Generic;
using System.Linq;
using Il2CppScheduleOne.DevUtilities;
using Il2CppScheduleOne.PlayerScripts;
using UnityEngine;

namespace Based.Runtime;

// Debug: walks the local player's own capsule, standing, along a route of floor points, the way a player would walk it
// with the keys. Each leg passes when the capsule reaches its point; it fails when the capsule makes less than 10 cm of
// headway in a second, and the log names what the capsule ran into. Console: baseddiag pwalk <route|x,z;x,z;...> [back].
internal static class DebugWalk
{
    private const float Speed = 2.5f, Reached = .3f, StuckWindow = 1f, StuckHeadway = .1f, LegTimeout = 25f;

    private static readonly Dictionary<string, Vector3[]> Routes = new(StringComparer.OrdinalIgnoreCase)
    {
        // Motel room, the back room's breakthrough and back, the annex's breakthrough, down the stair, the annex's cellar,
        // through the passage into the room under the motel room, up to the corner. In the motel room the route keeps to the
        // aisle at z 83.16 and the strip east of x -69.39, which stay free when the room holds two rows of huge storage racks.
        ["motelcellar"] = new[]
        {
            new Vector3(-68.75f, .72f, 83.16f), new Vector3(-73.4f, .72f, 83.16f), new Vector3(-75.6f, .72f, 83.16f),
            new Vector3(-73.4f, .72f, 83.16f), new Vector3(-68.75f, .72f, 83.16f), new Vector3(-68.85f, .72f, 82.0f),
            new Vector3(-68.85f, .72f, 81.2f), new Vector3(-70.3f, .4f, 81.15f), new Vector3(-72.9f, -1.5f, 81.15f),
            new Vector3(-73.45f, -1.7f, 81.15f), new Vector3(-73.45f, -1.9f, 80.4f), new Vector3(-73.45f, -2.4f, 79.4f),
            new Vector3(-71.0f, -2.4f, 79.3f), new Vector3(-69.0f, -2.4f, 80.0f), new Vector3(-69.0f, -2.4f, 81.9f),
            new Vector3(-70.5f, -2.4f, 83.8f), new Vector3(-71.2f, -2.4f, 84.6f)
        },
        // From Mr. Vance's tunnel through the broken bricks into the sewer's west arm; "back" is the way home. Needs tunnel
        // stage 3 with the last bricks down.
        ["breach"] = new[] { new Vector3(-55.0f, -7.5f, 90.45f), new Vector3(-52.2f, -7.5f, 90.45f) }
    };

    private static Vector3[] _points = Array.Empty<Vector3>();
    private static string _name = "";
    private static int _leg;
    private static float _legStart, _windowStart, _windowDistance;
    private static int _passed;
    private static bool _running;

    internal static string Start(List<string> args)
    {
        if (args.Count < 2) return "usage: baseddiag pwalk <" + string.Join("|", Routes.Keys) + "|x,z;x,z;...> [back]";
        bool back = args.Count > 2 && args[2].Equals("back", StringComparison.OrdinalIgnoreCase);
        Vector3[] points;
        if (Routes.TryGetValue(args[1], out var route)) points = route;
        else
        {
            var parsed = new List<Vector3>();
            foreach (var pair in args[1].Split(';'))
            {
                var xz = pair.Split(',');
                if (xz.Length < 2) return "walk: point '" + pair + "' is not x,z";
                parsed.Add(new Vector3(float.Parse(xz[0], System.Globalization.CultureInfo.InvariantCulture), 0f,
                    float.Parse(xz[1], System.Globalization.CultureInfo.InvariantCulture)));
            }
            points = parsed.ToArray();
        }
        if (points.Length < 2) return "walk: a route needs two points";
        if (!PlayerSingleton<PlayerMovement>.InstanceExists) return "walk: no player movement";
        var movement = PlayerSingleton<PlayerMovement>.Instance;
        _points = back ? Enumerable.Reverse(points).ToArray() : points;
        _name = args[1] + (back ? " back" : "");
        if (movement.IsCrouched)
        {
            movement.SetCrouched(false);
            Mod.Log("baseddiag pwalk: the player was crouched; stood up.");
        }
        // The first point is where the walk starts; a named route's points carry their floor height.
        if (Routes.ContainsKey(args[1])) movement.Teleport(_points[0], true);
        _leg = 1;
        _passed = 0;
        _legStart = _windowStart = Time.time;
        _windowDistance = Flat(Feet(movement), _points[1]);
        _running = true;
        return "walk " + _name + ": " + (_points.Length - 1) + " legs from " + _points[0].ToString("F2") + ", capsule " + movement.Controller.height.ToString("0.00")
            + " m tall, radius " + movement.Controller.radius.ToString("0.00") + ", step " + movement.Controller.stepOffset.ToString("0.00") + ", crouched " + movement.IsCrouched;
    }

    internal static void Tick()
    {
        if (!_running) return;
        try
        {
            Step();
        }
        catch (Exception error)
        {
            Finish(false, "the walk threw: " + error.Message);
        }
    }

    private static void Step()
    {
        if (!PlayerSingleton<PlayerMovement>.InstanceExists)
        {
            Finish(false, "the player movement went away");
            return;
        }
        var movement = PlayerSingleton<PlayerMovement>.Instance;
        var controller = movement.Controller;
        var feet = Feet(movement);
        var target = _points[_leg];
        float left = Flat(feet, target);
        if (left < Reached)
        {
            _passed++;
            Mod.Log("baseddiag pwalk " + _name + ": PASS leg " + _leg + " to " + target.ToString("F2") + " in " + (Time.time - _legStart).ToString("0.0")
                + " s, feet at " + feet.ToString("F2") + ", capsule " + controller.height.ToString("0.00") + " m" + (movement.IsCrouched ? ", CROUCHED" : "") + ".");
            if (++_leg >= _points.Length)
            {
                Finish(true, "");
                return;
            }
            _legStart = _windowStart = Time.time;
            _windowDistance = Flat(feet, _points[_leg]);
            return;
        }
        if (movement.IsCrouched)
        {
            Finish(false, "the capsule crouched at " + feet.ToString("F2"));
            return;
        }
        var direction = new Vector3(target.x - feet.x, 0f, target.z - feet.z).normalized;
        controller.Move(direction * Speed * Time.deltaTime);
        if (Time.time - _windowStart >= StuckWindow)
        {
            if (_windowDistance - left < StuckHeadway)
            {
                Finish(false, "stuck on leg " + _leg + " to " + target.ToString("F2") + " at feet " + feet.ToString("F2") + ", " + left.ToString("0.00")
                    + " m short, flags " + controller.collisionFlags + ", " + Blocker(movement, direction));
                return;
            }
            _windowStart = Time.time;
            _windowDistance = left;
        }
        if (Time.time - _legStart > LegTimeout) Finish(false, "leg " + _leg + " timed out at feet " + feet.ToString("F2"));
    }

    // What the capsule runs into: rays ahead along the walk at foot, knee, chest and head height, and one straight up from
    // the head. (The capsule casts are stripped from this game's build.)
    private static string Blocker(PlayerMovement movement, Vector3 direction)
    {
        var controller = movement.Controller;
        var feet = Feet(movement);
        var found = new List<string>();
        foreach (var (label, height) in new[] { ("foot", .1f), ("knee", .5f), ("chest", 1.1f), ("head", controller.height - .05f) })
        {
            var from = feet + Vector3.up * height;
            if (Physics.Raycast(from, direction, out var hit, controller.radius + .3f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)
                && !hit.collider.transform.IsChildOf(movement.transform))
                found.Add(label + ": " + hit.collider.name + " at " + hit.point.ToString("F2"));
        }
        var top = feet + Vector3.up * (controller.height - .3f);
        if (Physics.Raycast(top, Vector3.up, out var over, .5f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)
            && !over.collider.transform.IsChildOf(movement.transform))
            found.Add("overhead: " + over.collider.name + " at " + over.point.ToString("F2"));
        return found.Count == 0 ? "no collider ahead" : string.Join("; ", found);
    }

    private static void Finish(bool pass, string why)
    {
        _running = false;
        Mod.Log("baseddiag pwalk " + _name + ": " + (pass ? "PASS" : "FAIL") + " " + _passed + "/" + (_points.Length - 1) + " legs" + (pass ? "" : ": " + why) + ".");
    }

    private static Vector3 Feet(PlayerMovement movement) =>
        movement.transform.position + movement.Controller.center - Vector3.up * movement.Controller.height * .5f;

    private static float Flat(Vector3 a, Vector3 b) => new Vector2(a.x - b.x, a.z - b.z).magnitude;
}
#endif
