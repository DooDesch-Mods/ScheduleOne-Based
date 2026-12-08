using MapExpansions;
using UnityEngine;

namespace Based.Runtime;

// A scene-wide lookup (GameObject.Find by a bare name, FindObjectsOfType) costs 20 to 30 ms on this map. A tick that waits
// for an expansion's geometry used to repeat such a lookup on a timer for the whole session, which every player without
// that build felt as a hitch every few seconds. The gate lets the lookup run only after the applied world state of one of
// its expansions changed (a load counts as a change), and then a few times, spaced out, in case the geometry lands a
// frame after the state.
internal sealed class WorldStateGate
{
    private const float PollInterval = .5f;
    private readonly string _name;
    private readonly string[] _expansions;
    private readonly int _tries;
    private readonly float _spacing;
    private string? _seen;
    private int _used;
    private float _nextTry, _nextPoll;
    private bool _exhaustedLogged;

    internal WorldStateGate(string name, int tries, float spacing, params string[] expansions)
    {
        _name = name;
        _expansions = expansions;
        _tries = tries;
        _spacing = spacing;
    }

    /// <summary>True when the lookup may run now; each true uses one of the tries the last state change granted.</summary>
    internal bool Due()
    {
        float now = Time.unscaledTime;
        if (now >= _nextPoll)
        {
            _nextPoll = now + PollInterval;
            string key = Key();
            if (key != _seen)
            {
                _seen = key;
                _used = 0;
                _nextTry = 0f;
                _exhaustedLogged = false;
            }
        }
        if (_used >= _tries)
        {
            if (!_exhaustedLogged)
            {
                _exhaustedLogged = true;
                Mod.Log(_name + ": nothing to do in world state " + _seen + " after " + _tries + " lookup(s); next lookup after the state changes.");
            }
            return false;
        }
        if (now < _nextTry) return false;
        _used++;
        _nextTry = now + _spacing;
        return true;
    }

    /// <summary>Grants a fresh set of tries, for a caller that lost what it had found.</summary>
    internal void Retry()
    {
        _used = 0;
        _nextTry = 0f;
        _exhaustedLogged = false;
    }

    internal void Reset()
    {
        _seen = null;
        Retry();
        _nextPoll = 0f;
    }

    private string Key()
    {
        string key = "";
        foreach (var id in _expansions)
            key += (key.Length > 0 ? "|" : "") + id + "=" + (MapExpansionsApi.IsWorldStateApplied(id) ? MapExpansionsApi.GetWorldState(id) ?? "none" : "-");
        return key;
    }
}
